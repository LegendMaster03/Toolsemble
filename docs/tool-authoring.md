# Tool authoring and integration

Tools are independent executable web applications. The host registers their stable key, public route (if any), enabled modes, upstream, release audience and contract version. A Tool can also remain a service with no public route.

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

The Embedded Module integration additionally declares `integrationContractVersion` (currently 2) and a root-relative `frontendEntryPoint`. Its frontend runs in the host's browser, obtains presentation context at `/tool-host/{slug}/context`, and calls its backend through the same-origin gateway. The module root carries the context URL and tool route as data attributes. The Tool remains responsible for its rendering and domain authorization.

## Security and interoperability

Never send browser session cookies or provider tokens to a Tool. Authenticated backend calls receive a short-lived, one-use ticket and an introspection path through the configured wire namespace. Redeem the ticket server-side using its bearer token at that path; do not expose it to browser JavaScript or logs. The default wire names use `X-Toolsemble-Tool-`. Existing installations may preserve a different wire namespace through `ToolWireHeaders`.

Ordinary delegation is constrained by the source registration's explicitly configured targets. Private tunnel authorization has a separate allowlist. An approved target still needs to satisfy its release audience and mode. Tools own the protection of their application data; possession of a valid host context is not a blanket grant to every resource.

Use `IToolRegistry` for stable registration persistence, `IToolUpstreamPolicy` for transport destination checks, the configured hosting endpoints for HTTP execution, and `IFrameworkToolAuthenticationContextProvider` for an installation's legitimate domain-specific projections. A headless service has no public browser endpoint unless the host explicitly supplies a reviewed route.
