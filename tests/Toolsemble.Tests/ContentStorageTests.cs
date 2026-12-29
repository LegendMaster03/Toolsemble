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

    [Fact]
    public async Task ScopedCatalogAndMediaNeverExposeAnotherModeOrShadowedPage()
    {
        using var fixture = new StoreFixture();
        IContentSourceRegistry sources = fixture.Registry;
        var authoring = new RevisionAuthoringService(sources,
        [
            new SiteModeDefinition("museum", "Museum", "Museum", "museum"),
            new SiteModeDefinition("library", "Library", "Library", "library")
        ]);
        await new ContentStorageInitializer(sources).InitializeAsync();

        var accessor = new TestScopeAccessor { Scope = new() { ActiveModeId = "museum" } };
        var repository = new ScopedContentRepository(accessor, sources);
        var catalog = new ContentCatalogReader(repository);
        var assets = new ScopedContentAssetService(sources, accessor, catalog.GetForDetailAsync);

        // Both modes compose the same public sources; publication must still be mode-scoped.
        var draft = authoring.GetNew("Draft").Document;
        draft.Id = "exhibit";
        draft.Slug = "exhibit";
        draft.VisibleModesSelection = ["museum"];
        await authoring.CreateAsync(draft);

        byte[] png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
        using var stream = new MemoryStream(png);
        var asset = await assets.UploadAsync("Draft", "image.png", "image/png", stream, png.Length);
        await assets.AttachAsync("Draft", "exhibit", "Draft", asset.AssetKey);
        var edit = await authoring.GetEditAsync("Draft", "exhibit");
        edit!.Document.Body += $"\n\n{asset.MarkdownReference}";
        await authoring.SaveRevisionAsync(edit.Document);

        Assert.NotNull(await catalog.GetForDetailAsync("exhibit", accessor.Scope));
        Assert.NotNull(await assets.GetForRequestAsync(asset.AssetKey, asset.FileName));

        accessor.Scope = new() { ActiveModeId = "library" };
        Assert.Null(await catalog.GetForDetailAsync("exhibit", accessor.Scope));
        Assert.Null(await assets.GetForRequestAsync(asset.AssetKey, asset.FileName));

        accessor.Scope = new()
        {
            ActiveModeId = "library", IsSyntheticPreview = true, HasDeveloperInspection = true,
            HasSourceOverride = true, EnabledSources = new HashSet<string> { "Draft" }
        };
        Assert.NotNull(await catalog.GetForDetailAsync("exhibit", accessor.Scope));
        Assert.NotNull(await assets.GetForRequestAsync(asset.AssetKey, asset.FileName));

        accessor.Scope = accessor.Scope with { EnabledSources = new HashSet<string>() };
        Assert.Null(await catalog.GetForDetailAsync("exhibit", accessor.Scope));
        Assert.Null(await assets.GetForRequestAsync(asset.AssetKey, asset.FileName));

        // A higher-precedence revision with the same stable ID makes the older image private.
        var replacement = authoring.GetNew("Public").Document;
        replacement.Id = "exhibit";
        replacement.Slug = "exhibit";
        replacement.VisibleModesSelection = ["museum"];
        await authoring.CreateAsync(replacement);
        accessor.Scope = new() { ActiveModeId = "museum" };
        Assert.Equal("Public", (await catalog.GetForDetailAsync("exhibit", accessor.Scope))!.SourceKey);
        Assert.Null(await assets.GetForRequestAsync(asset.AssetKey, asset.FileName));
    }

    [Fact]
    public void SourceOverrideRequiresSyntheticDeveloperAuthorityAndHomepageIsModeScoped()
    {
        using var fixture = new StoreFixture();
        IContentSourceRegistry sources = fixture.Registry;
        var scope = new ContentReadScope
        {
            ActiveModeId = "museum", HasDeveloperInspection = true, HasSourceOverride = true,
            EnabledSources = new HashSet<string> { "Public" }
        };
        Assert.Equal(["Draft", "Public"], sources.SelectForScope(scope).Select(source => source.Key));
        Assert.Equal(["Public"], sources.SelectForScope(scope with { IsSyntheticPreview = true }).Select(source => source.Key));
        Assert.Empty(sources.SelectForScope(ContentReadScope.NoRequest));

        var composer = new HomepageContentComposer(new ContentPageComposer(new ContentBodyRenderer([]), []), sources);
        var chosen = composer.Compose(scope with { IsSyntheticPreview = true },
        [
            new ContentItem { Id = "museum-home", Body = "Museum", VisibleInModes = ["museum"] },
            new ContentItem { Id = "library-home", Body = "Library", VisibleInModes = ["library"], RevisionId = 100 }
        ]);
        Assert.Equal("museum-home", chosen!.Item.Id);
    }

    private sealed class TestScopeAccessor : IContentReadScopeAccessor
    {
        public ContentReadScope Scope { get; set; } = ContentReadScope.NoRequest;
        public ContentReadScope GetCurrent() => Scope;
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
                    ["ContentStorage:GlobalSources:0"] = "Public",
                    ["ContentStorage:Modes:museum:InheritGlobal"] = "false",
                    ["ContentStorage:Modes:museum:Add:0"] = "Draft",
                    ["ContentStorage:Modes:museum:Add:1"] = "Public",
                    ["ContentStorage:Modes:library:InheritGlobal"] = "false",
                    ["ContentStorage:Modes:library:Add:0"] = "Draft",
                    ["ContentStorage:Modes:library:Add:1"] = "Public"
                }).Build();
            Registry = new ConfiguredContentSourceRegistry(configuration, _directory);
        }

        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }
}
