using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Toolsemble.Content;
using Toolsemble.Content.Storage;
using Toolsemble.Core.Modes;

namespace Toolsemble.Tests;

public sealed class ContentStorageTests
{
    [Fact]
    public async Task IndependentInstallationCanCreateReviseAndTransferContent()
    {
        using var fixture = new StoreFixture();
        IContentSourceRegistry sources = fixture.Registry;
        var modes = new[] { new SiteModeDefinition("museum", "Museum", "Museum", "museum") };
        var authoring = new RevisionAuthoringService(sources, modes);
        await new ContentStorageInitializer(sources).InitializeAsync();

        var document = authoring.GetNew("Draft").Document;
        document.Id = "exhibit-notes";
        document.Slug = "exhibit-notes";
        var created = await authoring.CreateAsync(document);
        Assert.Equal("exhibit-notes", created.Id);
        Assert.Equal(["museum"], created.VisibleInModes);

        var edit = await authoring.GetEditAsync("Draft", created.Slug);
        Assert.NotNull(edit);
        var stale = await authoring.GetEditAsync("Draft", created.Slug);
        edit.Document.Slug = "exhibit-notes-revised";
        edit.Document.Body += "\n\nRevised.";
        var updated = await authoring.SaveRevisionAsync(edit.Document);
        Assert.NotEqual(created.RevisionId, updated.RevisionId);
        await Assert.ThrowsAsync<ContentAuthoringConflictException>(() => authoring.SaveRevisionAsync(stale!.Document));

        await new ContentSourceTransferService(sources).CopyAsync("Draft", "Public", updated.Slug);
        var copied = await authoring.GetEditAsync("Public", updated.Slug);
        Assert.NotNull(copied);
        Assert.Equal(2, copied.History.Count);
        Assert.Contains("Revised.", copied.Document.Body);
        await using var context = sources.CreateContext("Public");
        var repository = new DatabaseContentRepository(context);
        Assert.Equal(updated.Id, (await repository.GetBySlugAsync(updated.Slug))!.Id);
        Assert.Contains(await context.Redirects.ToListAsync(), redirect =>
            redirect.Namespace == "articles" && redirect.Slug == created.Slug);
    }

    [Fact]
    public async Task PortableSchemaDoesNotApplyInstallationRegistrationMigrations()
    {
        using var fixture = new StoreFixture();
        IContentSourceRegistry sources = fixture.Registry;
        await using var context = sources.CreateContext("Draft");
        await ContentStorageSchema.EnsureCurrentAsync(context);
        await context.Database.ExecuteSqlRawAsync("""
            INSERT INTO tool_registration
                (tool_id, tool_key, tool_kind, tool_slug, tool_display_name, tool_integration_type,
                 tool_integration_contract_version, tool_modes, tool_delegation_targets, tool_allow_anonymous,
                 tool_enabled, tool_created_at, tool_updated_at)
            VALUES ('example-id', 'rules-core', 0, 'rules-core', 'Example', 0, NULL, '[]', '[]', 1, 1,
                    '2026-01-01', '2026-01-01')
            """);
        await ContentStorageSchema.EnsureCurrentAsync(context);
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT tool_integration_contract_version FROM tool_registration WHERE tool_key='rules-core'";
        Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync());
    }

    private sealed class StoreFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "toolsemble-content-" + Guid.NewGuid().ToString("N"));
        public ConfiguredContentSourceRegistry Registry { get; }

        public StoreFixture()
        {
            Directory.CreateDirectory(_directory);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ContentStorage:AuthoringSource"] = "Draft",
                    ["ContentStorage:Sources:Draft:Provider"] = "Sqlite",
                    ["ContentStorage:Sources:Draft:ConnectionString"] = "Draft",
                    ["ContentStorage:Sources:Public:Provider"] = "Sqlite",
                    ["ContentStorage:Sources:Public:ConnectionString"] = "Public",
                    ["ConnectionStrings:Draft"] = "Data Source=draft.db;Pooling=False",
                    ["ConnectionStrings:Public"] = "Data Source=public.db;Pooling=False",
                    ["ContentStorage:GlobalSources:0"] = "Public"
                }).Build();
            Registry = new ConfiguredContentSourceRegistry(configuration, _directory);
        }

        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }
}
