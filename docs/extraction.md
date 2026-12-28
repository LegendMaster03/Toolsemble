# Framework extraction

Source: LegendMaster03/dorks-and-dice-site, revision e98449b87e0dbb7ffb56c4c73a3a63069fb6e165. The implementation is extracted rather than reimplemented where practical.

## Stage 1: independent libraries

The initial extraction moves site-neutral mode metadata, registration and plugin infrastructure; content rendering and input validation; and tool registration and transport policies. Site-specific normal-mode enum mappings remain in the deployment. The generic registry permits a consumer to extend the mode definition with local-only metadata. Hosting routes, integration versions, security checks, and timing metric names are retained.

The existing deployment will consume these libraries from a pinned source revision or a versioned package. The original source stays deployed until the integration branch passes its existing build and regression suite. No package is published in this stage.

## Remaining extraction boundaries

1. Mode request resolution, route ownership, presentation and synthetic Development/fallback: remove named-mode assumptions, migrate portable views and static assets into a Razor class library, retain deployment bindings.
2. Content storage and authoring: isolate registration-specific migration data, preserve media policy, storage topology and schema compatibility.
3. Identity and authorization: separate plugin-owned Discord persistence and registration, keep data protection application identity installation-owned, retain scoped capability behavior.
4. Tool hosting: extract generic proxy, session, lifecycle and delegation implementations; move Dorks & Dice campaign and character authorization projections into a consumer extension. Preserve existing HTTP wire names until a versioned transition is available.
5. Host composition and tool authoring: expose registration extensions, package reusable UI and assets, provide a minimal example host and tool-development templates. Existing applications must remain independently deployable.

Do not move deployment secrets, local content, portfolio assets, production domains, or current site business logic into the framework. Validate each extraction with independent library tests and the Site consumer regression suite before replacing the deployed behavior.
