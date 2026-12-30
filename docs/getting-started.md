# Start a new Toolsemble project

The blank template contains no installed Tools, populated data, external account providers, or registered sites. It runs as an ordinary ASP.NET Core MVC application. Toolsemble is in alpha development. The first package release, `0.1.0-alpha.1`, has been published to GitHub Packages. The source checkout may contain a newer version than the published release.

## Run from source

With the .NET 10 SDK and a source checkout:

```sh
dotnet run --project templates/Toolsemble.Web/Toolsemble.Web.csproj
```

Open `http://localhost:5080/`. The home is an unassigned fallback; `/health` responds, `/tools` lists no Tools, and `/articles` lists no articles. The local SQLite content schema is created empty under `Data/`.

## Generate an independent host from packages

Build a local release set without publishing anything externally:

```sh
dotnet pack Toolsemble.slnx --configuration Release --output artifacts
version=0.1.0-alpha.2 # Set to the version in Directory.Build.props
dotnet new install "./artifacts/Toolsemble.Templates.${version}.nupkg"
dotnet new toolsemble-web -n MyApplication -o ../MyApplication
dotnet restore ../MyApplication/MyApplication.csproj --source "$(pwd)/artifacts" --source https://api.nuget.org/v3/index.json
dotnet run --project ../MyApplication/MyApplication.csproj --no-restore
```

Set `version` to the version in `Directory.Build.props`. The generated host pins its framework package dependencies to the template release and does not need a Toolsemble source checkout. Keep the template version in its project file aligned with the library release in `Directory.Build.props`; package acceptance verifies the dependency graph.

## Use published packages

Published releases are hosted on [GitHub Packages](https://github.com/LegendMaster03/Toolsemble/packages). The NuGet feed is `https://nuget.pkg.github.com/LegendMaster03/index.json` (not nuget.org). GitHub's NuGet registry requires authentication, including for public packages. Configure package access according to the [GitHub NuGet registry guide](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry), using a token with read-only package access. Do not commit credentials. Retain nuget.org as a source for third-party dependencies.

Use an available published template version and the matching framework library versions. A source version does not become a published version until its package release workflow succeeds.

## Generate a host for framework development

From the Toolsemble repository root:

```sh
dotnet new install ./templates/Toolsemble.Web
dotnet new toolsemble-web -n MyApplication -o ../MyApplication --frameworkSourceRoot "$(pwd)/src"
dotnet run --project ../MyApplication/MyApplication.csproj
```

The generated application owns its files. An explicit source-path parameter selects project references for development; omit it for normal package consumption. Do not copy a consumer's production configuration or migrations into a new project.

## Create an independent Tool

The same template package also provides `toolsemble-tool`:

```sh
dotnet new toolsemble-tool -n MyTool -o ../MyTool
dotnet run --project ../MyTool/MyTool.csproj
```

The Tool runs independently on its configured URL (default localhost:5081).
Register it in your host only when ready. See [Tool authoring](tool-authoring.md)
for proxy and embedded module registration.

## Register a mode

Edit the installation's `appsettings.json`. Add a normal mode and its host binding explicitly, for example:

```json
{
  "SiteModes": {
    "example": { "DisplayName": "Example" }
  },
  "SiteHosting": {
    "Modes": {
      "example": { "CanonicalHost": "localhost", "Domains": ["localhost"] }
    }
  }
}
```

No mode is automatically selected through cookies or user parameters. Configure `AllowedHosts` for the deployment's actual hostnames. Add tools individually to `Data/tool-registry.json` or choose the relational registry. See [Tool authoring](tool-authoring.md).

## Change application behavior

- `Program.cs` defines middleware order and endpoint mapping.
- `Hosting/` composes framework services; replace adapters here, not inside libraries.
- `Configuration/` defines how installation-owned configuration is loaded.
- `Controllers/`, `Views/` and `wwwroot/` contain the application's own presentation.
- `Data/` contains only installation-owned local data. Use a separate database, secret store, and backups for deployment.

The blank host uses its own empty SQLite Identity database. No user or privileged role assignment is seeded. Public self-registration is disabled until `Accounts:AllowRegistration`, a canonical HTTPS `Accounts:PublicBaseUrl`, `Accounts:SenderDomain` and SMTP host configuration are supplied. Email confirmation is required. The starter has login, account profile, password change, password-confirmed deletion and protected editor routes.

For the first installation owner, explicitly provision from a trusted shell after setting `TOOLSEMBLE_OWNER_EMAIL`, `TOOLSEMBLE_OWNER_DISPLAY_NAME` and `TOOLSEMBLE_OWNER_PASSWORD` in your environment:

```sh
dotnet run --project MyApplication/MyApplication.csproj -- --initialize-owner
```

The command creates a new confirmed owner only if no owner exists, and does not promote an existing account. Clear the environment variables afterward. It is not exposed as an HTTP endpoint. The starter does not expose trusted administrative or preview authority on public requests. Normal-mode Editor authority inherited from the owner role remains available. In production, sign-in cookies require HTTPS; localhost development can use HTTP. Persist and protect `Data/keys` and the identity database separately, and adopt database migrations when extending the schema. Owners and the final usable administrator can not delete their account. Account deletion revokes credentials and retains the stable ID for historical relationships. External account links and the complete admin UI are not yet included in the starter. See [extraction status](extraction.md).


## Opt into trusted account administration

The development host does not automatically expose an administration area.
To add one to an installation, register
`AddFrameworkAccountAdministration<TUser, TContext>()` together with the
same account role hierarchy, scoped role policy, mode lookup and scoped role
store used by the installation's Identity services. Implement the
`FrameworkAdminAccountsControllerBase<TUser, TContext>` abstract controller
in the application with an explicit route prefix (for example,
`[Route("admin/accounts")]`). Supply the registered normal modes through its
`NormalModes` property; there is no local enum or fixed list of installation
names in the framework.

Configure the inherited `AuthorizationPolicies.AdminAccess` authorization
policy to require authenticated administrative authority **and** trusted
ingress. Do not replace that policy with an unconditional or public role-only
grant. The service independently checks persisted acting-account roles and
protects the Owner and final usable administrator. All mutations are POST with
antiforgery validation, and role changes require an explicit `enabled` value.

Provide `Index` and `Details` views using the framework's
`AdminAccountListViewModel` and `AdminAccountDetailViewModel`. The detail model
includes actual assigned roles and available normal-mode scopes with their
allowed roles. For inheritance displays, use the registered
`FrameworkRoleHierarchy`. The host owns styling and navigation;
`ReturnToAccountLogin` and `ReturnToAccountProfile` can be overridden when it
uses different account controller routes. No administration route or trusted
authorization is installed in a generated blank application.


## Reusable editor assets

The Content library exports
`/_content/Toolsemble.Content/js/content-metadata-editor.js` and
`/_content/Toolsemble.Content/js/content-visual-editor.js` as static web assets.
The blank application includes a minimal Standard/Source metadata form and
Source/Visual Markdown editor. Hosts can restyle and extend the form without
forking the scripts. Metadata fields declare their JSON paths using
`data-meta-path`; additional schema keys remain in the source document.
The visual editor uses `data-visual-render-url` on its editor container to call
the host's actual authorized render action with the form's antiforgery token.

If a host applies `ModeRouteOwnership` before static asset routing, explicitly
register shared Razor package names (for example,
`new ModeRouteOwnership(sharedAssetPackages: ["Toolsemble.Content"])`).
Other package static assets are not automatically considered mode-agnostic.
Serve the assets through the application's static web asset middleware or
endpoints. Framework package acceptance exercises their published HTTP paths;
optional real-browser acceptance requires a local Chromium/Chrome executable
and Node.js with native Fetch and WebSocket support.
