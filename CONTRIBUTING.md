# Contributing to Biostox

Thanks for your interest in Biostox. Bug reports, fixes, documentation and
features are all welcome. By participating you agree to the
[Code of Conduct](CODE_OF_CONDUCT.md).

## Reporting issues

- **Bugs**: open an issue with the version (`/api/config` shows it), how you
  run Biostox (compose, Helm), what you did, what you expected and what
  happened. Logs help.
- **Security problems**: don't open an issue; see [SECURITY.md](SECURITY.md).
- **Features**: open an issue to discuss larger changes before you build them.

## Development setup

Use the .NET 10 SDK, Node.js 22.22.3+ (22.x) or 24.15+ (24.x),
Make and Docker with Compose v2.

Biostox runs with Accounts, so development uses Accounts' development stack: with
its checkout next to this one, everything but Biostox runs in containers and
Biostox runs on your machine with hot reload. Run each `host-` command in a
terminal of its own.

```bash
make -C ../accounts/dev up DEV_APP=biostox
make -C ../accounts/dev seed                         # people, a team and plans to sign in with
make -C ../accounts/dev host-api DEV_APP=biostox     # the API and the worker
make -C ../accounts/dev host-spa DEV_APP=biostox     # the web app; it proxies /api and /mcp
```

Set `Ingestion__Enabled=false` in the API's terminal before starting it to
work with the bundled records only.

Run these checks from the repository root.

| Task | Command |
|---|---|
| Every unit test suite | `./test.sh` |
| Backend tests | `cd backend && dotnet test` |
| Frontend checks and build | `cd spa/biostox && npm ci && npm run lint && npm run format:check && npm run typecheck && npm test -- --watch=false && npm run build` |
| Database-backed tests | `BIOSTOX_TEST_POSTGRES="Host=localhost;Port=5432;Username=biostox;Password=biostox" dotnet test backend/Biostox.slnx` (needs a user that may create databases) |
| Add a migration | `backend/scripts/add-migration.sh <Name>` (adds it to every DbContext whose model changed) |
| Check for missing migrations | `backend/scripts/check-migrations.sh` |
| End-to-end and visual tests | against a compose stack: [test/e2e/README.md](test/e2e/README.md) |
| Compose smoke test | `scripts/compose-smoke.sh`, with the end-to-end stack running (curl and jq) |
| Seed data | `python3 scripts/catalogs/build-directory.py --check`, `python3 scripts/catalogs/import-biodev.py --check`, `python3 scripts/discovery/build-issuer-directory.py --check`, `python3 scripts/discovery/validate-corpus.py`, `node scripts/anatomy/build-body.mjs --check`, `python3 scripts/discovery/test-market-companies.py` |
| Stub sources and stub model | `(cd test/stub-sources && npm test)`, `(cd test/stub-model && npm test)` |
| Chart checks | Run the Helm and kubeconform checks below |
| Shell scripts | `git ls-files '*.sh' \| xargs shellcheck -x -P SCRIPTDIR` |

Lint and validate each CI values file on top of `ci/base.yaml`, which holds the required settings. The pinned CRD catalog supplies
the Gateway API `HTTPRoute` schema.

```bash
for f in charts/biostox/ci/*-values.yaml; do
  helm lint charts/biostox --strict --values charts/biostox/ci/base.yaml --values "$f"
  helm template biostox charts/biostox --namespace biostox --values charts/biostox/ci/base.yaml --values "$f" |
    kubeconform -strict -summary -kubernetes-version 1.33.0 -schema-location default \
      -schema-location 'https://raw.githubusercontent.com/datreeio/CRDs-catalog/3eb90d47aba8d61919d4419dd38301536e32a94b/{{.Group}}/{{.ResourceKind}}_{{.ResourceAPIVersion}}.json'
done
charts/biostox/ci/template-assertions.sh
```

## Pull requests

1. Fork and create a branch from `main`.
2. Keep the change focused. Add or update tests for behaviour you change.
3. Make sure `./test.sh` passes and, for packaging changes, the chart and
   compose checks above.
4. Update the docs (`docs/configuration.md` for new settings, `docs/api.md` for routes and problems; a new Helm
   value or secret needs `values.yaml`, `values.schema.json` and, if it can
   make pods fail to start, a check in `ci/template-assertions.sh`).
5. Open a pull request describing what changed and why. GitHub runs the
   tests of the server and the web app on it
   ([`pull-request.yml`](.github/workflows/pull-request.yml)), without any
   secret. The other checks run after the merge
   ([Continuous integration](#continuous-integration)), so run those that
   cover your change before you open it.

Style: the backend follows the existing Clean Architecture layout and .NET
conventions; the frontend uses the repository's ESLint and Prettier settings
(`npm run lint`, `npm run format`).

### Commit messages

We encourage, but don't require, [Conventional Commits](https://www.conventionalcommits.org/)
(`feat: ...`, `fix: ...`, `docs: ...`, `chore: ...`). Maintainers write each
release's notes in [CHANGELOG.md](CHANGELOG.md) from the merged changes, so a
clear title matters most.

## Continuous integration

CI and releases run on Google Cloud Build, from the configs in
[`cloudbuild/`](cloudbuild/):

- `ci.yaml`, on every push to `main`: the checks above, a scan of the Git
  history for secrets (reviewed findings are in `.gitleaks.toml`), both images,
  and the [end-to-end stack](test/e2e/README.md) built from them. Every check
  runs even when another fails; the last step names the failures. Test results
  and the screenshots are kept with the build.
- `publish.yaml`, on every push to `main`, and `release.yaml`, on release
  tags (see [Releases](#releases)), build the images of `images.txt`.

The build scripts, the image digests and the lint rules are copies of the
shared packages' ones, which update them. Dependabot updates the npm libraries;
the NuGet ones change by hand with each upgrade of the shared packages.

Pull requests on the public repository run [server and frontend checks on GitHub Actions](.github/workflows/pull-request.yml).
Only pushes to `main` and release tags trigger the Cloud Build jobs above. The triggers pass the registry, the reports
bucket and the source connection as substitutions; the configs leave them
empty and never name them. To try a config in a Google Cloud project of your
own, run it from the repository root with the commit it stands for:

```bash
gcloud builds submit --config=cloudbuild/ci.yaml --substitutions="_TEST_COMMIT=$(git rev-parse HEAD)" .
```

Without `_REGISTRY` the image builds start with an empty cache.

## Releases

Biostox has one version for everything it publishes. Maintainers first add
the version's section to [CHANGELOG.md](CHANGELOG.md) (`## X.Y.Z`: what
changed for users, agents and self-hosters, breaking changes, how to upgrade),
then verify CI passed on the exact commit on `main`.

**Hosted releases** go through the maintainers' approved Cloud Build tagger.
Direct tags skip that approval and still require CI.

**Independent publishers** can tag a verified checkout with their own
remote. Set `VERSION` to an unused SemVer without the leading `v` and
`TESTED_SHA` to the full tested commit. Never overwrite an existing tag.

```bash
(
  set -eu
  git fetch origin main --tags
  test "$(git rev-parse HEAD)" = "${TESTED_SHA:?Set the tested commit}"
  git merge-base --is-ancestor "$TESTED_SHA" origin/main
  grep -Fq "## ${VERSION:?Set VERSION} (" CHANGELOG.md
  git tag "v$VERSION" "$TESTED_SHA"
  git push origin "refs/tags/v$VERSION"
)
```

The release build (`cloudbuild/release.yaml`) then publishes, all at that
version, to the registry its trigger names:

- the `biostox-backend` and `biostox-frontend` images for `linux/amd64`,
- the Helm chart `biostox` (chart `version` and `appVersion` both set to the
  tag).

Final versions also move the `X.Y` and `latest` image tags. Pre-releases
(`-rc.N`, `-beta.N`) only publish their exact version. A tag that isn't
SemVer, or that points to a commit not on `main`, fails the build. The release
notes are the version's section of CHANGELOG.md; there are no GitHub Releases.
For now the registry is private: to run a release elsewhere, build the images
from its tag (`docker/`) and point the chart's `global.imageRegistry` and
`image.repositoryPrefix` at your registry.

Every push to `main` also publishes `sha-<commit>` image tags (amd64 only)
for testing (`cloudbuild/publish.yaml`), and moves `main` to them unless a
newer push is building; those builds report version `0.0.0-main.sha-<commit>`
(the 7-character short sha; the `sha-` prefix keeps it valid SemVer when the
sha is all digits).
Versions follow [Semantic Versioning](https://semver.org/).

## License

By contributing, you agree that your contributions are licensed under the
[AGPL-3.0](LICENSE), the license of this project.
