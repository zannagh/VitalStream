#!/usr/bin/env bash
# Runs a built image with a hardened runtime and checks its defaults. Usage: docker/smoke-test.sh <image>
set -euo pipefail

image="$1"
name="vitalstream-smoke-$$"
trap 'docker rm -f "$name" >/dev/null 2>&1 || true' EXIT

fail() {
    echo "smoke test failed: $1" >&2
    docker logs "$name" >&2 || true
    exit 1
}

user="$(docker image inspect --format '{{.Config.User}}' "$image")"
[[ "$user" =~ ^[1-9][0-9]*$ ]] || fail "image user is '$user', expected a non-root numeric id"

# Without settings the container must refuse to start.
docker run -d --name "$name" "$image" >/dev/null
state() {
    docker container inspect --format "{{.State.$1}}" "$name"
}
for _ in $(seq 1 30); do
    [[ "$(state Running)" == true ]] || break
    sleep 1
done
[[ "$(state Running)" == false && "$(state ExitCode)" != 0 ]] || fail "the image started without a public origin"
docker logs "$name" 2>&1 | grep -q 'OptionsValidationException' || fail "it stopped for another reason"
docker rm -f "$name" >/dev/null

# Requests through a published port reach the container from the default bridge network.
bridge="$(docker network inspect bridge --format '{{(index .IPAM.Config 0).Subnet}}')"
docker run -d --name "$name" \
    --read-only --cap-drop ALL --security-opt no-new-privileges \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test \
    -e "VitalStream__Hosting__TrustedProxies__0=$bridge" \
    -p 127.0.0.1::8080 "$image" >/dev/null

base="http://$(docker port "$name" 8080/tcp | head -n 1)"
for _ in $(seq 1 30); do
    curl --silent --fail "$base/alive" >/dev/null && break
    sleep 1
done

status() {
    curl --silent --output /dev/null --write-out '%{http_code}' "$@"
}

[[ "$(status "$base/alive")" == 200 ]] || fail "/alive is not healthy"
[[ "$(status "$base/health")" == 200 ]] || fail "/health is not healthy"
[[ "$(status "$base/page")" == 403 ]] || fail "plain HTTP was not refused"
[[ "$(status -H 'X-Forwarded-Proto: https' "$base/page")" == 404 ]] || fail "the trusted proxy was not believed"
[[ "$(status -X POST -H 'X-Forwarded-Proto: https' "$base/page")" == 403 ]] || fail "a POST without Origin passed"

echo "smoke test passed"
