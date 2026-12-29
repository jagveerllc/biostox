# Biostox web app

Angular 22 single-page app for Biostox. It has no build-time deployment
settings: at startup it loads `GET /api/config` from the backend (sign-in,
feature flags, links) and configures itself from that.

The [development setup](../../CONTRIBUTING.md#development-setup) runs it with the API, next to Accounts.
Run these commands from `spa/biostox` with Node.js 22.x from 22.22.3 or 24.x from 24.15.0.

```bash
npm ci
npm start                      # http://localhost:4200, proxies the API and MCP to http://localhost:5080
npm run lint                   # ESLint (angular-eslint)
npm run format:check
npm run typecheck
npm test -- --watch=false      # Vitest
npm run build                  # production build in dist/biostox/browser
```

For desktop and phone screenshots of every lens and page, run the visual suite
of the [end-to-end tests](../../test/e2e/README.md).

## Navigation and state

Bare workspace links open Today unless the operator sets
[`Navigation:LandingPage`](../../docs/configuration.md). Deep links keep their destination.
`/explore?…` without a workspace opens Explore in the last workspace used. Explore
stores the lens, record filters and open record in the URL. Layout, replay
position and the Markets list controls stay local. Follows and reviews
belong to one user in one workspace. Opening New leaves reviews unchanged.
Team saved views share their filters with workspace members.

## Code layout

```text
src/main.ts                 starts the app with @jagveerllc/platform
src/app/app.routes.ts       routes, shared sign-in and settings pages, guards
src/app/core/config.ts      typed runtime config (APP_CONFIG)
src/app/core/workspaces/    workspace service
src/app/core/intelligence/  Explore's query state and types
src/app/core/follows/       follows, alerts, review history and saved views
src/app/core/               services for Ask, Catalogs and notes
src/app/features/explore/   Explore (/w/:slug/explore): the lenses, the 3D scenes and the URL state
src/app/features/explore/markets/  Markets, company pages and Readouts
src/app/features/today/     personal briefing
src/app/features/programs/  evidence timelines
src/app/features/follows/   New, alerts and saved views
src/app/features/           Ask, Catalogs, Connect, curation, notes and settings
src/app/shared/             shared components
```
