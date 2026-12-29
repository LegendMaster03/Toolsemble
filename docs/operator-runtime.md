# Optional Operator Runtime

`Toolsemble.OperatorRuntime` is a reusable library for an **independent** service. It is not a dependency of the normal web host or Tool starter. Install it only when an installation needs authenticated semantic browser control.

## Responsibilities

- The operator service owns one isolated Chromium session and exposes versioned JSON (`/api/v1/browser`) and stateless MCP (`/mcp`) interfaces.
- The target Site owns the service-principal identity, role and Tool authorization, one-use browser bootstrap endpoint and ordinary interactive cookie.
- The installation owns the separate service executable, deployment configuration and business-specific smoke destinations. No deployment credentials, modeled business operations, or live Site addresses belong in the library.

The runtime forwards its bootstrap credential only to the configured Site and never exposes it to the browser or agent. Runtime control has a separate bearer credential. Navigation remains restricted to the configured HTTPS origin (loopback HTTP is accepted for development); element references are ephemeral and failed mutations are never replayed.

## Consumer entry point

Create an ASP.NET Core empty web application that references the optional package, then use:

```csharp
using Toolsemble.OperatorRuntime;
using Toolsemble.OperatorRuntime.Configuration;

var builder = WebApplication.CreateBuilder(args);
var options = OperatorRuntimeOptions.FromConfiguration(
    builder.Configuration, args.Contains("--smoke"));
builder.Services.AddToolsembleOperatorRuntime(options);
await using var app = builder.Build();
await app.RunToolsembleOperatorRuntimeAsync();
```

Configuration keys default to `TOOLSEMBLE_SITE_URL`, `TOOLSEMBLE_OPERATOR_TOKEN`, `TOOLSEMBLE_RUNTIME_API_TOKEN`, `TOOLSEMBLE_BROWSER_HEADLESS` and `TOOLSEMBLE_BROWSER_TIMEOUT_SECONDS`. Existing installations may supply their own configuration prefix. The two tokens must be independently provisioned and managed by the deployment. Do not expose the runtime listener publicly.

Target Sites must provide the following contract; installing the client does not add operator endpoints or service principals to the normal web host:

- `GET /operator/v1/me`: bearer-authenticated identity (userId, displayName, accountKind, globalRoles).
- `POST /operator/v1/browser-bootstrap`: bearer-authenticated one-use bootstrap (bootstrapId, bootstrapUrl, expiresAt). Its browser URL must be on the configured origin.
- `GET /account`: authenticated normal account page, with unauthenticated entry redirected to `/account/login`.

The smoke mode starts the browser, verifies ordinary Site authentication, and navigates to the home page plus any explicitly supplied Site-relative smoke paths. It does not start the runtime-control HTTP endpoints.

## Development

After building the solution, install matching Chromium before running the optional browser tests:

```sh
dotnet build Toolsemble.slnx --configuration Release
pwsh tests/Toolsemble.OperatorRuntime.Tests/bin/Release/net10.0/playwright.ps1 install --with-deps chromium
dotnet test Toolsemble.slnx --configuration Release --no-build
```

A dedicated deployment should use a Playwright-matched Chromium environment and independently serviced .NET runtime. Integration tests use disposable loopback Sites and do not need live credentials.
