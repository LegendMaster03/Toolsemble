# Tool authoring and integration

Tools are independent executable web applications. The host registers their stable key, public route (if any), enabled modes, upstream, release audience and contract version. A Tool can also remain a service with no public route.

## Create a Tool project

The versioned Toolsemble template package includes an independent Tool starter
as well as the blank host. After building the local package set and installing
`Toolsemble.Templates` (see [Getting started](getting-started.md)):

```sh
dotnet new toolsemble-tool -n MyTool -o ./MyTool
dotnet run --project ./MyTool/MyTool.csproj
```

Or, when developing the framework, install directly from the source directory
with `dotnet new install ./templates/Toolsemble.Tool`. The Tool is an ordinary
ASP.NET Core MVC application with its own controllers, views, static files,
configuration, and lifetime. It has no project reference to a host and can run
independently. Put application-specific services and persistence in the Tool
project. The blank host remains empty until you explicitly register a Tool.

The starter exposes a public `/health` endpoint and a small readiness view.
Its frontend module works both standalone and embedded. No authenticated
business endpoint, data store, credentials or domain-specific authorization
is included. Restrict private upstreams to the intended service network;
configure deployment hostnames and authentication before hosting private data.

## Registration

The blank host uses a local JSON registry. A minimal proxied application entry for a deliberately configured local upstream is:

```json
[
  {
    "id": "6c5183df-f062-456e-8d05-f8862e6ebd3d",
    "key": "example-tool",
    "kind": 0,
    "slug": "example-tool",
    "displayName": "Example Tool",
    "integrationType": 1,
    "upstreamBaseUrl": "http://localhost:8081",
    "healthPath": "/health",
    "modes": ["example"],
    "delegationTargets": [],
    "releaseAudience": 2,
    "allowAnonymous": true,
    "enabled": true,
    "createdAt": "2026-01-01T00:00:00Z",
    "updatedAt": "2026-01-01T00:00:00Z"
  }
]
```

Generate a new ID for each Tool. The stable key must not change after creation, even if the public slug changes. In the serialized contract, kind 0 is Application, 1 is Service; integration type 0 is Embedded Module and 1 is Proxied Application; audience 0 is Development, 1 is Testing, and 2 is Public.

To register the same scaffold as an Embedded Module, use integration type 0
instead of 1, and set:

```json
{
  "integrationType": 0,
  "integrationContractVersion": 2,
  "frontendEntryPoint": "/module/entry.js"
}
```

Use one registration per Tool in normal operation. Replace the sample ID,
key, slug, upstream and mode with your installation's values. The Embedded
Module integration additionally declares `integrationContractVersion`
(currently 2) and a root-relative `frontendEntryPoint`. Its frontend runs in the host's browser, obtains presentation context at `/tool-host/{slug}/context`, and calls its backend through the same-origin gateway. The module root carries the context URL and tool route as data attributes. The Tool remains responsible for its rendering and domain authorization.

## Security and interoperability

Never send browser session cookies or provider tokens to a Tool. Authenticated backend calls receive a short-lived, one-use ticket and an introspection path through the configured wire namespace. Redeem the ticket server-side using its bearer token at that path; do not expose it to browser JavaScript or logs. The default wire names use `X-Toolsemble-Tool-`. Existing installations may preserve a different wire namespace through `ToolWireHeaders`.

Ordinary delegation is constrained by the source registration's explicitly configured targets. Private tunnel authorization has a separate allowlist. An approved target still needs to satisfy its release audience and mode. Tools own the protection of their application data; possession of a valid host context is not a blanket grant to every resource.

Use `IToolRegistry` for stable registration persistence, `IToolUpstreamPolicy` for transport destination checks, the configured hosting endpoints for HTTP execution, and `IFrameworkToolAuthenticationContextProvider` for an installation's legitimate domain-specific projections. A headless service has no public browser endpoint unless the host explicitly supplies a reviewed route.


## Verify integration

`scripts/verify-template.sh` generates and Release-publishes both applications,
runs the Tool directly, and creates disposable registration entries for proxied
and embedded modes only after confirming the host initially has no Tools.
It checks discovery, canonical routing, relative assets, module forwarding,
mode context and the anonymous/authenticated gateway. Run
`TOOLSEMBLE_VERIFY_BROWSER=1 bash scripts/verify-template.sh packages artifacts`
with local Chromium or Chrome available to verify the frontend actually executes.
The script uses temporary directories and local HTTP endpoints and never
registers a Tool in an existing deployment.

### Hosting presentation

The Tools.Hosting package provides default discovery and embedded Tool views.
A normal MVC host can override `Views/Tools/Index.cshtml` and
`Views/Tools/Details.cshtml`. For a customized embedded layout, render the
library partial `~/Views/Shared/_ToolsembleEmbeddedTool.cshtml` using the
`ToolRegistration` model and existing controller view data. An optional
`EmbeddedToolShellStyle` in `ViewData["EmbeddedToolShellStyle"]` controls CSS
classes. The shell owns setup status and module loading; the Tool owns its DOM
after importing. The host's static asset middleware must serve
`/_content/Toolsemble.Tools.Hosting/js/embedded-tool-loader.js`. If the host
uses `ModeRouteOwnership`, explicitly designate `Toolsemble.Tools.Hosting`
as a shared asset package. This does not grant access to any Tool routes.


### Opt-in development registration management

A host can register a concrete controller deriving from
`FrameworkDevelopmentToolsControllerBase`, normally named
`DevelopmentToolsController`, and give it an explicit route prefix. Supply
the installation's registered normal modes from the `NormalModes` property.
The shared controller consumes the existing `IToolRegistry`,
`IToolHealthService`, `IToolUpstreamPolicy` and `FrameworkToolAccessPolicy`.
It inherits the `DevAccess` authorization policy and does not register or
relax that policy. The host must require authenticated Dev authority **and**
trusted ingress, just as for all other Development controls. The blank
template deliberately registers no such route or trusted policy.

The neutral library views are under `Views/DevelopmentTools`. Hosts can
override them with their own presentation while retaining the shared view
models and endpoint contracts. The browser asset
`/_content/Toolsemble.Tools.Hosting/js/tool-registration-editor.js` only
controls form visibility; the server normalizes and validates all changes.
Package acceptance first checks that the generated blank host has no
management routes, then compiles a disposable, loopback-only opt-in fixture
and verifies authorized registration creation and removal.


### Opt-in server-side authentication client

Independent Tools that handle account-specific data can reference the
`Toolsemble.Tools` package without referencing the host's HTTP controllers.
The protocol DTOs and configurable `ToolWireHeaders` live in this package.
A Tool registers its client with an explicitly configured trusted host origin
and stable registration key; supply the public slug for application tickets
that use the existing slug-based introspection route.

```csharp
builder.Services.AddToolsembleAuthenticationClient<FrameworkToolAuthenticationContext>(
    new ToolAuthenticationClientOptions(
        new Uri("http://tool-host:8080/"),
        RegistrationKey: "example-tool",
        PublicSlug: "example-tool"));
```

Inject `IToolAuthenticationClient<FrameworkToolAuthenticationContext>` into
a protected Tool endpoint and call `AuthenticateAsync(Request, cancellationToken)`.
Check the result status explicitly: `NoTicket` is an anonymous request,
`Rejected` is an invalid capability, `HostUnavailable` is a service failure,
and only `Authenticated` contains a verified host identity. Treat a failed
authentication attempt as a denial rather than an anonymous fallback.
Tool-specific authorization (such as ownership of content or a game record)
remains the Tool's responsibility. Derived DTOs may carry a host's legitimate
domain-specific projections.

The client uses a fixed server-configured authority, accepts only the exact
registration introspection routes, redeems via a restricted cookie-free,
redirect-free HTTP transport, bounds the context payload and its full redemption duration, validates the
contract version and stable registration key, and shares a single redemption
task within the incoming HTTP request. It does not trust browser identity
fields or create a default login, authentication principal, or private route.
The standalone Tool template remains independent by default; configure the
client only for the server routes that genuinely require host identity.
Package acceptance opts in to a disposable Tool endpoint and verifies the
actual host gateway issues and redeems one ticket for two authorization checks
in the same request. Direct anonymous and forged-token requests are rejected.
