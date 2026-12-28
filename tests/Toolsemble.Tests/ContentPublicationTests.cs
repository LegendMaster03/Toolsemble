using Toolsemble.Content;

namespace Toolsemble.Tests;

public sealed class ContentPublicationTests
{
    [Fact]
    public async Task RedirectAndDetailRequireVisibleContentInRequestedContext()
    {
        var article = new ContentItem
        {
            Id = "stable-article", Slug = "new-title", Title = "New title", Tags = ["article"],
            VisibleInModes = ["museum"], Body = "# Heading\n\n<script>alert('unsafe')</script>"
        };
        var publication = new ContentPublicationService(new ContentCatalogReader(new Repository(article)),
            new Redirects(article.Id), new ContentBodyRenderer([]));

        var visible = new ContentReadScope { ActiveModeId = "museum" };
        var hidden = new ContentReadScope { ActiveModeId = "library" };
        Assert.Equal("new-title", (await publication.ResolveAsync("old-title", "articles", "article", visible)).RedirectSlug);
        Assert.Null((await publication.ResolveAsync("old-title", "articles", "article", hidden)).RedirectSlug);
        Assert.Null((await publication.ResolveAsync("new-title", "articles", "article", hidden)).Item);
        Assert.Null((await publication.ResolveAsync("old-title", "articles", "project", visible)).RedirectSlug);

        var result = await publication.ResolveAsync("new-title", "articles", "article", visible);
        var detail = publication.Present(result, visible, []);
        Assert.Equal("article", detail.ContextTag);
        Assert.Contains("<h1", detail.RenderedBodyHtml);
        Assert.DoesNotContain("<script>", detail.RenderedBodyHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnassignedAndUnauthorizedSyntheticRequestsDoNotAcquireVisibility()
    {
        var article = new ContentItem { Id = "item", Slug = "item", Title = "Private mode", Tags = ["article"], VisibleInModes = ["museum"] };
        var service = new ContentPublicationService(new ContentCatalogReader(new Repository(article)),
            new Redirects(article.Id), new ContentBodyRenderer([]));
        Assert.Null((await service.ResolveAsync("item", "articles", "article", ContentReadScope.NoRequest)).Item);
        Assert.Null((await service.ResolveAsync("item", "articles", "article",
            new ContentReadScope { IsSyntheticPreview = true })).Item);
    }

    private sealed class Repository(params ContentItem[] items) : IContentRepository
    {
        public Task<IReadOnlyList<ContentItem>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ContentItem>>(items);
        public Task<ContentItem?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) =>
            Task.FromResult(items.FirstOrDefault(item => item.Slug == slug));
    }

    private sealed class Redirects(string id) : IContentRedirectService
    {
        public Task<ContentRedirectTarget?> ResolveAsync(string routeNamespace, string slug, CancellationToken cancellationToken = default) =>
            Task.FromResult<ContentRedirectTarget?>(new ContentRedirectTarget { ContentKey = id });
    }
}
