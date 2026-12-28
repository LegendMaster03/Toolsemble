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
