using System.Data;
using System.Data.Common;
using System.Globalization;

namespace Toolsemble.Tools.Storage;

public enum ToolRegistryDatabaseProvider { Sqlite, PostgreSql }

/// <summary>Maintains the Tool registry schema independently of content or identity tables.
/// Returns whether a legacy migration introduced delegation targets, allowing a consumer
/// to apply its own historical data policy after the structural migration commits.</summary>
public static class ToolRegistrySchema
{
    /// <summary>Upgrades the registry structure in one transaction, preserving existing IDs and access restrictions.</summary>
    public static async Task<bool> EnsureCurrentAsync(DbConnection connection,
        ToolRegistryDatabaseProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var sqlite = provider == ToolRegistryDatabaseProvider.Sqlite;
            var exists = await HasColumnAsync("tool_id");
            var addedDelegationTargets = false;
            if (exists && !await HasColumnAsync("tool_key"))
            {
                if (!await HasColumnAsync("tool_integration_contract_version"))
                    await ExecuteAsync(sqlite ? SqliteAddToolIntegrationContractVersion : PostgresEnsureToolIntegrationContractVersion);

                if (!await HasColumnAsync("tool_delegation_targets"))
                {
                    await ExecuteAsync(sqlite ? SqliteAddToolDelegationTargets : PostgresEnsureToolDelegationTargets);
                    addedDelegationTargets = true;
                }

                // Establish the old column before the SQLite table copy so any existing
                // audience restriction survives the migration.
                if (sqlite && !await HasColumnAsync("tool_release_audience"))
                    await ExecuteAsync("ALTER TABLE tool_registration ADD COLUMN tool_release_audience INTEGER NOT NULL DEFAULT 2;");
                await ExecuteAsync(sqlite ? SqliteMigrateLegacyToolRegistry : PostgresMigrateLegacyToolRegistry);
            }

            await ExecuteAsync(sqlite ? SqliteCreateToolRegistrySchema : PostgresCreateToolRegistrySchema);
            if (!await HasColumnAsync("tool_release_audience"))
                await ExecuteAsync(sqlite
                    ? "ALTER TABLE tool_registration ADD COLUMN tool_release_audience INTEGER NOT NULL DEFAULT 2;"
                    : "ALTER TABLE tool_registration ADD COLUMN IF NOT EXISTS tool_release_audience smallint NOT NULL DEFAULT 2;");

            await transaction.CommitAsync(cancellationToken);
            return addedDelegationTargets;

            async Task<bool> HasColumnAsync(string column)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sqlite
                    ? "SELECT COUNT(*) FROM pragma_table_info('tool_registration') WHERE name=@column"
                    : "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema=current_schema() AND table_name='tool_registration' AND column_name=@column";
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@column";
                parameter.Value = column;
                command.Parameters.Add(parameter);
                return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) > 0;
            }

            async Task ExecuteAsync(string sql)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        finally
        {
            if (close) await connection.CloseAsync();
        }
    }

    private const string SqliteCreateToolRegistrySchema = """
        CREATE TABLE IF NOT EXISTS tool_registration (
            tool_id TEXT NOT NULL PRIMARY KEY,
            tool_key TEXT NOT NULL,
            tool_kind INTEGER NOT NULL DEFAULT 0,
            tool_slug TEXT NULL,
            tool_display_name TEXT NOT NULL,
            tool_description TEXT NULL,
            tool_integration_type INTEGER NULL,
            tool_integration_contract_version INTEGER NULL,
            tool_upstream_base_url TEXT NULL,
            tool_frontend_entry_point TEXT NULL,
            tool_health_path TEXT NULL,
            tool_modes TEXT NOT NULL DEFAULT '[]',
            tool_delegation_targets TEXT NOT NULL DEFAULT '[]',
            tool_release_audience INTEGER NOT NULL DEFAULT 2,
            tool_allow_anonymous INTEGER NOT NULL DEFAULT 1,
            tool_enabled INTEGER NOT NULL DEFAULT 0,
            tool_created_at TEXT NOT NULL,
            tool_updated_at TEXT NOT NULL,
            CONSTRAINT ck_tool_registration_kind CHECK (tool_kind IN (0, 1)),
            CONSTRAINT ck_tool_registration_integration_type
                CHECK (tool_integration_type IS NULL OR tool_integration_type IN (0, 1)),
            CONSTRAINT ck_tool_registration_key_not_empty
                CHECK (length(trim(tool_key)) > 0),
            CONSTRAINT ck_tool_registration_application_shape
                CHECK ((tool_kind = 0 AND tool_slug IS NOT NULL AND length(trim(tool_slug)) > 0 AND tool_integration_type IS NOT NULL)
                    OR (tool_kind = 1 AND tool_slug IS NULL AND tool_integration_type IS NULL
                        AND tool_integration_contract_version IS NULL AND tool_frontend_entry_point IS NULL)),
            CONSTRAINT ck_tool_registration_display_name_not_empty
                CHECK (length(trim(tool_display_name)) > 0));
        CREATE UNIQUE INDEX IF NOT EXISTS ux_tool_registration_key_ci
            ON tool_registration(lower(tool_key));
        CREATE UNIQUE INDEX IF NOT EXISTS ux_tool_registration_slug_ci
            ON tool_registration(lower(tool_slug)) WHERE tool_slug IS NOT NULL;
        """;

    private const string PostgresCreateToolRegistrySchema = """
        CREATE TABLE IF NOT EXISTS tool_registration (
            tool_id uuid NOT NULL,
            tool_key text NOT NULL,
            tool_kind smallint NOT NULL DEFAULT 0,
            tool_slug text NULL,
            tool_display_name text NOT NULL,
            tool_description text NULL,
            tool_integration_type smallint NULL,
            tool_integration_contract_version integer NULL,
            tool_upstream_base_url text NULL,
            tool_frontend_entry_point text NULL,
            tool_health_path text NULL,
            tool_modes text[] NOT NULL DEFAULT ARRAY[]::text[],
            tool_delegation_targets text[] NOT NULL DEFAULT ARRAY[]::text[],
            tool_release_audience smallint NOT NULL DEFAULT 2,
            tool_allow_anonymous boolean NOT NULL DEFAULT true,
            tool_enabled boolean NOT NULL DEFAULT false,
            tool_created_at timestamp with time zone NOT NULL,
            tool_updated_at timestamp with time zone NOT NULL,
            CONSTRAINT pk_tool_registration PRIMARY KEY (tool_id),
            CONSTRAINT ck_tool_registration_kind CHECK (tool_kind IN (0, 1)),
            CONSTRAINT ck_tool_registration_integration_type
                CHECK (tool_integration_type IS NULL OR tool_integration_type IN (0, 1)),
            CONSTRAINT ck_tool_registration_key_not_empty
                CHECK (length(btrim(tool_key)) > 0),
            CONSTRAINT ck_tool_registration_application_shape
                CHECK ((tool_kind = 0 AND tool_slug IS NOT NULL AND length(btrim(tool_slug)) > 0 AND tool_integration_type IS NOT NULL)
                    OR (tool_kind = 1 AND tool_slug IS NULL AND tool_integration_type IS NULL
                        AND tool_integration_contract_version IS NULL AND tool_frontend_entry_point IS NULL)),
            CONSTRAINT ck_tool_registration_display_name_not_empty
                CHECK (length(btrim(tool_display_name)) > 0));
        CREATE UNIQUE INDEX IF NOT EXISTS ux_tool_registration_key_ci
            ON tool_registration(lower(tool_key));
        CREATE UNIQUE INDEX IF NOT EXISTS ux_tool_registration_slug_ci
            ON tool_registration(lower(tool_slug)) WHERE tool_slug IS NOT NULL;
        """;

    private const string SqliteAddToolIntegrationContractVersion = """
        ALTER TABLE tool_registration
        ADD COLUMN tool_integration_contract_version INTEGER NULL;
        """;

    private const string PostgresEnsureToolIntegrationContractVersion = """
        ALTER TABLE tool_registration
        ADD COLUMN IF NOT EXISTS tool_integration_contract_version integer NULL;
        """;

    private const string SqliteAddToolDelegationTargets = """
        ALTER TABLE tool_registration
        ADD COLUMN tool_delegation_targets TEXT NOT NULL DEFAULT '[]';
        """;

    private const string PostgresEnsureToolDelegationTargets = """
        ALTER TABLE tool_registration
        ADD COLUMN IF NOT EXISTS tool_delegation_targets text[] NOT NULL DEFAULT ARRAY[]::text[];
        """;

    private const string SqliteMigrateLegacyToolRegistry = """
        ALTER TABLE tool_registration RENAME TO tool_registration_legacy_headless;
        DROP INDEX IF EXISTS ux_tool_registration_slug_ci;
        CREATE TABLE tool_registration (
            tool_id TEXT NOT NULL PRIMARY KEY,
            tool_key TEXT NOT NULL,
            tool_kind INTEGER NOT NULL DEFAULT 0,
            tool_slug TEXT NULL,
            tool_display_name TEXT NOT NULL,
            tool_description TEXT NULL,
            tool_integration_type INTEGER NULL,
            tool_integration_contract_version INTEGER NULL,
            tool_upstream_base_url TEXT NULL,
            tool_frontend_entry_point TEXT NULL,
            tool_health_path TEXT NULL,
            tool_modes TEXT NOT NULL DEFAULT '[]',
            tool_delegation_targets TEXT NOT NULL DEFAULT '[]',
            tool_release_audience INTEGER NOT NULL DEFAULT 2,
            tool_allow_anonymous INTEGER NOT NULL DEFAULT 1,
            tool_enabled INTEGER NOT NULL DEFAULT 0,
            tool_created_at TEXT NOT NULL,
            tool_updated_at TEXT NOT NULL,
            CONSTRAINT ck_tool_registration_kind CHECK (tool_kind IN (0, 1)),
            CONSTRAINT ck_tool_registration_integration_type
                CHECK (tool_integration_type IS NULL OR tool_integration_type IN (0, 1)),
            CONSTRAINT ck_tool_registration_key_not_empty CHECK (length(trim(tool_key)) > 0),
            CONSTRAINT ck_tool_registration_application_shape
                CHECK ((tool_kind = 0 AND tool_slug IS NOT NULL AND length(trim(tool_slug)) > 0 AND tool_integration_type IS NOT NULL)
                    OR (tool_kind = 1 AND tool_slug IS NULL AND tool_integration_type IS NULL
                        AND tool_integration_contract_version IS NULL AND tool_frontend_entry_point IS NULL)),
            CONSTRAINT ck_tool_registration_display_name_not_empty CHECK (length(trim(tool_display_name)) > 0));
        INSERT INTO tool_registration (
            tool_id, tool_key, tool_kind, tool_slug, tool_display_name, tool_description,
            tool_integration_type, tool_integration_contract_version, tool_upstream_base_url,
            tool_frontend_entry_point, tool_health_path, tool_modes, tool_delegation_targets,
            tool_release_audience, tool_allow_anonymous, tool_enabled, tool_created_at, tool_updated_at)
        SELECT
            tool_id, lower(trim(tool_slug)), 0, tool_slug, tool_display_name, tool_description,
            tool_integration_type, tool_integration_contract_version, tool_upstream_base_url,
            tool_frontend_entry_point, tool_health_path, tool_modes, tool_delegation_targets,
            tool_release_audience, tool_allow_anonymous, tool_enabled, tool_created_at, tool_updated_at
        FROM tool_registration_legacy_headless;
        DROP TABLE tool_registration_legacy_headless;
        CREATE UNIQUE INDEX ux_tool_registration_key_ci ON tool_registration(lower(tool_key));
        CREATE UNIQUE INDEX ux_tool_registration_slug_ci
            ON tool_registration(lower(tool_slug)) WHERE tool_slug IS NOT NULL;
        """;

    private const string PostgresMigrateLegacyToolRegistry = """
        DROP INDEX IF EXISTS ux_tool_registration_slug_ci;
        ALTER TABLE tool_registration RENAME COLUMN tool_slug TO tool_key;
        ALTER TABLE tool_registration ADD COLUMN tool_kind smallint NOT NULL DEFAULT 0;
        ALTER TABLE tool_registration ADD COLUMN tool_slug text NULL;
        UPDATE tool_registration SET tool_key = lower(btrim(tool_key)), tool_slug = tool_key;
        ALTER TABLE tool_registration ALTER COLUMN tool_integration_type DROP NOT NULL;
        ALTER TABLE tool_registration DROP CONSTRAINT IF EXISTS ck_tool_registration_integration_type;
        ALTER TABLE tool_registration DROP CONSTRAINT IF EXISTS ck_tool_registration_slug_not_empty;
        ALTER TABLE tool_registration ADD CONSTRAINT ck_tool_registration_kind CHECK (tool_kind IN (0, 1));
        ALTER TABLE tool_registration ADD CONSTRAINT ck_tool_registration_integration_type
            CHECK (tool_integration_type IS NULL OR tool_integration_type IN (0, 1));
        ALTER TABLE tool_registration ADD CONSTRAINT ck_tool_registration_key_not_empty
            CHECK (length(btrim(tool_key)) > 0);
        ALTER TABLE tool_registration ADD CONSTRAINT ck_tool_registration_application_shape
            CHECK ((tool_kind = 0 AND tool_slug IS NOT NULL AND length(btrim(tool_slug)) > 0 AND tool_integration_type IS NOT NULL)
                OR (tool_kind = 1 AND tool_slug IS NULL AND tool_integration_type IS NULL
                    AND tool_integration_contract_version IS NULL AND tool_frontend_entry_point IS NULL));
        CREATE UNIQUE INDEX ux_tool_registration_key_ci ON tool_registration(lower(tool_key));
        CREATE UNIQUE INDEX ux_tool_registration_slug_ci
            ON tool_registration(lower(tool_slug)) WHERE tool_slug IS NOT NULL;
        """;
}
