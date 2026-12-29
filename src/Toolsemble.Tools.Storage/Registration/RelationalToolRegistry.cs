using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Npgsql;
using NpgsqlTypes;

namespace Toolsemble.Tools.Storage;

/// <summary>
/// Persists Tool application and headless-service registrations in the configured
/// database, independently of the content store. Stable Tool keys are distinct from public application slugs.
/// </summary>
public class RelationalToolRegistry : IToolRegistry
{
    private const string SelectColumns = """
        SELECT
            tool_id,
            tool_key,
            tool_kind,
            tool_slug,
            tool_display_name,
            tool_description,
            tool_integration_type,
            tool_integration_contract_version,
            tool_upstream_base_url,
            tool_frontend_entry_point,
            tool_health_path,
            tool_modes,
            tool_delegation_targets,
            tool_release_audience,
            tool_allow_anonymous,
            tool_enabled,
            tool_created_at,
            tool_updated_at
        FROM tool_registration
        """;

    private readonly ToolRegistryDatabaseProvider _provider;
    private readonly string _connectionString;
    private readonly Func<string, IEnumerable<string>> _initialDelegationTargets;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaEnsured;

    /// <summary>Creates a registry for an explicitly configured relational database and optional first-insert delegation policy.</summary>
    public RelationalToolRegistry(ToolRegistryDatabaseProvider provider, string connectionString,
        Func<string, IEnumerable<string>>? initialDelegationTargets = null)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _provider = provider;
        _connectionString = connectionString;
        _initialDelegationTargets = initialDelegationTargets ?? (_ => []);
    }

    public static ToolRegistryDatabaseProvider ParseProvider(string provider) =>
        provider.ToLowerInvariant() switch
        {
            "sqlite" => ToolRegistryDatabaseProvider.Sqlite,
            "postgres" or "postgresql" => ToolRegistryDatabaseProvider.PostgreSql,
            _ => throw new NotSupportedException($"Tool registry database provider '{provider}' is not supported.")
        };

    public async Task<IReadOnlyList<ToolRegistration>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var (connection, provider) = CreateConnection();
        await using (connection)
        {
            await connection.OpenAsync(cancellationToken);
            await EnsureSchemaAsync(connection, provider, cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = SelectColumns;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var tools = new List<ToolRegistration>();
            while (await reader.ReadAsync(cancellationToken))
            {
                tools.Add(ReadRegistration(reader, provider));
            }

            return tools
                .OrderBy(tool => tool.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public Task<ToolRegistration?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetSingleAsync(
            "tool_id = @tool_id",
            (command, provider) => AddIdParameter(command, "@tool_id", id, provider),
            cancellationToken);

    public Task<ToolRegistration?> GetByKeyAsync(
        string key,
        CancellationToken cancellationToken = default) =>
        GetSingleAsync(
            "lower(tool_key) = lower(@tool_key)",
            (command, _) => AddParameter(command, "@tool_key", key),
            cancellationToken);

    public Task<ToolRegistration?> GetBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default) =>
        GetSingleAsync(
            "tool_kind = 0 AND lower(tool_slug) = lower(@tool_slug)",
            (command, _) => AddParameter(command, "@tool_slug", slug),
            cancellationToken);

    /// <summary>Inserts or updates metadata without allowing the stable authorization key to change.</summary>
    public async Task SaveAsync(
        ToolRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        NormalizeRegistration(registration);
        if (string.IsNullOrWhiteSpace(registration.Key))
        {
            throw new InvalidOperationException("A Tool registration key is required.");
        }

        // Tool keys are security identities used by delegation and tickets. Editing a
        // registration must not silently change its key or collide with another one.
        var existingById = await GetByIdAsync(registration.Id, cancellationToken);
        if (existingById is not null)
        {
            var existingKey = NormalizeStableKey(existingById.Key, existingById.Slug);
            if (!string.Equals(existingKey, registration.Key, StringComparison.Ordinal))
            {
                throw StableKeyChanged(registration.Id, existingKey, registration.Key);
            }
        }

        var duplicateKey = await GetByKeyAsync(registration.Key, cancellationToken);
        if (duplicateKey is not null && duplicateKey.Id != registration.Id)
        {
            throw DuplicateKey(registration.Key);
        }

        if (!string.IsNullOrWhiteSpace(registration.Slug))
        {
            var duplicateSlug = await GetBySlugAsync(registration.Slug, cancellationToken);
            if (duplicateSlug is not null && duplicateSlug.Id != registration.Id)
            {
                throw DuplicateSlug(registration.Slug);
            }
        }

        if (existingById is null)
        {
            registration.DelegationTargets = NormalizeDelegationTargets(
                registration.DelegationTargets.Concat(_initialDelegationTargets(registration.Key)));
        }

        var (connection, provider) = CreateConnection();
        await using (connection)
        {
            await connection.OpenAsync(cancellationToken);
            await EnsureSchemaAsync(connection, provider, cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO tool_registration
                (
                    tool_id,
                    tool_key,
                    tool_kind,
                    tool_slug,
                    tool_display_name,
                    tool_description,
                    tool_integration_type,
                    tool_integration_contract_version,
                    tool_upstream_base_url,
                    tool_frontend_entry_point,
                    tool_health_path,
                    tool_modes,
                    tool_delegation_targets,
                    tool_release_audience,
                    tool_allow_anonymous,
                    tool_enabled,
                    tool_created_at,
                    tool_updated_at
                )
                VALUES
                (
                    @tool_id,
                    @tool_key,
                    @tool_kind,
                    @tool_slug,
                    @tool_display_name,
                    @tool_description,
                    @tool_integration_type,
                    @tool_integration_contract_version,
                    @tool_upstream_base_url,
                    @tool_frontend_entry_point,
                    @tool_health_path,
                    @tool_modes,
                    @tool_delegation_targets,
                    @tool_release_audience,
                    @tool_allow_anonymous,
                    @tool_enabled,
                    @tool_created_at,
                    @tool_updated_at
                )
                ON CONFLICT(tool_id) DO UPDATE SET
                    tool_key = excluded.tool_key,
                    tool_kind = excluded.tool_kind,
                    tool_slug = excluded.tool_slug,
                    tool_display_name = excluded.tool_display_name,
                    tool_description = excluded.tool_description,
                    tool_integration_type = excluded.tool_integration_type,
                    tool_integration_contract_version = excluded.tool_integration_contract_version,
                    tool_upstream_base_url = excluded.tool_upstream_base_url,
                    tool_frontend_entry_point = excluded.tool_frontend_entry_point,
                    tool_health_path = excluded.tool_health_path,
                    tool_modes = excluded.tool_modes,
                    tool_delegation_targets = excluded.tool_delegation_targets,
                    tool_release_audience = excluded.tool_release_audience,
                    tool_allow_anonymous = excluded.tool_allow_anonymous,
                    tool_enabled = excluded.tool_enabled,
                    tool_created_at = excluded.tool_created_at,
                    tool_updated_at = excluded.tool_updated_at
                WHERE lower(trim(tool_registration.tool_key)) = excluded.tool_key
                """;

            AddIdParameter(command, "@tool_id", registration.Id, provider);
            AddParameter(command, "@tool_key", registration.Key);
            AddParameter(command, "@tool_kind", (short)registration.Kind);
            AddParameter(command, "@tool_slug", registration.Slug);
            AddParameter(command, "@tool_display_name", registration.DisplayName);
            AddParameter(command, "@tool_description", registration.Description);
            AddParameter(
                command,
                "@tool_integration_type",
                registration.IntegrationType.HasValue ? (short)registration.IntegrationType.Value : null);
            AddParameter(command, "@tool_integration_contract_version", registration.IntegrationContractVersion);
            AddParameter(command, "@tool_upstream_base_url", registration.UpstreamBaseUrl);
            AddParameter(command, "@tool_frontend_entry_point", registration.FrontendEntryPoint);
            AddParameter(command, "@tool_health_path", registration.HealthPath);
            AddStringListParameter(command, "@tool_modes", registration.Modes, provider);
            AddStringListParameter(
                command,
                "@tool_delegation_targets",
                registration.DelegationTargets,
                provider);
            AddParameter(command, "@tool_release_audience", (short)registration.ReleaseAudience);
            AddParameter(command, "@tool_allow_anonymous", registration.AllowAnonymous);
            AddParameter(command, "@tool_enabled", registration.Enabled);
            AddTimestampParameter(command, "@tool_created_at", registration.CreatedAt, provider);
            AddTimestampParameter(command, "@tool_updated_at", registration.UpdatedAt, provider);

            try
            {
                if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    var current = await GetByIdAsync(registration.Id, cancellationToken);
                    throw StableKeyChanged(registration.Id, current?.Key ?? "(unknown)", registration.Key);
                }
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                if (string.Equals(ex.ConstraintName, "ux_tool_registration_key_ci", StringComparison.Ordinal))
                {
                    throw DuplicateKey(registration.Key, ex);
                }

                if (string.Equals(ex.ConstraintName, "ux_tool_registration_slug_ci", StringComparison.Ordinal))
                {
                    throw DuplicateSlug(registration.Slug ?? string.Empty, ex);
                }

                throw;
            }
            catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
            {
                var duplicate = await GetByKeyAsync(registration.Key, cancellationToken);
                if (duplicate is not null && duplicate.Id != registration.Id)
                {
                    throw DuplicateKey(registration.Key, ex);
                }

                throw DuplicateSlug(registration.Slug ?? string.Empty, ex);
            }
        }
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var (connection, provider) = CreateConnection();
        await using (connection)
        {
            await connection.OpenAsync(cancellationToken);
            await EnsureSchemaAsync(connection, provider, cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM tool_registration WHERE tool_id = @tool_id";
            AddIdParameter(command, "@tool_id", id, provider);
            return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
        }
    }

    private async Task<ToolRegistration?> GetSingleAsync(
        string predicate,
        Action<DbCommand, ToolRegistryDatabaseProvider> addParameter,
        CancellationToken cancellationToken)
    {
        var (connection, provider) = CreateConnection();
        await using (connection)
        {
            await connection.OpenAsync(cancellationToken);
            await EnsureSchemaAsync(connection, provider, cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"{SelectColumns} WHERE {predicate}";
            addParameter(command, provider);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            return ReadRegistration(reader, provider);
        }
    }

    // Initialize the independent schema once per registry instance, serializing first use.
    private async Task EnsureSchemaAsync(
        DbConnection connection,
        ToolRegistryDatabaseProvider provider,
        CancellationToken cancellationToken)
    {
        if (_schemaEnsured)
        {
            return;
        }

        await _schemaGate.WaitAsync(cancellationToken);
        try
        {
            if (_schemaEnsured)
            {
                return;
            }

            await ToolRegistrySchema.EnsureCurrentAsync(connection, provider, cancellationToken);
            _schemaEnsured = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private (DbConnection Connection, ToolRegistryDatabaseProvider Provider) CreateConnection() =>
        _provider == ToolRegistryDatabaseProvider.Sqlite
            ? (new SqliteConnection(_connectionString), _provider)
            : (new NpgsqlConnection(_connectionString), _provider);

    private static void NormalizeRegistration(ToolRegistration registration)
    {
        registration.Slug = NullIfWhiteSpace(registration.Slug)?.ToLowerInvariant();
        registration.Key = NormalizeStableKey(registration.Key, registration.Slug);
        registration.DelegationTargets = NormalizeDelegationTargets(registration.DelegationTargets);
        if (!Enum.IsDefined(registration.ReleaseAudience))
        {
            throw new InvalidOperationException("Tool release audience is invalid.");
        }

        if (registration.Kind == ToolKind.Service)
        {
            registration.Slug = null;
            registration.IntegrationType = null;
            registration.IntegrationContractVersion = null;
            registration.FrontendEntryPoint = null;
            registration.ReleaseAudience = ToolReleaseAudience.Public;
            registration.AllowAnonymous = false;
        }
        else if (registration.ReleaseAudience != ToolReleaseAudience.Public)
        {
            registration.AllowAnonymous = false;
        }
    }

    private static string NormalizeStableKey(string? key, string? slug) =>
        NullIfWhiteSpace(key)?.ToLowerInvariant()
        ?? NullIfWhiteSpace(slug)?.ToLowerInvariant()
        ?? string.Empty;

    private static List<string> NormalizeDelegationTargets(
        IEnumerable<string>? targets) =>
        (targets ?? [])
            .Where(target => !string.IsNullOrWhiteSpace(target))
            .Select(target => target.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(target => target, StringComparer.Ordinal)
            .ToList();

    private static ToolRegistration ReadRegistration(DbDataReader reader, ToolRegistryDatabaseProvider provider) => new()
    {
        Id = ReadGuid(reader.GetValue(0)),
        Key = reader.GetString(1),
        Kind = (ToolKind)Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture),
        Slug = ReadNullableString(reader, 3),
        DisplayName = reader.GetString(4),
        Description = ReadNullableString(reader, 5),
        IntegrationType = reader.IsDBNull(6)
            ? null
            : (ToolIntegrationType)Convert.ToInt32(reader.GetValue(6), CultureInfo.InvariantCulture),
        IntegrationContractVersion = reader.IsDBNull(7)
            ? null
            : Convert.ToInt32(reader.GetValue(7), CultureInfo.InvariantCulture),
        UpstreamBaseUrl = ReadNullableString(reader, 8),
        FrontendEntryPoint = ReadNullableString(reader, 9),
        HealthPath = ReadNullableString(reader, 10),
        Modes = ReadStringList(reader.GetValue(11), provider),
        DelegationTargets = ReadStringList(reader.GetValue(12), provider),
        ReleaseAudience = ReadReleaseAudience(reader.GetValue(13)),
        AllowAnonymous = Convert.ToBoolean(reader.GetValue(14), CultureInfo.InvariantCulture),
        Enabled = Convert.ToBoolean(reader.GetValue(15), CultureInfo.InvariantCulture),
        CreatedAt = ReadTimestamp(reader.GetValue(16)),
        UpdatedAt = ReadTimestamp(reader.GetValue(17))
    };

    private static ToolReleaseAudience ReadReleaseAudience(object value)
    {
        var raw = Convert.ToInt32(value, CultureInfo.InvariantCulture);
        if (!Enum.IsDefined(typeof(ToolReleaseAudience), raw))
        {
            throw new InvalidOperationException($"Tool registration release audience '{raw}' is invalid.");
        }

        return (ToolReleaseAudience)raw;
    }

    private static Guid ReadGuid(object value) => value switch
    {
        Guid guid => guid,
        string text => Guid.Parse(text),
        _ => Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException("Tool registration ID is null."))
    };

    private static string? ReadNullableString(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static List<string> ReadStringList(object value, ToolRegistryDatabaseProvider provider)
    {
        if (provider == ToolRegistryDatabaseProvider.PostgreSql)
        {
            return value switch
            {
                string[] values => values.ToList(),
                IEnumerable<string> values => values.ToList(),
                _ => throw new InvalidOperationException("Tool registration string list is not a PostgreSQL text array.")
            };
        }

        var json = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "[]";
        return JsonSerializer.Deserialize<List<string>>(json) ?? [];
    }

    private static DateTimeOffset ReadTimestamp(object value) => value switch
    {
        DateTimeOffset timestamp => timestamp,
        DateTime timestamp when timestamp.Kind == DateTimeKind.Utc => new DateTimeOffset(timestamp),
        DateTime timestamp => new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)),
        string text => DateTimeOffset.Parse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind),
        _ => throw new InvalidOperationException("Tool registration timestamp has an unsupported database type.")
    };

    private static void AddIdParameter(
        DbCommand command,
        string name,
        Guid value,
        ToolRegistryDatabaseProvider provider) =>
        AddParameter(command, name, provider == ToolRegistryDatabaseProvider.Sqlite ? value.ToString("D") : value);

    private static void AddStringListParameter(
        DbCommand command,
        string name,
        IReadOnlyCollection<string> values,
        ToolRegistryDatabaseProvider provider)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        if (provider == ToolRegistryDatabaseProvider.PostgreSql)
        {
            parameter.Value = values.ToArray();
            if (parameter is NpgsqlParameter npgsqlParameter)
            {
                npgsqlParameter.NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text;
            }
        }
        else
        {
            parameter.Value = JsonSerializer.Serialize(values);
        }

        command.Parameters.Add(parameter);
    }

    private static void AddTimestampParameter(
        DbCommand command,
        string name,
        DateTimeOffset value,
        ToolRegistryDatabaseProvider provider) =>
        AddParameter(
            command,
            name,
            provider == ToolRegistryDatabaseProvider.Sqlite
                ? value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : value.ToUniversalTime().UtcDateTime);

    private static void AddParameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static InvalidOperationException StableKeyChanged(
        Guid id,
        string existingKey,
        string incomingKey) =>
        new($"The stable Tool registration key for '{id:D}' can not be changed from '{existingKey}' to '{incomingKey}'.");

    private static InvalidOperationException DuplicateKey(string key, Exception? innerException = null) =>
        new($"A Tool with key '{key}' already exists.", innerException);

    private static InvalidOperationException DuplicateSlug(string slug, Exception? innerException = null) =>
        new($"A Tool with slug '{slug}' already exists.", innerException);
}
