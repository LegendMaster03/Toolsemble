# Framework architecture

Toolsemble is a reusable ASP.NET Core application framework for independently hosted tools. A framework checkout is not a deployed website and does not contain any customer content. A project created from the blank template is an executable host whose configuration, business logic, data, presentation and deployment belong to that project.

## Repository layout

| Directory | Purpose |
| --- | --- |
| `src/` | Individually buildable, portable libraries. No application-specific data, secret, hostname or domain policy belongs here. |
| `templates/Toolsemble.Web/` | Blank MVC application scaffold and .NET template metadata. It is runnable from source, not a package library. |
| `templates/Toolsemble.Tool/` | Independent blank Tool executable, with standalone and embedded integration scaffold. |
| `templates/Toolsemble.Templates.csproj` | Packs both authored scaffolds as versioned installable .NET templates, excluding local runtime data. |
| `scripts/` | Repeatable source and package-only generated-application verification. |
| `tests/` | Framework unit and independent integration tests. Consumers additionally run their own regressions. |
| `docs/` | Architecture, installation, authoring and compatibility documentation. |
| `.github/workflows/` | Framework validation and package builds. |

Dependency direction is from host/application to libraries, never from a library to a consumer. Keep the distinction between stable transport contracts and implementations.

- **Core:** normal mode registration, hostname resolution, route ownership, preview authority, plugin manifests and timing.
- **Identity:** account, authorization, deletion, optional privileged account operations, opt-in MVC administration endpoints and presentation models, and persistence primitives. Optional **Identity.AccountLinks** owns provider adapters, protected wire names and the optional link activation workflow; it does not decide which providers an installation enables.
- **Content:** metadata, rendering, visibility contracts, validation and reusable browser editor assets. **Content.Storage** implements relational content sources and revision authoring.
- **Tools:** stable registration, contract version and upstream routing interfaces. **Tools.Storage** implements JSON and relational registries; it can be used without hosting. **Tools.Hosting** implements server transport, ticket stores, access policy and MVC endpoints.
- **Application template:** composes a blank host with shell views, no mode or tool registration, no authored content, no default accounts, and no trusted preview. The starter uses an empty local content database and the shared public publication routes. It includes source-scoped content/media authoring, ASP.NET Identity login and opt-in verified-email registration, but no seeded account or public trusted administrative authority. Password-confirmed deletion is available, with Owner and final-administrator protections. Opt-in account-link presentation, host-specific administrative views and advanced editor presentation remain incomplete. Those remain future extraction boundaries.

The library names are not application modes. Do not create a separate library for every controller or feature. Separate a package when its dependencies, deployment use, or public contract justify independent adoption; use ordinary directories and namespaces within a package otherwise.

## Request boundaries

1. The host resolves the real HTTP hostname against configured, registered mode IDs.
2. The application access middleware evaluates mode visibility, release audience and authenticated account status.
3. The matching controller validates tool shape and integration contract. The upstream policy validates the target URI.
4. The proxy removes browser credentials and reserved capability headers. A server-side ticket can be added after authentication and is never returned to the browser.
5. The backend redeems the ticket once against the stable registration key. Delegation resolves a separate bounded capability and rechecks target access.

A service registration does not automatically get a browser route. The abstract `FrameworkAdminAccountsControllerBase<TUser, TContext>` supplies the account list, details, role/lock/session and deletion actions with an inherited `AdminAccess` policy. Concrete hosts opt in with a route and views, supply the same scoped role policy and mode registry as the mutation service, and configure the policy to require both authenticated administrative authority and trusted ingress. The blank application does not expose this administrative controller. Administrative operations require the host to authorize trusted access before invoking the shared service; raw role assignments alone are not trusted ingress. A host that exposes a specific headless service must explicitly register its reviewed route and use the protected gateway base. Similarly, a preview cookie, a tool slug, or a domain-specific role is not itself authorization.

## Source conventions

Group files by behavior: contracts, registration, persistence, transport, authorization, endpoints, and operations. Keep database schema migrations beside the storage implementation and preserve stable IDs. Controllers are thin HTTP boundaries; business logic belongs in the appropriate service or installed application. Public interfaces document their contract and trust assumptions. Comments should explain lifecycle, invariants, security boundaries, and non-obvious decisions instead of restating ordinary statements.

Use tests at each boundary. Changes to a public API require updating the consuming template, the corresponding library tests, and existing consumer integrations. See [Getting started](getting-started.md) and [Tool authoring](tool-authoring.md).


### Independent Tool authentication boundary

The portable Tools contract package contains registration identity, wire
names and protocol DTOs, and an opt-in server ticket client. It holds no
host MVC controllers, no ticket-issuing store and no installation-specific
projection. Tools.Hosting supplies the authoritative gateway, issuance,
redemption and browser shell. Independent Tool services can reference Tools
for protected endpoints without adding Hosting as an application part.

## Optional deployment tooling

The reusable `.github/actions/verify-dotnet` composite action checks a local
Docker image against Microsoft's current stable .NET 10 servicing metadata.
It is independent of application modes, packages, or deployment hosts. Consumers
can pin a reviewed Toolsemble commit instead of referencing another installed
application's repository. The action performs verification only and does not
build, publish, or deploy the caller's image.
