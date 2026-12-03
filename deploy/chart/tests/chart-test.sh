#!/usr/bin/env bash
# Offline tests of the chart: helm lint, helm template with every CI values file, kubeconform on the output, and the
# rules a render can break silently. Needs helm, yq (mikefarah v4) and kubeconform; no cluster.
#   deploy/chart/tests/chart-test.sh
set -euo pipefail

CHART="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$(mktemp -d)"
trap 'rm -rf "$OUT"' EXIT
FAILED=0

fail() { echo "FAIL: $*" >&2; FAILED=$((FAILED + 1)); }
render() { helm template vitalstream "$CHART" --namespace vitalstream "$@"; }
# q <file> <yq expression>: evaluate on each document of a render, one result per line.
q() { yq e -r -N "$2" "$1"; }

for values in "$CHART"/ci/*-values.yaml; do
  name="$(basename "$values" .yaml)"
  f="$OUT/$name.yaml"
  helm lint --strict "$CHART" -f "$values" || fail "$name: helm lint"
  render -f "$values" > "$f" || { fail "$name: helm template"; continue; }
  kubeconform -strict -summary "$f" || fail "$name: kubeconform"

  [[ -z "$(q "$f" 'select(.kind == "Secret") | .metadata.name')" ]] || fail "$name: renders a Secret"
  hook="$(q "$f" 'select(.kind == "Job") | .metadata.annotations["argocd.argoproj.io/hook"]')"
  [[ "$hook" == PreSync ]] || fail "$name: the migration Job is not a PreSync hook"
  [[ "$(q "$f" 'select(.kind == "Deployment") | .spec.replicas')" == 1 ]] || fail "$name: replicas"
  open="$(q "$f" 'select(.kind == "Deployment" or .kind == "Job") | .spec.template.spec |
    .containers[] |
    select(.securityContext.readOnlyRootFilesystem != true or .resources.limits.memory == null) | .name')"
  [[ -z "$open" ]] || fail "$name: writable root filesystem or no memory limit: $open"
  mode="$(q "$f" 'select(.kind == "Deployment") | .spec.template.spec.volumes[] | select(.name == "keys") |
    .secret.defaultMode')"
  [[ "$mode" == 0440 || "$mode" == 288 ]] || fail "$name: key secret mode is $mode"
  user="$(q "$f" 'select(.kind == "Deployment") | .spec.template.spec.securityContext |
    (.runAsNonRoot == true and .runAsUser == 1654 and .fsGroup == 1654)')"
  [[ "$user" == true ]] || fail "$name: the pod does not run as non-root user 1654 with fsGroup 1654"
done

base=(-f "$CHART/ci/minimal-values.yaml")
rejects() { if render "${base[@]}" "$@" >/dev/null 2>&1; then fail "accepted: $*"; fi; }
rejects --set replicas=2
rejects --set publicOrigin=http://health.example.org
rejects --set publicOrigin=
rejects --set keys.secretName=
rejects --set files.existingClaim=
rejects --set database.connectionStringSecret.name=
rejects --set ingress.enabled=true --set ingress.host=other.example.org
rejects --set env.APNS_PRIVATE_KEY=x
rejects --set env.ConnectionStrings__VitalStream=x
rejects --set env.VitalStream__Keys__AnchorFile=/tmp/x
rejects --set map.tileUrl=http://tiles.example.org
rejects --set env.VitalStream__Map__TileUrl=x

render "${base[@]}" | grep -q VitalStream__Map__ && fail "the map's tiles are not off by default"
printf 'map:\n  tileUrl: "https://tile.openstreetmap.org/{z}/{x}/{y}.png"\n' > "$OUT/tiles.yaml"
render "${base[@]}" -f "$OUT/tiles.yaml" | grep -qF 'value: "https://tile.openstreetmap.org/{z}/{x}/{y}.png"' ||
  fail "the tile address is not passed on"

digest="sha256:$(printf 'a%.0s' {1..64})"
render "${base[@]}" --set image.digest="$digest" | grep -q "ghcr.io/zannagh/vitalstream@$digest" ||
  fail "the image digest is not used"

[[ "$FAILED" -eq 0 ]] || { echo "$FAILED failure(s)" >&2; exit 1; }
echo "chart tests passed"
