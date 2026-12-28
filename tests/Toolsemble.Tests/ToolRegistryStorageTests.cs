using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Toolsemble.Content.Storage;
using Toolsemble.Tools;
using Toolsemble.Tools.Storage;

namespace Toolsemble.Tests;

public sealed class ToolRegistryStorageTests
{
    [Fact]
    public async Task IndependentRegistryCreatesOnlyItsOwnSchemaAndPreservesStableIdentity()
    {
        var path = Path.Combine(Path.GetTempPath(), $"toolsemble-registry-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={path};Pooling=False";
        try
        {
            var registry = new RelationalToolRegistry(ToolRegistryDatabaseProvider.Sqlite, connectionString);
            Assert.Empty(await registry.GetAllAsync());
            var tool = Tool("example");
            await registry.SaveAsync(tool);
            Assert.Empty((await registry.GetByKeyAsync("EXAMPLE"))!.DelegationTargets);
            Assert.Equal(tool.Id, (await registry.GetBySlugAsync("EXAMPLE"))!.Id);
            tool.Key = "changed";
            await Assert.ThrowsAsync<InvalidOperationException>(() => registry.SaveAsync(tool));

            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='content_page'";
                Assert.Equal(0L, await command.ExecuteScalarAsync());
            }

            // A host may deliberately share the two stores regardless of initialization order.
            await using var content = new ContentDbContext(new DbContextOptionsBuilder<ContentDbContext>()
                .UseSqlite(connectionString).Options);
            await ContentStorageSchema.EnsureCurrentAsync(content);
            Assert.Empty(await content.Pages.ToListAsync());
            Assert.Equal(tool.Id, (await registry.GetByKeyAsync("example"))!.Id);
            Assert.True(await registry.DeleteAsync(tool.Id));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task InitialDelegationDefaultsAreExplicitAndDoNotReappearOnUpdate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"toolsemble-defaults-{Guid.NewGuid():N}.db");
        try
        {
            var registry = new RelationalToolRegistry(ToolRegistryDatabaseProvider.Sqlite, $"Data Source={path};Pooling=False",
                key => key == "source" ? ["destination", "Destination"] : []);
            var tool = Tool("source");
            await registry.SaveAsync(tool);
            Assert.Equal(["destination"], (await registry.GetByIdAsync(tool.Id))!.DelegationTargets);
            tool.DelegationTargets.Clear();
            await registry.SaveAsync(tool);
            Assert.Empty((await registry.GetByIdAsync(tool.Id))!.DelegationTargets);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacySlugRegistryMigratesIdempotentlyAndPreservesReleaseAudience(bool existingAudience)
    {
        var path = Path.Combine(Path.GetTempPath(), $"toolsemble-legacy-{Guid.NewGuid():N}.db");
        var cs = $"Data Source={path};Pooling=False";
        try
        {
            var id = Guid.NewGuid();
            await using var connection = new SqliteConnection(cs);
            await connection.OpenAsync();
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE tool_registration (
                        tool_id TEXT PRIMARY KEY, tool_slug TEXT NOT NULL, tool_display_name TEXT NOT NULL,
                        tool_description TEXT NULL, tool_integration_type INTEGER NOT NULL,
                        tool_upstream_base_url TEXT NULL, tool_frontend_entry_point TEXT NULL,
                        tool_health_path TEXT NULL, tool_modes TEXT NOT NULL, tool_allow_anonymous INTEGER NOT NULL,
                        tool_enabled INTEGER NOT NULL, tool_created_at TEXT NOT NULL, tool_updated_at TEXT NOT NULL);
                    INSERT INTO tool_registration VALUES (@id, 'example', 'Example', NULL, 0, 'http://example', '/app.js',
                        NULL, '["museum"]', 0, 1, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                    """;
                cmd.Parameters.AddWithValue("@id", id.ToString("D"));
                await cmd.ExecuteNonQueryAsync();
                if (existingAudience)
                {
                    cmd.Parameters.Clear();
                    cmd.CommandText = "ALTER TABLE tool_registration ADD COLUMN tool_release_audience INTEGER NOT NULL DEFAULT 1";
                    await cmd.ExecuteNonQueryAsync();
                }
            }
            Assert.True(await ToolRegistrySchema.EnsureCurrentAsync(connection, ToolRegistryDatabaseProvider.Sqlite));
            Assert.False(await ToolRegistrySchema.EnsureCurrentAsync(connection, ToolRegistryDatabaseProvider.Sqlite));
            var registry = new RelationalToolRegistry(ToolRegistryDatabaseProvider.Sqlite, cs);
            var result = (await registry.GetByKeyAsync("example"))!;
            Assert.Equal(id, result.Id);
            Assert.Equal(["museum"], result.Modes);
            Assert.Equal(existingAudience ? ToolReleaseAudience.Testing : ToolReleaseAudience.Public, result.ReleaseAudience);
            Assert.Empty(result.DelegationTargets);
        }
        finally { File.Delete(path); }
    }

    private static ToolRegistration Tool(string key) => new()
    {
        Id = Guid.NewGuid(), Key = key, Slug = key, DisplayName = key, Modes = ["museum"],
        IntegrationType = ToolIntegrationType.ProxiedApplication, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
    };
}
