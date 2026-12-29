---
title: Self-hosting Biostox
description: "Run Biostox on Kubernetes next to Accounts: what it needs, secrets, routing, AI, market data, backups and upgrades."
---

Biostox runs next to **Accounts**, which signs people in, keeps their Teams and plans, and charges for AI use. This page
covers the Helm chart and what surrounds it. [Shared settings](shared-settings.md) and [Configuration](configuration.md)
list every setting.

- [What runs](#what-runs)
- [Prepare Accounts](#prepare-accounts)
- [Install with Helm](#install-with-helm)
- [Database](#database)
- [Secrets](#secrets)
- [Routing](#routing)
- [AI providers](#ai-providers)
- [Market data providers](#market-data-providers)
- [Google Analytics](#google-analytics)
- [Backups](#backups)
- [Upgrades and migrations](#upgrades-and-migrations)
- [Running with Docker Compose](#running-with-docker-compose)
- [External profile images](#external-profile-images)

## What runs

| Component | Image | Notes |
|---|---|---|
| API | `biostox-backend` | Port 8080, `/health/live` and `/health/ready`. Serves the app's API and `/mcp` |
| Worker | same image, `App__Role=worker` | Reads the [sources](sources.md) over HTTPS, bio.tools included, and does the background work, such as erasing deleted accounts. Keep one replica |
| Frontend | `biostox-frontend` | nginx with the web app, port 8080 |
| PostgreSQL | your own, or the chart's `postgres:17-alpine` | Holds everything |

Run all components at the same version. If you have access to the published images, you can use them directly.
To build your own, run the following from the repository root. The Dockerfiles install their dependencies.
Replace the example registry and `X.Y.Z` with a registry your cluster can read and the version you are building.

```bash
(
  set -e
  prefix=registry.example.com/team/images
  version=X.Y.Z
  for component in backend frontend
  do
    image="$prefix/biostox-$component:$version"
    docker build -f "docker/$component.Dockerfile" --build-arg VERSION="$version" -t "$image" .
    docker push "$image"
  done
)
```

## Prepare Accounts

Accounts can set this up from [one file](shared-settings.md#one-file-for-the-whole-installation) that describes the whole
installation. It also writes the Helm values below, or a Compose file for a single server. Without that file, add Biostox to its
catalog and create the clients `biostox` and `biostox-service`, [as for every app](shared-settings.md#prepare-accounts). Its plans
may have the features `ai` and `agents` ([plans](workspaces.md#plans)).

A second Biostox next to the same Accounts has a name of its own in `Instance:Id`, which takes the place of `biostox` in
both client names.

The web app stores its session in the browser's `localStorage`. The strict Content-Security-Policy (`script-src 'self'`)
protects it, so add origins to `frontend.csp.scriptSrc` sparingly. The chart allows the origin of the issuer in `connect-src`.
If the token endpoint is on another one, add that to `frontend.csp.connectSrc`.

## Install with Helm

Kubernetes 1.27 or later and Helm 3.8 or later. A values file for a real installation:

```yaml
global:
  imageRegistry: registry.example.com
image:
  repositoryPrefix: team/images
  tag: X.Y.Z

config:
  publicUrl: https://biostox.example.com        # the address people open
  accounts:
    url: https://account.example.com            # the account center
    apiUrl: http://accounts-api.accounts:8080   # its service API, not public
    issuer: https://login.example.com/realms/example
  links:
    support: mailto:support@example.com
  ai:
    provider: gemini

secrets:
  existingSecret: biostox-secrets

postgresql:
  enabled: false
externalDatabase:
  host: postgres.example.internal
  name: biostox
  username: biostox
  sslMode: Require

ingress:
  enabled: true
  className: nginx
  hosts: [biostox.example.com]
  tls:
    - secretName: biostox-tls
      hosts: [biostox.example.com]

backend:
  replicaCount: 2
frontend:
  replicaCount: 2
podDisruptionBudget:
  enabled: true
networkPolicy:
  enabled: true
```

Save the edited values as `my-values.yaml`. Use the same registry, repository prefix and tag as the images above.
Before installing, create the namespace if needed (`kubectl create namespace biostox`), prepare the external
database and [create the Secret](#secrets) in that namespace. The migration Job needs the password at install time.

```bash
helm install biostox ./charts/biostox --namespace biostox --wait --values my-values.yaml
helm test biostox --namespace biostox
```

The checkout's chart has a placeholder `appVersion`, so set `image.tag`. The published chart
(`oci://<registry>/charts/biostox`, with `--version`) uses the images of its own release.

A stopping pod keeps answering for `shutdownDelaySeconds` (60) while the load balancer drains it: raise it, and
`terminationGracePeriodSeconds`, if yours takes longer. The wait needs Kubernetes 1.30. The worker has one replica and
is replaced, never run twice.

## Database

PostgreSQL 16 or later (17 recommended) with a user that owns the database, so migrations can create tables and the
`pg_trgm` extension; on a managed service, check that it offers it.

```sql
CREATE ROLE biostox LOGIN PASSWORD '...';
CREATE DATABASE biostox OWNER biostox;
```

Without `externalDatabase.existingSecret`, the password is `database-password` in the main Secret. The connection has to be
encrypted unless you set `externalDatabase.sslMode`. If you connect through a proxy sidecar, add it with
`backend.extraContainers` and `worker.extraContainers`, and as a native sidecar (`restartPolicy: Always`) in
`database.migrationJob.initContainers`; it takes `sslMode: Disable`.

The bundled PostgreSQL (`postgresql.enabled`, the default) is one pod with a volume, no replication and no backups: for a
trial. Its claim survives `helm uninstall`; delete it to drop the data.

## Secrets

```bash
kubectl -n biostox create secret generic biostox-secrets \
  --from-literal=database-password='...' \
  --from-literal=accounts-client-secret='...' \
  --from-literal=signing-secret="$(openssl rand -hex 32)" \
  --from-literal=ai-api-key='...'
```

The [full key list](configuration.md#helm-secret-keys) has the optional keys too. A key your settings need must be
there, or the pods stay in `CreateContainerConfigError`. The migration Job runs before the release's other resources and
reads the database password, so create the Secret (or its `ExternalSecret`) first. Without `existingSecret` the chart generates the bundled database's
password on the first install and reads it back later; tools that render without cluster access (Argo CD,
`helm template`) can't do that, so set it there.

## Routing

The web app asks search engines to leave its pages out of results with `noindex, follow`.
Keep authentication and access checks in place even if a crawler ignores this instruction.

The chart's Ingress (`ingress.enabled`) or HTTPRoute (`httpRoute.enabled`) sends `/api`, exactly `/mcp` and the prefix
`/.well-known/oauth-protected-resource` to the API, and the rest to the frontend. Whatever is in front has to allow:

- unbuffered responses of at least two minutes under `/api/workspaces/{slug}/assistant`, where Ask streams its answers
  (nginx's ingress controller needs nothing for the buffering);
- request headers of 32 KB: access tokens with the `workspaces` claim reach about 13 KB (ingress-nginx:
  `large-client-header-buffers: "4 32k"`).

Health endpoints aren't routed; a load balancer's health check targets the Services directly. Without either, the
frontend proxies to the API itself, which is what makes `kubectl port-forward` to it work.

With `networkPolicy.enabled`, limit `networkPolicy.ingressFrom` to your ingress controller. The worker fetches the live
sources ([the hosts](sources.md#hosts)), which `networkPolicy.allowExternalEgress` (the default) allows. Add a
`networkPolicy.extraEgress` rule when Accounts or a model server runs in the same cluster.

### Behind a load balancer

Preserve `Host` including its port. The API ignores `X-Forwarded-Host` and trusts
`X-Forwarded-For` and `X-Forwarded-Proto` only from proxies listed in
`config.forwardedHeaders.knownNetworks`
(by default none but loopback, so no client can claim another address). Those
headers give the API the client's address, which its logs and rate limits use,
and the original `https` scheme, which HSTS needs. Unless you list your
proxies, every request appears to come from the ingress controller over plain
HTTP.

- **An ingress controller or Gateway in the cluster** (or the frontend's
  nginx, when it proxies `/api` itself): list the pod network range it
  connects from (for example `10.0.0.0/8`), with `forwardLimit: 1`.
- **Google Cloud's external Application Load Balancer** (GKE Gateway or
  Ingress): requests reach the pods from Google's front ends (GFEs) in
  `35.191.0.0/16` and `130.211.0.0/22`, with
  `X-Forwarded-For: <client>,<forwarding-rule IP>`. The API reads that header
  from the right and only moves on to the next entry while the address the
  hop came from is trusted. So trust the GFE ranges **and** the load
  balancer's forwarding-rule IP as a `/32`, and read two hops:

  ```yaml
  config:
    forwardedHeaders:
      knownNetworks: [35.191.0.0/16, 130.211.0.0/22, 203.0.113.10/32]   # last: your forwarding rule's IP
      forwardLimit: 2
  ```

  `forwardLimit: 2` alone is not enough: with only the GFE ranges listed,
  the forwarding-rule IP is recorded as every request's client.

- **Another proxy in front of the ingress** adds a hop: list it too and raise
  `forwardLimit` by one.

Only list addresses that can't be reached by clients directly; anything in
`knownNetworks` can set the client address and scheme the API sees. Compose
needs nothing: it trusts the private ranges of its own network, which only
the frontend's nginx can reach the API from.

## AI providers

Biostox needs no AI provider: Explore, its live sources and Catalogs work
without one. A provider turns on **Ask**, the in-app assistant
([agents.md](agents.md#ask-the-in-app-assistant)), and ingestion can use it for
optional [AI enrichment](configuration.md#ai-enrichment) of new records. Pick one:

| Provider | Values | Secret |
|---|---|---|
| Gemini API | `config.ai.provider: gemini` | `ai-api-key` from [AI Studio](https://aistudio.google.com/apikey) |
| OpenAI-compatible | `config.ai.provider: openai`, `config.ai.baseUrl`, `config.ai.model` | `ai-api-key` if the service needs one |
| Anthropic | `config.ai.provider: anthropic`, `config.ai.model` | `ai-api-key` |
| Vertex AI | `config.ai.provider: vertex`, `config.ai.projectId`, `config.ai.location` | none: workload identity via `serviceAccount.annotations` |

With Google the default model is `gemini-3.5-flash-lite`. See [the settings](shared-settings.md#ai), [offering more than one
model](configuration.md#offering-more-than-one-model) and [running a local model with
Ollama](configuration.md#using-a-local-model-with-ollama).
Ask's model calls count as the workspace's usage, for the person asking; the
ones made by enrichment are the installation's cost.

The API pods call the provider for Ask and the worker pod for enrichment, so with
`networkPolicy.enabled` both need egress to it: on by default for the internet
(`networkPolicy.allowExternalEgress`); add an `extraEgress` rule for
in-cluster model servers.

## Market data providers

Prices in the Markets lens and on company pages are optional. Which provider
fits depends on who uses your installation:

- **Other people sign in to it**: turn on `config.marketData.iex.enabled`
  (`Iex__Enabled=true` with Compose). It shows a daily price from the IEX
  exchange, one day old. It is free, needs no key, and IEX lets you show it to
  anyone.
- **Only you use it**: your own [Finnhub](https://finnhub.io/register) key
  (`finnhub-api-key`) adds the current price and the day's change, and a
  [Polygon](https://polygon.io/dashboard/signup) key (`polygon-api-key`), now
  called Massive, adds six months of daily closes at once. Put them in the
  Secret, or in `.env` (`Finnhub__ApiKey`, `Polygon__ApiKey`) with Compose.

[Market data](configuration.md#market-data) compares them and has the settings.
Before you turn one on:

- **Terms of use.** Finnhub's personal plans and Polygon's individual plans are
  for your own use, also when you pay for them. Showing their prices to anyone
  else needs a plan or an agreement that says so.
- **Downloads.** IEX's file for one day has 4 to 10 GB. The worker doesn't
  store it, but your provider may charge for the traffic.
- **Rate limits.** Set `config.marketData.finnhub.requestsPerMinute` and
  `config.marketData.polygon.requestsPerMinute` to fit your plans. Installations
  with the same key share its limit.
- **Network policy.** The worker reaches `marketdata.iex.io`, `www.sec.gov`,
  `finnhub.io` and `api.polygon.io` over HTTPS;
  `networkPolicy.allowExternalEgress` (the default) allows that.

Biostox shows what the providers return and is not a source of investment
advice.

## Operator cutover

Upgrade the API, worker and browser together. Two more variables, set on the backend and the worker, are off by default:

- `AdministrationSupport__SendCopies=true` sends reviewers a copy of what was reported, and the picture, browser logs and
  page of a bug report. Without it they get the title and ID of an item, and only the text of a bug report.
- `AdministrationSupport__AllowPrivateHttp=true` accepts an `http` origin. Use it only inside a cluster whose network
  policy admits nobody but the apps.

Accounts handles bug reports by default. To route them to Administration, first create a private Support
queue with this installation's instance ID and **no item kinds**. Test the operator response path and keep
an independent support contact available. Pause intake and drain the old mailbox before switching.

Set `AdministrationSupport__Enabled=true` and `AdministrationSupport__Origin` on both backend and worker.
Use a private origin without a trailing slash. Set `AdministrationSupport__ServiceKey` from a dedicated
Secret containing 32–64 random bytes in single-line Base64. Leave `AdministrationSupport__ItemKinds` unset.
For Helm, merge these environment variables into each workload's `extraEnv` by name. Keep credentials out of
frontend configuration. Send a synthetic bug, check what reaches the queue
and confirm that retrying a failed submission creates one case. An outage must never send it to both systems.

## Google Analytics

Google Analytics 4 (GA4) is **off by default**. To count the actions below, use your own web stream and
[configure the API and website consent flow](shared-settings.md#google-analytics). The API counts successful actions by
signed-in visitors who opted in. The first eligible action also sends `activation`.

Search terms, filters and the contents of saved views stay out of the events.

| Event | When Biostox counts it |
| --- | --- |
| `research_used` | Explore returns the first page of a search with a query or filter and at least the default page size |
| `watchlist_created` | Someone creates a saved view |
| `alert_configured` | Someone creates a private alert feed |

## Backups

Biostox keeps its data in PostgreSQL. Back up the database and keep the current and previous
[signing secrets](configuration.md#helm-secret-keys) safe. They are needed to decrypt briefing destinations.

- **Managed databases**: enable automated backups and point-in-time recovery.
- **Bundled PostgreSQL**: take logical dumps, for example from a CronJob or by
  hand:

  ```bash
  kubectl -n biostox exec biostox-postgresql-0 -- \
    sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" --format=custom' > biostox.dump
  ```

  Before restoring, record the replica counts and stop the API and worker.

  ```bash
  kubectl -n biostox scale deploy/biostox-backend deploy/biostox-worker --replicas=0
  ```

  Wait for those pods to terminate. Check the dump and restore into an empty database.

  ```bash
  kubectl -n biostox exec -i biostox-postgresql-0 -- \
    sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --exit-on-error' < biostox.dump
  ```

  After a successful restore, return to the previous replica counts. This example assumes one of each.

  ```bash
  kubectl -n biostox scale deploy/biostox-backend deploy/biostox-worker --replicas=1
  ```

Test restores. Back up before every upgrade.

## Upgrades and migrations

Read the releases you pass in `CHANGELOG.md`, back up, and run `helm upgrade` with the new chart and images. With an
external database a Job migrates it before the new pods start (`database.migrate: job`); if it fails, the old version
keeps running and `kubectl -n biostox logs job/biostox-migrate` says why. With the bundled one the API migrates as it
starts. Migrations only move forward: `helm rollback` doesn't bring the old schema back.

By default, the chart creates a service account for the migration Job (`biostox-migrate` in this example).
Set its name with `database.migrationJob.serviceAccount.name`. With `serviceAccount.create=false`, the Job uses
the app's service account unless you give it a separate name. Grant the Job's account access if the database
requires a cloud identity.

## Running with Docker Compose

`compose.yaml` builds and runs the same services on one machine, for development. Copy `.env.example` to `.env`, fill in
its **Accounts** section and set `POSTGRES_PASSWORD` before the first start. Set `APP_SIGNING_SECRET` to a private random
value of at least 32 characters. Generate it once with `openssl rand -hex 32` and keep it across restarts.

Then start the stack.

```sh
docker compose up -d --build --wait
```

Accounts' own development stack starts Accounts and
Biostox together, already connected.

## External profile images

Images load from the app itself, local data and browser blobs by default. If your identity provider
serves profile pictures elsewhere, set the frontend environment variable `CSP_IMG_SRC` to the exact
HTTPS origins you trust, separated by spaces. For example, set it to `https://images.example.org` for
that host alone. In Helm, list them in `frontend.csp.imgSrc`. Leave it empty if you only use local images.
