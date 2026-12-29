using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Toolsemble.Tools.Storage;

namespace Toolsemble.Content.Storage;

/// <summary>
/// Maintains shared content and Tool-registry storage compatibility on SQLite
/// and PostgreSQL, separate from an installation's domain migrations.
/// </summary>
public static class ContentStorageSchema
{
    public static async Task EnsureCurrentAsync(
        ContentDbContext context,
        CancellationToken cancellationToken = default)
    {
        if (!await context.Database.EnsureCreatedAsync(cancellationToken))
        {
            // EnsureCreated returns false whenever any table exists, including tables
            // belonging to a separately initialized registry or installation.
            var hasContent = context.Database.IsSqlite()
                ? await HasTableAsync(context, "content_page", cancellationToken)
                : context.Database.IsNpgsql()
                    ? await HasPostgresColumnAsync(context, "content_page", "page_id", cancellationToken)
                    : throw new NotSupportedException("Unsupported content database provider.");
            if (!hasContent)
            {
                await context.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(cancellationToken);
            }
            else if (context.Database.IsSqlite())
            {
                if (!await HasTableAsync(context, "content_page_asset", cancellationToken))
                {
                    await context.Database.ExecuteSqlRawAsync(
                        SqliteCreateMediaSchema,
                        cancellationToken);
                }
            }
            else if (context.Database.IsNpgsql())
            {
                await context.Database.ExecuteSqlRawAsync(PostgresEnsureMediaSchema, cancellationToken);
            }
            else
            {
                throw new NotSupportedException(
                    $"Content database provider '{context.Database.ProviderName}' is not supported by the schema initializer.");
            }
        }

        await context.Database.ExecuteSqlRawAsync(
            context.Database.IsSqlite() ? SqliteCreateDependencySchema : PostgresCreateDependencySchema,
            cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            context.Database.IsSqlite() ? SqliteCreateRedirectSchema : PostgresCreateRedirectSchema,
            cancellationToken);

        var provider = context.Database.IsSqlite()
            ? ToolRegistryDatabaseProvider.Sqlite : ToolRegistryDatabaseProvider.PostgreSql;
        var addedDelegationTargets = await ToolRegistrySchema.EnsureCurrentAsync(
            context.Database.GetDbConnection(), provider, cancellationToken);
        await context.Compatibility.ApplyToolRegistrationMigrationsAsync(context, addedDelegationTargets, cancellationToken);
    }

    private static async Task<bool> HasTableAsync(
        ContentDbContext context,
        string tableName,
        CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != System.Data.ConnectionState.Open;
        if (close) await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$name";
            parameter.Value = tableName;
            command.Parameters.Add(parameter);
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
        }
        finally
        {
            if (close) await context.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> HasPostgresColumnAsync(
        ContentDbContext context,
        string tableName,
        string columnName,
        CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != System.Data.ConnectionState.Open;
        if (close) await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*)
                FROM information_schema.columns
                WHERE table_schema = current_schema()
                  AND table_name = @table_name
                  AND column_name = @column_name
                """;
            var tableParameter = command.CreateParameter();
            tableParameter.ParameterName = "@table_name";
            tableParameter.Value = tableName;
            command.Parameters.Add(tableParameter);
            var columnParameter = command.CreateParameter();
            columnParameter.ParameterName = "@column_name";
            columnParameter.Value = columnName;
            command.Parameters.Add(columnParameter);
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
        }
        finally
        {
            if (close) await context.Database.CloseConnectionAsync();
        }
    }

    private const string SqliteCreateMediaSchema = """
        CREATE TABLE IF NOT EXISTS content_asset (
            asset_id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            asset_key TEXT NOT NULL, asset_file_name TEXT NOT NULL,
            asset_media_type TEXT NOT NULL, asset_length INTEGER NOT NULL,
            asset_sha256 TEXT NOT NULL, asset_created_utc TEXT NOT NULL, asset_data BLOB NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS IX_content_asset_asset_key ON content_asset(asset_key);
        CREATE INDEX IF NOT EXISTS IX_content_asset_asset_sha256 ON content_asset(asset_sha256);
        CREATE TABLE IF NOT EXISTS content_page_asset (
            page_id INTEGER NOT NULL, asset_id INTEGER NOT NULL, relationship TEXT NOT NULL,
            PRIMARY KEY(page_id, asset_id),
            FOREIGN KEY(page_id) REFERENCES content_page(page_id) ON DELETE CASCADE,
            FOREIGN KEY(asset_id) REFERENCES content_asset(asset_id) ON DELETE CASCADE);
        CREATE INDEX IF NOT EXISTS IX_content_page_asset_asset_id ON content_page_asset(asset_id);
        CREATE TABLE IF NOT EXISTS content_revision_asset (
            revision_id INTEGER NOT NULL, asset_key TEXT NOT NULL, relationship TEXT NOT NULL,
            PRIMARY KEY(revision_id, asset_key),
            FOREIGN KEY(revision_id) REFERENCES content_revision(revision_id) ON DELETE CASCADE);
        CREATE INDEX IF NOT EXISTS IX_content_revision_asset_asset_key ON content_revision_asset(asset_key);
        """;

    private const string SqliteCreateDependencySchema = """
        CREATE TABLE IF NOT EXISTS content_page_asset_dependency (
            page_id INTEGER NOT NULL, asset_source_key TEXT NOT NULL, asset_key TEXT NOT NULL,
            PRIMARY KEY(page_id, asset_source_key, asset_key),
            FOREIGN KEY(page_id) REFERENCES content_page(page_id) ON DELETE CASCADE);
        CREATE INDEX IF NOT EXISTS IX_content_page_asset_dependency_asset_key
            ON content_page_asset_dependency(asset_key);
        """;

    private const string PostgresEnsureMediaSchema = """
        CREATE TABLE IF NOT EXISTS content_asset (
            asset_id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            asset_key text NOT NULL, asset_file_name text NOT NULL, asset_media_type text NOT NULL,
            asset_length bigint NOT NULL, asset_sha256 text NOT NULL,
            asset_created_utc timestamp with time zone NOT NULL, asset_data bytea NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_content_asset_asset_key" ON content_asset(asset_key);
        CREATE INDEX IF NOT EXISTS "IX_content_asset_asset_sha256" ON content_asset(asset_sha256);
        CREATE TABLE IF NOT EXISTS content_page_asset (
            page_id bigint NOT NULL, asset_id bigint NOT NULL, relationship text NOT NULL,
            PRIMARY KEY(page_id,asset_id),
            FOREIGN KEY(page_id) REFERENCES content_page(page_id) ON DELETE CASCADE,
            FOREIGN KEY(asset_id) REFERENCES content_asset(asset_id) ON DELETE CASCADE);
        CREATE INDEX IF NOT EXISTS "IX_content_page_asset_asset_id" ON content_page_asset(asset_id);
        CREATE TABLE IF NOT EXISTS content_revision_asset (
            revision_id bigint NOT NULL, asset_key text NOT NULL, relationship text NOT NULL,
            PRIMARY KEY(revision_id,asset_key),
            FOREIGN KEY(revision_id) REFERENCES content_revision(revision_id) ON DELETE CASCADE);
        CREATE INDEX IF NOT EXISTS "IX_content_revision_asset_asset_key" ON content_revision_asset(asset_key);
        """;

    private const string PostgresCreateDependencySchema = """
        CREATE TABLE IF NOT EXISTS content_page_asset_dependency (
            page_id bigint NOT NULL, asset_source_key text NOT NULL, asset_key text NOT NULL,
            PRIMARY KEY(page_id, asset_source_key, asset_key),
            FOREIGN KEY(page_id) REFERENCES content_page(page_id) ON DELETE CASCADE);
        CREATE INDEX IF NOT EXISTS "IX_content_page_asset_dependency_asset_key"
            ON content_page_asset_dependency(asset_key);
        """;

    private const string SqliteCreateRedirectSchema = """
        CREATE TABLE IF NOT EXISTS content_redirect (
            redirect_id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            redirect_namespace TEXT NOT NULL,
            redirect_slug TEXT NOT NULL,
            redirect_page_id INTEGER NOT NULL,
            redirect_created_utc TEXT NOT NULL,
            FOREIGN KEY(redirect_page_id) REFERENCES content_page(page_id) ON DELETE CASCADE);
        CREATE UNIQUE INDEX IF NOT EXISTS IX_content_redirect_redirect_namespace_redirect_slug
            ON content_redirect(redirect_namespace, redirect_slug);
        CREATE INDEX IF NOT EXISTS IX_content_redirect_redirect_page_id
            ON content_redirect(redirect_page_id);
        """;

    private const string PostgresCreateRedirectSchema = """
        CREATE TABLE IF NOT EXISTS content_redirect (
            redirect_id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            redirect_namespace text NOT NULL,
            redirect_slug text NOT NULL,
            redirect_page_id bigint NOT NULL,
            redirect_created_utc timestamp with time zone NOT NULL,
            FOREIGN KEY(redirect_page_id) REFERENCES content_page(page_id) ON DELETE CASCADE);
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_content_redirect_redirect_namespace_redirect_slug"
            ON content_redirect(redirect_namespace, redirect_slug);
        CREATE INDEX IF NOT EXISTS "IX_content_redirect_redirect_page_id"
            ON content_redirect(redirect_page_id);
        """;

}
