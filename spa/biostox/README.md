# Biostox web app

Angular 22 single-page app for Biostox. It has no build-time deployment
settings: at startup it loads `GET /api/config` from the backend (sign-in,
feature flags, links) and configures itself from that.

The [development setup](../../CONTRIBUTING.md#development-setup) runs it with the API, next to Accounts.
Run these commands from `spa/biostox` with Node.js 22.22.3+.

```bash
npm ci
npm start                      # http://localhost:4200, proxies /api to http://localhost:5080
npm run lint                   # ESLint (angular-eslint)
npm run typecheck
npm test -- --watch=false      # Vitest
npm run build                  # production build in dist/biostox/browser
```

For desktop and phone screenshots of every lens and page, run the visual suite
of the [end-to-end tests](../../test/e2e/README.md).

## Navigation and state

Bare workspace links open Explore unless the user has chosen Today for
that workspace and browser. Deep links keep their destination. Explore
stores the lens, record filters and open record in the URL. Layout, replay
position and the Markets list controls stay local. Follows and reviews
belong to one user in one workspace. Opening New leaves reviews unchanged.
Team saved views share their filters with workspace members.

## Code layout

```text
src/app/core/config/        runtime config (APP_CONFIG), links, startup error screen
src/app/core/auth/          AuthService facade, sign-in, route guards
src/app/core/intelligence/  Explore's query state and types
src/app/core/follows/       follows, alerts, review history and saved views
src/app/core/               interceptors (bearer token, 401 handling, errors) and API services
src/app/features/explore/   Explore (/w/:slug/explore): the lenses, the 3D scenes and the URL state
src/app/features/explore/markets/  Markets, company pages and Readouts
src/app/features/today/     personal briefing
src/app/features/programs/  evidence timelines
src/app/features/follows/   New, alerts and saved views
src/app/features/           Ask, Catalogs, workspace pages, profile, sign-in
src/app/shared/             shared components
```
