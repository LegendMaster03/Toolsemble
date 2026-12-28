# Start a new Toolsemble project

The blank template contains no installed Tools, populated data, external account providers, or registered sites. It runs as an ordinary ASP.NET Core MVC application. The framework is being extracted and packages are not yet published.

## Run from source

With the .NET 10 SDK and a source checkout:

```sh
dotnet run --project templates/Toolsemble.Web/Toolsemble.Web.csproj
```

Open `http://localhost:5080/`. The home is an unassigned fallback; `/health` responds, `/tools` lists no Tools, and `/articles` lists no articles. The local SQLite content schema is created empty under `Data/`.

## Generate an independent host

From the Toolsemble repository root:

```sh
dotnet new install ./templates/Toolsemble.Web
dotnet new toolsemble-web -n MyApplication -o ../MyApplication --frameworkSourceRoot "$(pwd)/src"
dotnet run --project ../MyApplication/MyApplication.csproj
```

The generated application owns its files. The source-path parameter supplies references to the framework checkout; those can later be replaced with published NuGet packages. Do not copy a consumer's production configuration or migrations into a new project.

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

The blank host enables no default login or privileged account. If a tool requires authentication, configure the host's account model and authentication scheme before making it available. The source-scoped content editor and media library are included, but return 401 until an installation configures authentication and grants the Editor role for a registered normal mode. The template uses neutral revision forms; the shared account UI and complete administration UI are not yet included. See [extraction status](extraction.md).
