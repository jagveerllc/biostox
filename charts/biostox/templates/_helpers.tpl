{{/* What is Biostox's own in the shared templates (_common.tpl). */}}

{{- define "biostox.own.secretKeys" -}}
- { key: polygon-api-key, setting: Polygon__ApiKey, needed: false }
- { key: finnhub-api-key, setting: Finnhub__ApiKey, needed: false }
{{- end }}

{{- define "biostox.own.env" -}}
{{- $c := .root.Values.config }}
{{- if and (eq .role "api") $c.administration.enabled }}
{{- include "biostox.setting" (dict "name" "Administration" "value" (omit $c.administration "existingSecret")) }}
- name: Administration__SigningKey
  {{- include "biostox.secretKeyRef" (dict "name" $c.administration.existingSecret "key" "administration-signing-key" "optional" false) | nindent 2 }}
{{- end }}
{{- range $name, $section := dict "Assistant" $c.assistant "Catalogs" $c.catalogs "Finnhub" $c.marketData.finnhub "Iex" $c.marketData.iex "Ingestion" (omit $c.ingestion "feeds") "Polygon" $c.marketData.polygon "Tools" $c.tools }}
{{- include "biostox.setting" (dict "name" $name "value" $section) }}
{{- end }}
{{- end }}

{{/* A feed's id would lose its case as a variable. */}}
{{- define "biostox.own.settings" -}}
{{- toYaml (dict "Ingestion" (dict "Feeds" .Values.config.ingestion.feeds) "Markets" .Values.config.markets) }}
{{- end }}

{{- define "biostox.own.frontendEnv" -}}
{{- end }}

{{- define "biostox.own.routes" -}}
{{- end }}

{{- define "biostox.own.hosts" -}}
{{- end }}
