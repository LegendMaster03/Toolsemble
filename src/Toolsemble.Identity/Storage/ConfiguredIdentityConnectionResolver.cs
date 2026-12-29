using Microsoft.Data.Sqlite;
using Npgsql;

namespace Toolsemble.Identity;

/// <summary>
/// Resolves deployment-supplied Identity database credentials and provider
/// settings. Identity is global across site modes, not a per-mode database.
/// </summary>
public static class ConfiguredIdentityConnectionResolver
{
    public static string Resolve(IConfiguration configuration, string? contentRootPath = null, IdentityConnectionDefaults? defaults = null)
    {
        defaults ??= new("toolsemble_identity", "toolsemble_identity", "toolsemble");
        var section = configuration.GetSection(IdentityStorageOptions.SectionName);
        var provider = section["Provider"] ?? "PostgreSQL";

        var configuredConnectionString = configuration.GetConnectionString("IdentityDatabase");
        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            return ResolveConfiguredConnectionString(configuredConnectionString, provider, contentRootPath);
        }

        var directConnectionString = section["ConnectionString"];
        if (!string.IsNullOrWhiteSpace(directConnectionString))
        {
            return ResolveConfiguredConnectionString(directConnectionString, provider, contentRootPath);
        }

        if (!string.Equals(provider, "PostgreSQL", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Identity storage provider '{provider}' is not supported.");
        }

        var password = section["Password"];
        var passwordFile = section["PasswordFile"];
        if (string.IsNullOrWhiteSpace(password) && !string.IsNullOrWhiteSpace(passwordFile))
        {
            if (!File.Exists(passwordFile))
            {
                throw new InvalidOperationException($"Identity database password file '{passwordFile}' does not exist.");
            }

            password = File.ReadAllText(passwordFile).Trim();
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Identity database credentials are not configured. Set ConnectionStrings:IdentityDatabase, IdentityStorage:Password, or IdentityStorage:PasswordFile.");
        }

        var port = 5432;
        if (int.TryParse(section["Port"], out var configuredPort))
        {
            port = configuredPort;
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = section["Host"] ?? "localhost",
            Port = port,
            Database = section["Database"] ?? defaults.Database,
            Username = section["Username"] ?? defaults.Username,
            Password = password,
            ApplicationName = defaults.ApplicationName
        };

        return builder.ConnectionString;
    }

    private static string ResolveConfiguredConnectionString(
        string connectionString,
        string provider,
        string? contentRootPath)
    {
        if (!string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(provider, "SQLite", StringComparison.OrdinalIgnoreCase))
        {
            return connectionString;
        }

        var sqlite = new SqliteConnectionStringBuilder(connectionString);
        if (!Path.IsPathRooted(sqlite.DataSource) && !string.IsNullOrWhiteSpace(contentRootPath))
        {
            sqlite.DataSource = Path.GetFullPath(Path.Combine(contentRootPath, sqlite.DataSource));
        }

        return sqlite.ConnectionString;
    }
}

public sealed record IdentityConnectionDefaults(string Database, string Username, string ApplicationName);
