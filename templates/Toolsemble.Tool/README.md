# Toolsemble Tool

This is a blank independent ASP.NET Core application. Run it directly with
`dotnet run` and use `/health` to check readiness. Add application-specific
controllers, views, services, data and frontend assets here. No shared host data
or credentials are seeded.

It can be registered on a Toolsemble host as either a proxied application or
an embedded module. For embedded mode use integration contract version 2 and
frontend entry point `/module/entry.js`. The module uses the host-provided
context URL and calls the backend through the same-origin gateway. Configure
registration explicitly in the host; the Tool never registers itself.

The default implementation exposes only a public readiness check. For private
data or mutations, enforce authorization on the backend. Never trust a browser
supplied identity, and never expose or persist server-side authentication
tickets in browser code or logs. For authenticated integrated operations,
redeem the host-issued one-time ticket via the configured trusted host before
authorizing any resource. Do not expose private upstream routes directly.


## Optional authenticated backend

For a Tool with genuinely account-specific endpoints, add a reference to the
`Toolsemble.Tools` package at the host's installed framework version. The
package provides the server-side ticket client and protocol DTOs without
bringing in the host's HTTP controllers. Configure the client with the
deployment-owned host origin, stable registration key and public slug (if
applicable), and use it only from protected server routes. A valid ticket
context identifies the user and Tool; your application still authorizes access
to its own data. Do not expose introspection tickets to browser JavaScript,
trust forwarded identity headers, or require Toolsemble for standalone public
features. See the framework's Tool authoring documentation for the opt-in
`AddToolsembleAuthenticationClient<TContext>` registration and result handling.
