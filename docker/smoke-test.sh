#!/usr/bin/env bash
# Runs a built image with a hardened runtime and checks its defaults. Usage: docker/smoke-test.sh <image>
# Uses no bind mounts, so it also works where the docker daemon cannot see the files of this process (a runner that is
# itself a container): the key file is streamed into a created container (docker cp), which is committed as a throwaway
# image. That needs no builder, so it also sees an image that was only loaded into the local daemon.
set -euo pipefail

image="$1"
# Runners that are containers may share one docker daemon, so the names must not collide between jobs: CI ids, plus a
# random suffix (also when the ids are unset).
unique="${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-0}-${GITHUB_JOB:-job}-$(head -c 6 /dev/urandom | od -An -tx1 | tr -d ' \n')"
unique="${unique//[^A-Za-z0-9_.-]/-}"
name="vitalstream-smoke-$unique"
context="$(mktemp -d)"
keyed="vitalstream-smoke-keyed:$unique"
# curl 8.11.1, by the digest of its multi-platform image. The requests below come from a container on the default bridge
# network: the container's published ports would be on the daemon's host, which a containerised runner cannot reach.
curl_image="curlimages/curl@sha256:c1fe1679c34d9784c1b0d1e5f62ac0a79fca01fb6377cdd33e90473c6f9f9a69"
trap 'docker rm -f "$name" "$name-keyed" >/dev/null 2>&1 || true; docker volume rm -f "$name-state" >/dev/null 2>&1 || true; docker rmi -f "$keyed" >/dev/null 2>&1 || true; rm -f "$context/run/secrets/vitalstream-keys"; rmdir "$context/run/secrets" "$context/run" "$context" 2>/dev/null || true' EXIT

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

# A synthetic instance key file (pepper and queue-signing seed), put where the image expects it (world-readable, so the
# container's user can read it). The image itself stays as built.
mkdir -p "$context/run/secrets"
chmod 755 "$context/run" "$context/run/secrets"
printf 'pepper-id=smoke\npepper=%s\nqsk=%s\n' "$(head -c 32 /dev/urandom | base64)" "$(head -c 32 /dev/urandom | base64)" \
    >"$context/run/secrets/vitalstream-keys"
chmod 644 "$context/run/secrets/vitalstream-keys"
# A read-only container refuses docker cp, and the read-only flag is part of the run, not of the image.
docker create --name "$name-keyed" "$image" >/dev/null
tar -C "$context" -cf - run | docker cp - "$name-keyed:/"
docker commit "$name-keyed" "$keyed" >/dev/null
docker rm -f "$name-keyed" >/dev/null

state() {
    docker container inspect --format "{{.State.$1}}" "$name"
}

# Runs the given image with the options and expects it to refuse to start, naming the setting in its last words.
expect_refusal() {
    local reason="$1" setting="$2" with_image="$3"
    shift 3
    docker run -d --name "$name" -e "ConnectionStrings__VitalStream=$database" "$@" "$with_image" >/dev/null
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

expect_refusal "without a public origin" "PublicOrigin" "$keyed" --ulimit memlock=-1
expect_refusal "without the instance key file" "VitalStream:Keys:File" "$image" \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test --ulimit memlock=-1
expect_refusal "without lockable memory" "memlock" "$keyed" \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test --ulimit memlock=0

# The migrate command exits by itself, with an error when there is no database. It needs no other setting.
if migration="$(docker run --rm --read-only --tmpfs /tmp --cap-drop ALL -e "ConnectionStrings__VitalStream=$database" \
    "$image" migrate 2>&1)"; then
    fail "migrate succeeded without a database"
fi
grep -q 'MigrateCommand' <<<"$migration" || fail "migrate did not run: $migration"

# Requests from another container on the default bridge network, which reach this one by its address.
bridge="$(docker network inspect bridge --format '{{(index .IPAM.Config 0).Subnet}}')"
# The data volume is writable, as in a deployment (setup token, data protection keys); the rest stays read-only.
docker run -d --name "$name" \
    --read-only --cap-drop ALL --security-opt no-new-privileges --ulimit memlock=-1 \
    --mount "type=volume,source=$name-state,target=/var/lib/vitalstream" \
    -e VitalStream__Hosting__PublicOrigin=https://vitalstream.test \
    -e "ConnectionStrings__VitalStream=$database" \
    -e "VitalStream__Hosting__TrustedProxies__0=$bridge" \
    "$keyed" >/dev/null

address="$(docker container inspect --format '{{.NetworkSettings.Networks.bridge.IPAddress}}' "$name")"
[[ -n "$address" ]] || fail "the container has no address on the default bridge network"
base="http://$address:8080"
internal="http://$address:8081"

curl_in_container() {
    docker run --rm "$curl_image" "$@"
}

for _ in $(seq 1 30); do
    curl_in_container --silent --fail --max-time 3 "$base/alive" >/dev/null && break
    sleep 1
done

status() {
    curl_in_container --silent --max-time 5 --output /dev/null --write-out '%{http_code}' "$@"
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
# The application user must be able to read the static web files (a strict umask at build time once broke them).
[[ "$(as_host -H 'X-Forwarded-Proto: https' "$base/css/base.css")" == 200 ]] || fail "a static web file is not served"

echo "smoke test passed"
