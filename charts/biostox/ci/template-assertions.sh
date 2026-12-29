#!/usr/bin/env bash
# What Biostox's chart must do: the checks that every app has (checks.sh), then its own.
# shellcheck source=charts/biostox/ci/checks.sh
. "$(dirname "${BASH_SOURCE[0]}")/checks.sh"

sources=(-f "$ci/sources-values.yaml")

echo "# Private curation"
expect_lacks "local mode has no delegation settings" "$(rendered)" Administration__ administration-signing-key
delegated=(--set config.administration.enabled=true)
expect_refused "delegation requires curators" "config.administration.subjects" "${delegated[@]}"
delegated+=(--set 'config.administration.subjects={curator}')
expect_refused "delegation requires its own Secret" "config.administration.existingSecret" "${delegated[@]}"
delegated+=(--set config.administration.existingSecret=curation-key)
expect_has "the API receives curator access" "$(deployment backend "${delegated[@]}")" \
  'name: Administration__Enabled' 'name: Administration__Subjects__0' 'name: Administration__SigningKey' \
  'name: curation-key' 'key: administration-signing-key'
expect_lacks "the worker has no delegation settings" "$(deployment worker "${delegated[@]}")" Administration__ administration-signing-key
expect_lacks "provider routes stay private" "$(rendered "${delegated[@]}")" /internal/administration
expect_refused "arbitrary settings cannot turn delegation off" "Use config.administration" --set config.extraAppSettings.Administration.Enabled=false
expect_refused "extra variables cannot override delegation" "Use config.administration" --set 'backend.extraEnv[0].name=Administration__Enabled' --set-string 'backend.extraEnv[0].value=true'
expect_has "support settings are independent" "$(deployment backend --set 'backend.extraEnv[0].name=AdministrationSupport__Enabled' --set-string 'backend.extraEnv[0].value=true')" AdministrationSupport__Enabled

echo "# The worker and its sources"

expect_has "there is one worker at a time" "$(deployment worker)" "type: Recreate"
expect_has "sources, AI limits and curators reach the worker" "$(deployment worker "${sources[@]}")" \
  "name: Ingestion__Sources__Nsf__Enabled" "name: Ingestion__Sources__Sec__UserAgent" 'value: "Example Labs admin@example.org"' \
  "name: Ingestion__Ai__MaxTokensPerDay" 'value: "5000000"' "name: Catalogs__Curators__1" 'value: "user|b"'
files=$(rendered "${sources[@]}" -f "$ci/hosted-values.yaml")
for name in "t-$app" "t-$app-migrate"; do
  expect_has "feeds and issuers are in the settings file $name" "$(doc ConfigMap "$name" <<<"$files")" '"example-news": {' '"symbol": "VRTX"'
done
feed=config.ingestion.feeds
expect_refused "a feed needs a publisher" "$feed.example-news needs url and publisher" --set $feed.example-news.url=https://news.example.org/feed.xml
expect_refused "...and an id in small letters" "does not match pattern" --set $feed.Example.url=https://news.example.org/feed.xml,$feed.Example.publisher=Example
expect_refused "a source has a shortest interval" "intervalMinutes" --set config.ingestion.sources.nsf.intervalMinutes=60
expect_refused "sources need the worker" "config.ingestion.enabled needs worker.enabled" --set worker.enabled=false
for key in enabled suggestNames; do
  expect_refused "ingestion.ai.$key needs a model" "config.ingestion.ai.$key requires config.ai.provider" --set "config.ingestion.ai.$key=true"
done
expect_refused "a curator has a subject" "/config/catalogs/curators" --set 'config.catalogs.curators={ }'
issuer='{"symbol":"VRTX","exchange":"Nasdaq","name":"Vertex","identitySourceUrl":"https://www.sec.gov/","aliases":["Vertex"]}'
expect_refused "an issuer is listed once" "config.markets.issuers lists VRTX twice" --set-json "config.markets.issuers=[$issuer,$issuer]"
expect_refused "...by its symbol in capitals" "/config/markets/issuers/0/symbol" --set-json "config.markets.issuers=[${issuer/VRTX/vrtx}]"
expect_refused "...with a name to look for" "/config/markets/issuers/0/aliases" --set-json "config.markets.issuers=[${issuer/\"Vertex\"]/]}]"

echo "# Market data, Ask and tools"

for provider in Polygon Finnhub; do
  expect_has "$provider's key is optional" "$(setting "${provider}__ApiKey")" "key: ${provider,,}-api-key" "optional: true"
  expect_has "...and in the chart's Secret when you set it" "$(doc Secret "t-$app" <<<"$(rendered "${sources[@]}")")" "${provider,,}-api-key:"
done
expect_has "IEX's files are off unless you ask for them" "$(setting Iex__Enabled)" 'value: "false"'
expect_has "...and then the worker reads them" "$(setting Iex__Enabled --set config.marketData.iex.enabled=true)" 'value: "true"'
expect_has "requests to a provider can be limited" "$(setting Polygon__RequestsPerMinute "${sources[@]}")" 'value: "300"'
expect_has "...or not, with 0" "$(setting Finnhub__RequestsPerMinute "${sources[@]}")" 'value: "0"'
expect_refused "...but not less" "/config/marketData/polygon/requestsPerMinute" --set config.marketData.polygon.requestsPerMinute=-1
expect_has "Ask can have no daily limit" "$(setting Assistant__MaxModelCallsPerWorkspacePerDay "${sources[@]}")" 'value: "0"'
expect_refused "...but one an hour" "/config/assistant/requestsPerHour" --set config.assistant.requestsPerHour=0
expect_refused "a tool's result has room for a record" "/config/tools/maxResultBytes" --set config.tools.maxResultBytes=1000
expect_has "Ask can be sold on its own" "$(setting Commerce__Resources__Assistant --set config.commerce.resources.assistant=studio)" 'value: "studio"'

finish
