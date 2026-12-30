# Toolsemble

Create, integrate, and orchestrate independent web applications within a unified platform.

## Library architecture

Toolsemble is an ASP.NET Core application federation framework. The initial extraction separates reusable primitives from the existing application deployment.

| Library | Responsibility |
| --- | --- |
| Toolsemble.Core | Stable mode definitions and registry, plugin registration, host bindings, request/preview resolution, route and asset ownership, external resource bindings, Razor view selection, request timing. |
| Toolsemble.Content | Authored metadata, Markdown rendering and component composition, request visibility, revision/asset contracts and input validation. |
| Toolsemble.Content.Storage | Configured relational sources, EF schema, source composition, scoped catalog/media and redirects, homepage composition, revision authoring, media replacement/usage and source transfers. |
| Toolsemble.Identity | Generic account claims and interactive sign-in, role inheritance, scoped role storage, privilege projection, credential-revoking deletion, optional privileged account administration, relational mappings and SMTP. |
| Toolsemble.Identity.AccountLinks | Optional OAuth/OpenIddict adapters, provider registry, protected callback validation, global linking and per-mode activation. |
| Toolsemble.Tools.Hosting | Optional HTTP proxy, health checks, capability stores, authentication context contracts, MVC endpoints and browser gateway. |
| Toolsemble.Tools.Storage | Independent JSON and SQLite/PostgreSQL Tool registries, stable identifiers, explicit initial delegation policy and schema migrations. |
| Toolsemble.OperatorRuntime | Optional, independently deployed authenticated browser service with semantic JSON and MCP interfaces; no browser dependency in the normal host. |
| Toolsemble.Tools | Independent Tool registration, public routing contract, integration version policy and upstream URL/request bounds. |

Each library can be built and packed separately. The versioned Toolsemble.Templates package generates a standalone host with pinned NuGet dependencies by default. No library depends on the existing Site, its domains, live databases, or its product-specific business logic. The framework's first package release (`0.1.0-alpha.1`) is available through GitHub Packages. The source version may be newer; see the [installation guide](docs/getting-started.md) for source and package workflows.

## Create a new application

The [Toolsemble website](https://toolsemble.com/) introduces the framework and its architecture.

The runnable blank template lives in `templates/Toolsemble.Web`. It contains no site modes, registered Tools, account providers or application content. Start it with:

```sh
dotnet run --project templates/Toolsemble.Web/Toolsemble.Web.csproj
```

The independent Tool starter is also available as `dotnet new toolsemble-tool` after installing the template package. See [getting started](docs/getting-started.md) to create an independent project, [architecture](docs/architecture.md) for package and directory ownership, and [Tool authoring](docs/tool-authoring.md) for integration contracts.

## Build and test

Requires the .NET 10 SDK. The optional Operator Runtime integration tests also require the matching Playwright Chromium installation, as described in [Operator Runtime](docs/operator-runtime.md).

```sh
dotnet test Toolsemble.slnx
dotnet pack Toolsemble.slnx --configuration Release --output artifacts
bash scripts/verify-template.sh packages artifacts
```

See [extraction plan](docs/extraction.md) for provenance, integration and remaining boundaries.
