#!/usr/bin/env bash
# Every unit test suite: ./test.sh. BIOSTOX_TEST_POSTGRES also runs the database tests (CONTRIBUTING.md). The chart, image
# and end-to-end checks are in cloudbuild/ci.yaml.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

dotnet build backend/Biostox.slnx --nologo
backend/scripts/check-migrations.sh
dotnet test backend/Biostox.slnx --no-build --nologo

(cd test/stub-sources && npm test)
(cd test/stub-model && npm test)

cd spa/biostox
npm ci --no-audit --no-fund
npm run lint
npm run format:check
npm run typecheck
npm test -- --watch=false
