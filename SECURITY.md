# Security policy

## Reporting a vulnerability

Please **do not** report security vulnerabilities through public issues,
discussions or pull requests.

Report them privately through GitHub:
[Report a vulnerability](https://github.com/jagveerllc/biostox/security/advisories/new)
(the repository's **Security** tab → **Advisories** → **Report a
vulnerability**).

Please include:

- the affected version (shown by `GET /api/config`) and how Biostox is deployed,
- a description of the issue and its impact,
- steps to reproduce or a proof of concept,
- any suggested fix.

You can expect an acknowledgement within a few days and an assessment within
two weeks. We'll keep you updated, coordinate a fix and a release, and credit
you in the advisory unless you prefer otherwise. Please give us a reasonable
time to release a fix before disclosing the issue publicly.

## Supported versions

Security fixes are made in the latest release. Older versions aren't patched;
upgrade to the latest release to get fixes.

## Scope and hardening notes

In scope: the backend API and worker, the web app, the container images, the
Helm chart and the compose files in this repository.

Deployment choices that matter for security:

- Keep secrets (database password, Accounts client secret, AI and market data API keys) in a
  Secret or `.env` file, never in values files or images.
- Ingestion only fetches public `http(s)` addresses, with size and time
  limits; loopback, private, link-local and cloud metadata addresses are
  refused. Ingested text is shown as text, never as HTML. Addresses people
  suggest for Catalogs are stored and shown as links, never fetched.
- The browser keeps its session in `localStorage`; see
  [self-hosting.md](docs/self-hosting.md#prepare-accounts).
- The Helm chart runs every container as non-root with a read-only root
  filesystem and offers NetworkPolicies (`networkPolicy.enabled`).
