#!/usr/bin/env bash
# Runs a built image with a hardened runtime and checks its defaults. Usage: docker/smoke-test.sh <image>
set -euo pipefail

image="$1"
name="vitalstream-smoke-$$"
keys="$(mktemp)"
trap 'docker rm -f "$name" >/dev/null 2>&1 || true; rm -f "$keys"' EXIT

fail() {
    echo "smoke test failed: $1" >&2
    docker logs "$name" >&2 || true
    exit 1
}

user="$(docker image inspect --format '{{.Config.User}}' "$image")"
[[ "$user" =~ ^[1-9][0-9]*$ ]] || fail "image user is '$user', expected a non-root numeric id"

# "docker run -P" publishes every declared port, so the internal health port must not be declared.
declared="$(docker image inspect --format '{{range $port, $_ := .Config.ExposedPorts}}{{$port}} {{end}}' "$image")"
[[ "$declared" == "8080/tcp " ]] || fail "the image declares the ports '$declared', expected 8080 only"

# The host needs a connection string to start. Nothing below reaches the database, so it points nowhere.
database="Host=127.0.0.1;Port=1;Username=vitalstream"

# A synthetic instance key file (pepper and queue-signing seed), mounted read-only where the image expects it. The
# container's user must be able to read it.
printf 'pepper-id=smoke\npepper=%s\nqsk=%s\n' "$(head -c 32 /dev/urandom | base64)" "$(head -c 32 /dev/urandom | base64)" >"$keys"
chmod 644 "$keys"
mount_keys=(-v "$keys:/run/secrets/vitalstream-keys:ro")

state() {
    docker container inspect --format "{{.State.$1}}" "$name"
}

# Runs the image with the given options and expects it to refuse to start, naming the setting in its last words.
expect_refusal() {
    local reason="$1" setting="$2"
    shift 2
    docker run -d --name "$name" -e "ConnectionStrings__VitalStream=$database" "$@" "$image" >/dev/null
    for _ in $(seq 1 30); do
        [[ "$(state Running)" == true ]] || break
        sleep 1
    done
    [[ "$(state Running)" == false && "$(state ExitCode)" != 0 ]] || fail "the image started $reason"
    # Read first, then search: with pipefail, "docker logs | grep -q" fails when grep matches early and the writer
    # gets a broken pipe.
    local logs
    logs="$(docker logs "$name" 2>&1)"
    grep -q 'OptionsValidationException' <<<"$logs" || fail "it stopped for another reason than $reason"
    grep -q "$setting" <<<"$logs" || fail "the refusal $reason does not name $setting"
    docker rm -f "$name" >/dev/null
}

expect_refusal "without a public origin" "PublicOrigin" "${mount_keys[@]}" --ulimit memlock=-1
expect_refusal "without the instance key file" "VitalStream:Keys:File" \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test --ulimit memlock=-1
expect_refusal "without lockable memory" "memlock" "${mount_keys[@]}" \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test --ulimit memlock=0

# The migrate command exits by itself, with an error when there is no database. It needs no other setting.
if migration="$(docker run --rm --read-only --tmpfs /tmp --cap-drop ALL -e "ConnectionStrings__VitalStream=$database" \
    "$image" migrate 2>&1)"; then
    fail "migrate succeeded without a database"
fi
grep -q 'MigrateCommand' <<<"$migration" || fail "migrate did not run: $migration"

# Requests through a published port reach the container from the default bridge network.
bridge="$(docker network inspect bridge --format '{{(index .IPAM.Config 0).Subnet}}')"
docker run -d --name "$name" \
    --read-only --cap-drop ALL --security-opt no-new-privileges --ulimit memlock=-1 "${mount_keys[@]}" \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test \
    -e "ConnectionStrings__VitalStream=$database" \
    -e "VitalStream__Hosting__TrustedProxies__0=$bridge" \
    -p 127.0.0.1::8080 -p 127.0.0.1::8081 "$image" >/dev/null

# 8081 is published here only so that the test can reach it.
base="http://$(docker port "$name" 8080/tcp | head -n 1)"
internal="http://$(docker port "$name" 8081/tcp | head -n 1)"
for _ in $(seq 1 30); do
    curl --silent --fail "$base/alive" >/dev/null && break
    sleep 1
done

status() {
    curl --silent --output /dev/null --write-out '%{http_code}' "$@"
}

# A request as the public host name, which anything but a health probe needs.
as_host() {
    status -H 'Host: vitalstream.test' "$@"
}

[[ "$(status "$base/alive")" == 200 ]] || fail "/alive is not healthy"
[[ "$(status "$internal/health")" == 200 ]] || fail "/health is not healthy on the health port"
[[ "$(status "$base/health")" == 404 ]] || fail "/health answers on the public port"
[[ "$(status -H 'Host: vitalstream.test:8081' "$base/health")" == 404 ]] || fail "a Host header opened /health"
[[ "$(status "$base/page")" == 400 ]] || fail "a foreign host name was accepted"
[[ "$(as_host "$base/page")" == 403 ]] || fail "plain HTTP was not refused"
[[ "$(as_host -H 'X-Forwarded-Proto: https' "$base/page")" == 404 ]] || fail "the trusted proxy was not believed"
[[ "$(as_host -X POST -H 'X-Forwarded-Proto: https' "$base/page")" == 403 ]] || fail "a POST without Origin passed"
[[ "$(as_host -X TRACE "$base/page")" == 405 ]] || fail "TRACE was not refused"

echo "smoke test passed"
