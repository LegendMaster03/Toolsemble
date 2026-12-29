# Framework extraction

Source: LegendMaster03/dorks-and-dice-site, revision e98449b87e0dbb7ffb56c4c73a3a63069fb6e165. The implementation is extracted rather than reimplemented where practical.

## Stage 1: independent libraries

The initial extraction moves site-neutral mode metadata, registration and plugin infrastructure; content rendering and input validation; and tool registration and transport policies. Site-specific normal-mode enum mappings remain in the deployment. The generic registry permits a consumer to extend the mode definition with local-only metadata. Hosting routes, integration versions, security checks, and timing metric names are retained.

The existing deployment will consume these libraries from a pinned source revision or a versioned package. The original source stays deployed until the integration branch passes its existing build and regression suite. No package is published in this stage.

## Stage 2: reusable request runtime

The host mapping, external resource registry, route ownership, trusted preview access,
cookie-driven mode resolution and Razor view search now live in Core. The consumer
supplies host defaults, stylesheet assembly name, preview ingress/capability and
account authorization. No preview cookie grants trust or privilege. Existing route
and asset boundaries and synthetic/fallback semantics are preserved by the deployment
adapter.

## Stage 3: content persistence and authoring

Content models, authoring validation and component composition are portable. The
Content.Storage library owns named sources, SQLite/PostgreSQL schema, revision
authoring, source-local reads, media replacement/dependency usage and copying.
The Site supplies the legacy mode aliases, historical registration migrations,
registered normal modes, and its public redirect namespace policy. No domain
catalog or connection settings are included in the framework.

The EF entities and DbSets form the low-level storage extension surface;
they do not authorize HTTP callers. The Site supplies the authorized request scope for content composition, media visibility
and redirects. HTTP endpoints, authentication and editor authorization remain installation
boundaries.

## Stage 4: request-scoped content access

The content read scope carries the resolved normal mode and synthetic developer authority,
not a user-selectable flag. Shared source policy, composition, catalog visibility, media upload
and public visibility, redirects, homepage selection, and editor source access are reusable.
The Site adapts its existing mode context and redirect namespaces. Source selection runs before
publication checks; a preview can not override sources without developer inspection authority.

## Stage 5: identity authorization and account infrastructure

Toolsemble.Identity owns global role inheritance, standard scoped Editor/Tester roles,
explicit installation role contributions, claims and interactive sign-in factories,
scoped role persistence through ASP.NET Identity, trusted privilege projection,
mode-scoped authorization, SMTP and connection string resolution. The Site supplies
its existing Rules Lawyer contribution, role scope compatibility, trusted ingress,
database defaults and concrete EF account model. The portable role hierarchy rejects
unknown mode scopes by default; the Site legacy adapter preserves dynamic mode
capability checks at its existing registered-mode request and storage boundaries.

## Stage 6: identity persistence and external account linking

The shared identity library supplies account and activation model configuration.
The existing installation retains its concrete entities, migration history and
Data Protection application identity. Discord-specific tables are configured
by the installed integration instead of the generic account mappings.
The optional Identity.AccountLinks library owns provider registration, catalog
validation, and protocol adapters. Existing protected state and authentication
token names are supplied by the installation. The authenticated callback,
one-time nonce consumption, mode activation and account UI remain in the Site
until the generic host/controller extraction.

## Stage 7: Tool hosting transport and capability stores

Tools.Hosting owns the raw HTTP proxy and health check, JSON registration store,
browser and server context contracts, mode/release access and authentication context construction, private tunnel allowlist, one-time ticket
store and bounded delegation capability store. The deployment supplies its
existing wire prefix, former token format, and campaign/character context
subtype. The generic framework does not issue product-specific credentials.
Ticket stores remain separate and process-local, with atomic redemption; any
future distributed implementation must preserve these semantics.

## Stage 8: independent Tool registration persistence

Tools.Storage owns the JSON and relational registries and their schema migrations.
The storage contract lives in Tools and does not require the hosting runtime or
content/identity databases. Installations may select an independent database or
share their configured content database; content initialization also works when
the Tool tables already exist. Initial delegation grants are explicitly supplied
by the installation, and the existing content compatibility callback still
handles historical first-party registration migrations.

## Stage 9: reusable Tool host MVC endpoints

Tools.Hosting now provides standard application discovery/dispatch, browser
bootstrap and module forwarding, session, authenticated proxy, ticket introspection,
delegation, private tunnel and lifecycle routes. The request-mode resolver,
identity/role and access policies, capability stores and wire names are supplied
through explicit host registration. Campaign endpoints and the reviewed browser
route to a headless service remain installation-owned. The abstract service
gateway registers no wildcard service route. Views remain in the current host
until the Razor presentation extraction.

## Stage 10: blank host and repository structure

The generated project starts empty and runs independently from the originating
application. Template generation and loopback HTTP smoke checks are included
in validation. Account-link provider and Tool hosting endpoint files are grouped
by ownership, and public contracts document security and persistence invariants.
Architecture, getting started, and Tool authoring guides describe the actual
available extension points and explicitly identify incomplete UI features.

## Stage 11: shared public content publication

The shared content publication service resolves visible details and verifies
historical redirect targets against the effective source catalog. A reusable
controller base and media endpoint own the common HTTP presentation behavior;
the installation retains mode-specific navigation, routes and edit authorization.
The blank application uses the shared content registration with an empty local
SQLite database and neutral article views, without provisioning any editors.

## Stage 12: protected editor and media authoring

Content.Storage owns the shared revision editor, media dependency and library
controller bases. Concrete routes and authenticated authority remain
installation-owned. Mode-scoped editors preserve the stored mode assignments;
central source selection is possible only through a separately authorized
concrete route. Stable page identity and expected revision are checked during
edits. The starter supplies neutral forms and a fail-closed ModeEditor policy,
with no default account, central editor or privileged preview entry point.

## Stage 13: shared human-account lifecycle and starter Identity

Identity owns the generic human login, registration, email confirmation,
password-change and logout controller base and form contracts. The installation
retains concrete entities, email addressing, domain account projections, external
link activation and deletion policy. The blank host has its own empty SQLite
Identity store and protected normal-mode editor, with optional verified-email
registration. The initial owner is created only by an explicit local command;
no default credential is committed or seeded. A generated-app smoke test
provisions a disposable account, signs in, authors a page, and reads its published
detail through the normal public content route.

## Stage 14: package-only installation and optional account-link workflow

The versioned `Toolsemble.Templates` package generates a host whose default
dependencies are exact-version NuGet packages. The source-root option remains
available for framework development. CI now installs the template from a copied
local feed and restores in a new package cache with first-party source mapping.
It verifies the dependency graph contains no project references, then publishes
and runs the app from its Release output, exercising the same blank-site, owner,
login, editor and publication HTTP checks as the source-based acceptance.
No package publication is required.

Identity.AccountLinks now owns the optional authenticated workflow, including
one-time nonce creation/consumption, protected provider/account/mode verification,
global provider uniqueness, per-mode activation, disconnect/unlink and visibility
projection. Register `AddAccountLinkWorkflow<TUser,TActivation,TContext>` with the
same scoped relational EF context as Identity. The host controls request mode
resolution, authorized routes, view presentation, registered providers and legacy
protected-state names. Existing migration entities and schema remain unchanged.
The default blank host installs no external provider or account-link routes;
installations opt into the workflow. The framework verifies the complete link
lifecycle using disposable SQLite Identity and a test provider, without calling
an external authentication service.

## Stage 15: shared account deletion and administrator availability

Identity supplies optional self-service deletion routes and a transactional
tombstone service. Password confirmation is mandatory for self-service; the
administrative entry point requires an active persisted administrator and an
explicit trusted host policy. Both reject Owner deletion and losing the final
usable administrator. The service retains a stable historical account ID,
clears login credentials and all Identity tokens (even those of retired
providers), anonymizes account fields, and invalidates security stamps. The
optional account-link package contributes per-mode activation cleanup in the
same transaction. Host-specific historical relationships remain installation
owned; the same context and transaction are required for cleanup hooks.

The blank template now exposes password-confirmed account deletion and blocks
deletion of its provisioned Owner. Existing Site self-service and administrative
routes use the same framework service. The shared administrator-availability
guard also replaces duplicate checks for locking and role removal; those other
administrative operations and UI remain host-owned.

## Stage 16: reusable privileged account operations

Identity now provides an opt-in administration service for global and scoped
role assignments, account lock/unlock and session invalidation. It requires a
host-enforced trusted administration policy and independently checks the
persisted acting account, role hierarchy, registered mode scope and scoped role
policy. Owner remains nonassignable, and Owner-managed roles and targets are
protected. Global role changes and session invalidation are transactional;
role removal, locking and deletion share serializable final-administrator
protection. The service reports an explicit navigation/session action so the
host can refresh the current account's cookie or redirect appropriately.

The existing Site retains its authorized routes, account list/detail view models,
mode presentation, and legacy role policy contributions. No public administrative
route or implicit trusted preview is enabled in the blank template. Applications
opt in by registering the administration service, scoped role store and normal
mode registry, and by explicitly configuring their trusted authorization.

## Stage 17: independent Tool authoring scaffold

Toolsemble.Templates now includes `toolsemble-tool`, a separate minimal
ASP.NET Core project without a host dependency. It has a health endpoint and
a module entry point that uses either relative standalone routes or the
embedded host context and same-origin gateway. The host starts without
registrations; developers configure one explicitly. Acceptance generates
and publishes both apps, first verifies the blank host, then exercises a
disposable Tool via standalone, proxied and embedded HTTP paths. Optional
headless-browser acceptance verifies actual module execution. No domain
application code or private authentication endpoints are supplied by default.

## Stage 18: portable account administration presentation contract

The Identity library now supplies the abstract MVC administration controller,
account list/detail models, and registry-driven role scope presentation.
The concrete Site controller supplies its route and registered modes only;
its views use the configured shared role hierarchy instead of a Site-specific
role wrapper. All existing mutation routes and policy checks are retained.
Missing or invalid role-toggle form values are rejected rather than treated as
a request to remove roles. Private administration pages are not cacheable.
The blank template still exposes no administration routes, including after
Owner provisioning. Each host explicitly composes trusted access and its own
Razor presentation; the library imposes no CSS framework.

## Stage 19: shared editor browser assets

The Content package now publishes the metadata/source and visual Markdown
editor scripts as static web assets. Both the independent application scaffold
and the Site reference the same package assets rather than copying them.
Each host supplies its own markup, style, and authorized visual-render route;
central authoring no longer accidentally uses the normal-mode render route.
An unchanged visual preview preserves the source verbatim; the server normalizes browser CRLF line endings before protecting directives. The editor
rejects unsafe inserted URL schemes. The server remains authoritative for
sanitization, mode authorization, and revision validation.

## Stage 20: shared Tool hosting views and module bootstrap

The Tools.Hosting library now contains neutral discovery and embedded Tool
views, an overridable shared embedded shell, and its static module loader.
The blank application uses the library defaults; the Site supplies its layout
and CSS classes without duplicating shell markup or import lifecycle. The
loader imports only through the current Tool's same-origin module route,
removes a successful loading placeholder, and replaces a failed module with
an accessible recovery message. Unconfigured registrations render a status
without attempting an import. The host explicitly allows the hosting package's
static assets in its normal-mode ownership policy.

## Stage 21: opt-in Tool registration management

The Tools.Hosting library supplies an abstract Development registration
controller, edit and list models, neutral fallback views, and the shared
registration form script. Installation-owned mode definitions, trusted
DevAccess policy, registry, upstream policy and health checks remain the
authority. Hosts opt in by creating a concrete route; the blank application
does not expose privileged management even when an Owner is provisioned.
Stable keys, mode validation, release audience restrictions, explicit
anti-forgery validation and upstream restrictions are retained. Invalid enum
values are rejected and private management responses are not cacheable.
The existing Site keeps its visual styles and routes while using the shared
controller, models and browser field behavior.

## Stage 22: reusable Tool-side ticket client

Protocol DTOs, registration identity and wire names now belong to the Tools
contract package, independently of host-controller registration. The opt-in
scoped authentication client redeems the established one-use ticket only
against a configured host origin and exact stable registration/application
introspection route. It forwards only the bearer ticket, denies redirects,
does not store cookies, validates contract version and registration scope,
bounds response size and duration, and shares the redemption result only within the same
HTTP request. Domain authorization remains Tool-owned. The ordinary
independent Tool starter still needs no host; package acceptance separately
opts in and verifies actual host-to-Tool authenticated gateway execution.

## Remaining extraction boundaries

1. Complete mode presentation and synthetic Development/fallback UI: migrate portable views and static assets into a Razor class library and remove remaining legacy enum projections.
2. Shared public and editor content controllers are extracted; finish advanced reusable editor presentation and account UI without coupling them to an installation.
3. Finish portable administrative views and trusted host-policy composition, plus opt-in account-link presentation; keep migration histories, installation policy and Data Protection naming installation-owned.
4. Tool hosting: reusable endpoint and gateway extraction is complete; standard Tool views, module bootstrap, and optional Development registration management are shared.
5. Host composition and Tool authoring: extend the tested blank application template with remaining portable account/content presentation and the reusable developer-side authenticated ticket client where an existing Tool requires it. Existing applications must remain independently deployable.

Do not move deployment secrets, local content, portfolio assets, production domains, or current site business logic into the framework. Validate each extraction with independent library tests and the Site consumer regression suite before replacing the deployed behavior.

## Release and consumer cutover

A consuming host installs an exact-version package set, rather than a source
submodule. The manually invoked package-release workflow runs framework tests,
packs the release and validates the generated applications using only packages
before publishing to GitHub Packages. It is restricted to the reviewed main
branch and never runs on a push.

Package access is independent of host or source repository visibility. Before
cutting over a consumer, grant its workflow repository read access to the
required packages. Keep existing package versions immutable; if a published
release needs a correction, increment the shared package version and validate
the new release before updating a consumer. Do not merge a package-only
consumer until its selected release can be restored by its own CI and its
existing regression and deployment-image checks have passed.

The current Site migration retains the installation's concrete mode modules,
migration histories, configuration, domain services and compatibility
adapters. Remaining presentation extraction can proceed through subsequent
framework releases; no site-specific code needs to be published as part of
those releases.
