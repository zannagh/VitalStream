{{/* Every object is named after the release. */}}
{{- define "vitalstream.fullname" -}}
{{- .Release.Name | trunc 40 | trimSuffix "-" -}}
{{- end -}}

{{- define "vitalstream.selectorLabels" -}}
app.kubernetes.io/name: vitalstream
app.kubernetes.io/instance: {{ .root.Release.Name }}
app.kubernetes.io/component: {{ .component }}
{{- end -}}

{{- define "vitalstream.labels" -}}
{{ include "vitalstream.selectorLabels" . }}
app.kubernetes.io/version: {{ .root.Chart.AppVersion | quote }}
app.kubernetes.io/managed-by: {{ .root.Release.Service }}
helm.sh/chart: {{ printf "%s-%s" .root.Chart.Name .root.Chart.Version | replace "+" "_" }}
{{- end -}}

{{/* A digest wins over the tag; no tag means the chart's appVersion. */}}
{{- define "vitalstream.image" -}}
{{- with .Values.image -}}
{{- if .digest -}}
{{- printf "%s@%s" .repository .digest -}}
{{- else -}}
{{- printf "%s:%s" .repository (default $.Chart.AppVersion .tag | toString) -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{/* Options of every pod: no kube API token, no service env variables, placement and the pod security context. */}}
{{- define "vitalstream.podOptions" -}}
automountServiceAccountToken: false
enableServiceLinks: false
securityContext:
  {{- toYaml .Values.podSecurityContext | nindent 2 }}
{{- with .Values.imagePullSecrets }}
imagePullSecrets:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- with .Values.nodeSelector }}
nodeSelector:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- with .Values.tolerations }}
tolerations:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- end -}}

{{/* ConnectionStrings__VitalStream from a secret. Usage: include "vitalstream.connectionString" <{name, key}> */}}
{{- define "vitalstream.connectionString" -}}
- name: ConnectionStrings__VitalStream
  valueFrom:
    secretKeyRef:
      name: {{ required "database.connectionStringSecret.name is required" .name | quote }}
      key: {{ .key | quote }}
{{- end -}}
