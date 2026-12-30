# Hosting a server

For people who run a VitalStream server: what it needs, a complete Docker Compose example, and the reference for the
container, the instance keys and the database.

| You need | Why |
| --- | --- |
| A host name with HTTPS and a certificate the phone trusts | Passkeys and the iOS app work over HTTPS only. Passkeys are bound to the host name, so choose it before you claim the server. Use a name of its own: the server's HSTS header covers every host below it |
| PostgreSQL 17 | Accounts, sealed records and their times and types. The example below brings one |
| An [instance key file](#instance-keys) | The root of the server's keyed hashes and signatures. You make it once and keep an offline copy |
| A [data volume](#the-data-volume) | Files that must not be in the database or its backups |

All settings are in [configuration](configuration.md).

## Docker Compose

The example runs PostgreSQL, applies the migrations, starts the server and puts [Caddy](https://caddyserver.com) in
front of it, which gets a certificate by itself. For that, the host name must point to this machine, and ports 80 and
443 must be reachable from the internet. If they are not, see [On a tailnet](#on-a-tailnet) or
[Your own reverse proxy](#your-own-reverse-proxy). It needs Docker Compose 2.23.1 or later.

**1.** Make a folder and save this in it as `compose.yaml`:

```yaml
name: vitalstream

x-server: &server
  image: ghcr.io/zannagh/vitalstream:${VITALSTREAM_VERSION:?}
  read_only: true
  tmpfs: [/tmp]
  cap_drop: [ALL]
  security_opt: ["no-new-privileges:true"]

services:
  db:
    image: postgres:17
    restart: unless-stopped
    environment:
      POSTGRES_DB: vitalstream
      POSTGRES_PASSWORD: ${DB_ADMIN_PASSWORD:?}
      APP_PASSWORD: ${DB_APP_PASSWORD:?}
    configs:
      - source: app-role
        target: /docker-entrypoint-initdb.d/app-role.sql
    volumes:
      - db:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD", "pg_isready", "-h", "127.0.0.1", "-U", "postgres", "-d", "vitalstream"]
      interval: 5s
      timeout: 5s
      retries: 20

  # Runs once at every "up" and exits. It may change the schema; the server below may not.
  migrate:
    <<: *server
    command: ["migrate"]
    environment:
      ConnectionStrings__VitalStream: "Host=db;Database=vitalstream;Username=postgres;Password=${DB_ADMIN_PASSWORD:?}"
    depends_on:
      db: {condition: service_healthy}

  vitalstream:
    <<: *server
    restart: unless-stopped
    environment:
      ConnectionStrings__VitalStream: "Host=db;Database=vitalstream;Username=vitalstream;Password=${DB_APP_PASSWORD:?}"
      VitalStream__Hosting__PublicOrigin: https://${VITALSTREAM_HOST:?}
      # The network below: Caddy, or a proxy on this machine.
      VitalStream__Hosting__TrustedProxies__0: 172.30.99.0/24
    ulimits:
      memlock: -1
      core: 0
    volumes:
      - data:/var/lib/vitalstream
      - ./vitalstream-keys:/run/secrets/vitalstream-keys:ro
    depends_on:
      migrate: {condition: service_completed_successfully}

  caddy:
    image: caddy:2
    restart: unless-stopped
    command: caddy reverse-proxy --from ${VITALSTREAM_HOST:?} --to vitalstream:8080
    ports: ["80:80", "443:443"]
    volumes:
      - caddy:/data
    depends_on: [vitalstream]

configs:
  # The server's own database role: it reads and writes rows, and owns nothing. PostgreSQL runs this once, on an empty
  # volume.
  app-role:
    content: |
      \getenv app_password APP_PASSWORD
      CREATE ROLE vitalstream LOGIN PASSWORD :'app_password';
      ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO vitalstream;
      ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE ON SEQUENCES TO vitalstream;

networks:
  default:
    ipam:
      config:
        - subnet: 172.30.99.0/24

volumes:
  db:
  data:
  caddy:
```

**2.** In the same folder, make the settings file and the instance key file. Put in your own host name, and the newest
version from the [published images](https://github.com/zannagh/VitalStream/pkgs/container/vitalstream).
Run this once: new passwords do not fit a database that exists.

```bash
VITALSTREAM_HOST=health.example.org
VITALSTREAM_VERSION=0.1.26

(umask 077
printf '%s\n' "VITALSTREAM_HOST=$VITALSTREAM_HOST" "VITALSTREAM_VERSION=$VITALSTREAM_VERSION" \
  "DB_ADMIN_PASSWORD=$(openssl rand -hex 24)" "DB_APP_PASSWORD=$(openssl rand -hex 24)" > .env
printf 'pepper-id=1\npepper=%s\nqsk=%s\n' "$(openssl rand -base64 32)" "$(openssl rand -base64 32)" > vitalstream-keys)
```

Copy `vitalstream-keys` to a safe place off this machine now ([why](#instance-keys)). Then give the file to the
image's user, who alone may read it:

```bash
docker run --rm -v "$PWD:/work" postgres:17 chown 1654:1654 /work/vitalstream-keys
```

**3.** Start it and look at the result:

```bash
docker compose up -d
docker compose ps -a
docker compose exec caddy wget -qO- http://vitalstream:8081/health
```

`migrate` must show `Exited (0)`, and the last command answers `Healthy`. If something fails,
`docker compose logs migrate vitalstream` names the setting.

**4.** Claim the server. It writes a single-use setup token into its data volume; whoever has it becomes the owner.
It is there a few seconds after the start; without a database the server writes none. Print it:

```bash
docker run --rm -v vitalstream_data:/data:ro postgres:17 cat /data/setup-token
```

Open `https://<your host name>/signin`, choose **Claim a new server**, enter the token and your name, and create a
passkey. The token is valid for 24 hours; after that, print the new one.

**Version 0.1.26 and older:** claim the server before you restart or upgrade it. These versions take the second start of
a server that nobody has claimed for a lost data volume and stop, with "the manifest anchor file is missing" in the log.
Version 0.1.27 and later can be restarted before the claim, but cannot repair a server that an older version started:
it looks the same as one that lost the file. If it stops **and nobody has claimed it yet**, there is nothing to lose:
`docker compose down -v` deletes the empty database and volume, and `docker compose up -d` starts afresh. Never do that
on a server with accounts.

**5.** The page now asks for your consent and shows a QR code for the
[iPhone app](../README.md#2-connect-the-iphone). Others join by [invite](#accounts-on-your-own-server).

To try it on your own computer first, use `VITALSTREAM_HOST=vitalstream.localhost`: Caddy then makes a certificate of
its own, which the browser warns about. A phone cannot connect to that.

### Your own reverse proxy

Remove the `caddy` service and its volume, and publish the server on this machine only, by adding this to
`vitalstream`:

```yaml
    ports: ["127.0.0.1:8080:8080"]
```

Point your proxy at `http://127.0.0.1:8080`. It terminates TLS, must pass the original `Host` on and set
`X-Forwarded-Proto` and `X-Forwarded-For`. The server usually sees its connections come from the Docker network's
gateway, which the example already trusts. For a proxy elsewhere, put its address into
`VitalStream__Hosting__TrustedProxies__0`. Never publish port 8081.

### Upgrades and backups

Back up three things, each apart from the others: the database, the data volume and the key file. Read the
[restore and upgrade runbook](restore.md) first: it says why the database and the volume must not be restored together
blindly, and what an upgrade ends. To upgrade, stop the server, take the backups, set the new `VITALSTREAM_VERSION` in
`.env` and start again:

```bash
docker compose stop vitalstream
docker compose exec -T db pg_dump -U postgres -Fc vitalstream > vitalstream-db.dump
docker run --rm -v vitalstream_data:/data:ro postgres:17 tar -C /data -c . > vitalstream-data.tar
docker compose up -d
```

`migrate` runs again before the new server starts. If it fails, the server does not start.

## On a tailnet

The server needs HTTPS with a certificate the phone trusts, even when only your own devices reach it: passkeys need a
secure context and a host name (not an IP address) as relying party, and the iOS app connects over HTTPS only. Plain
`http://100.x.y.z:port` therefore cannot work. On a [Tailscale](https://tailscale.com) tailnet with MagicDNS and HTTPS
certificates turned on, either:

- run `tailscale serve --bg --https=443 http://127.0.0.1:8080` on the host, which serves the container at
  `https://<machine>.<tailnet>.ts.net` with a valid certificate (another `--https` port works too), or
- fetch a certificate with `tailscale cert <machine>.<tailnet>.ts.net` and terminate TLS in your own reverse proxy.

Either way the proxy terminates TLS: set `VitalStream__Hosting__PublicOrigin` to that `https://…ts.net` address (with
its port, if not 443) and `VitalStream__Hosting__TrustedProxies__0` to the address the server sees the proxy's
connections come from (for a container, usually the Docker network's gateway, see [the container](#the-container)). The
phone needs the Tailscale app connected. In the VitalStream app, choose "Use my own server" and type the host name, or
`host:port` for another port.

## Accounts on your own server

You claim a new server first (see [sign-in](accounts.md#claiming-a-new-instance)): the setup token makes the owner
account. After that, a self-hosted server is invite-only. The owner makes an invite code on the sessions page, and a new
person enters it on `/signin` when creating their passkey. Without a code the page says the server is invite-only and
points to this repository. Public sign-up, for people you did not invite, is a flag (`VitalStream:SignUp:PublicEnabled`,
off by default, with limits per client and per hour). The app reads which of the two a server uses from `GET
/auth/instance`.

The new person then finishes setup by scanning a QR from the web page with the app, and the phone makes their keys;
there is no passphrase. An account that does not finish within 7 days is deleted, and its invite stays used, so make a
new one. For reaching the server from a phone, see [On a tailnet](#on-a-tailnet).

## Kubernetes

The Helm chart is in [`deploy/chart`](../deploy/chart/README.md). Publishing a release `vX.Y.Z` pushes the image
`ghcr.io/zannagh/vitalstream:X.Y.Z` and the chart `oci://ghcr.io/zannagh/charts/vitalstream` of the same version, which
pins that image by digest. Before restoring or upgrading, read the [restore and upgrade runbook](restore.md).

## The container

Without Compose, build the image and run it against a database you have, after its `migrate` command has run
([Database](#database)):

```bash
docker build -f docker/Dockerfile -t vitalstream .
docker run --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges --ulimit memlock=-1 \
  -v vitalstream-data:/var/lib/vitalstream -v "$PWD/vitalstream-keys:/run/secrets/vitalstream-keys:ro" \
  -e ConnectionStrings__VitalStream="Host=db.example.org;Username=vitalstream;Password=..." \
  -e VitalStream__Hosting__PublicOrigin=https://health.example.org \
  -e VitalStream__Hosting__TrustedProxies__0=172.18.0.2 \
  -p 127.0.0.1:8080:8080 vitalstream
```

Replace the example values, and pass the connection string from a secret rather than typing it on a command line. The
named volume holds the setup token until the instance is claimed.
The proxy address is the one the container sees connections come from, which for a proxy
on the Docker host is usually the network's gateway.

The image runs as a non-root user, contains no shell and no secrets, and switches off .NET diagnostics and crash
dumps. It listens on 8080 (public) and 8081 (health), and declares only 8080; never publish 8081. It has no
`HEALTHCHECK`: let your platform probe `/alive` and `/health` on 8081. Also give the container no swap and no core
dumps where your platform allows it.

## Instance keys

Every instance has a **pepper** (256 bits, the root of the server's keyed hashes, row tags and seals) and a
**queue-signing key** (an Ed25519 seed; phones pin its public half). Both live in one file outside the database and its
backups, so a stolen database or backup alone cannot be used to make rows that pass those checks. Create it once, before
the first start:

```bash
(umask 077; printf 'pepper-id=1\npepper=%s\nqsk=%s\n' "$(head -c 32 /dev/urandom | base64)" "$(head -c 32 /dev/urandom | base64)" > vitalstream-keys)
sudo chown 1654 vitalstream-keys   # the image's user (APP_UID); Kubernetes: defaultMode 0440 and fsGroup 1654
```

Mount it read-only at `VitalStream:Keys:File` (a Kubernetes or Docker secret, or a config volume that is not backed
up), readable by the service user only, and keep an offline copy: without the pepper, sessions, unused codes and device
and API credentials are void. Without the file, or with a malformed one, the host does not start. It logs a warning when
the file can be read by its group or others, or lies on the data volume (the setup token's directory). The `pepper-id`
line names the pepper and is not secret. In the process, the pepper and the queue-signing key are held in libsodium
memory.

That memory is locked against swapping. The host checks at start that it may lock memory (4 MiB) and refuses to start
otherwise (raise the container's memlock limit, for example `--ulimit memlock=-1`, or set
`VitalStream:Keys:AllowUnlockedMemory`). Locks beyond the limit fail silently, so prefer an unlimited memlock limit. It
also switches core dumps off for itself and, on Linux, marks itself not dumpable, so other processes of the same user
cannot attach to it or read its memory. Request bodies pass through the managed heap, which is not locked; run without
swap.

## The data volume

`/var/lib/vitalstream` holds what must stay outside the database and its backups, so that the server notices a database
that was changed or put back. It must be writable, persistent and used by one server only.

| File or directory | Holds |
| --- | --- |
| `manifest-anchors.json` | The newest signed key manifest of each account, resets, deletions and revocations ([manifest anchor](devices.md#manifest-anchor)) |
| `device-grants.json` | Which phones, with which key, the server may seal to ([device grants](devices.md#device-grants)) |
| `write-grants.json` | Which API credentials may queue writes ([write queue](api-reference.md#write-queue)) |
| `data-protection/` | The data protection directory: the host's key ring for antiforgery tokens, encrypted under a key derived from the pepper. Losing it only makes open forms load again |
| `setup-token` | The setup token, until the server is claimed |
| `apple-*` | Key ring, refresh tokens and notification hashes of [Sign in with Apple](apple-sign-in.md), if it is on |

What to do when the volume is lost: [runbook](restore.md#lost-files-volume).

## Database

`VitalStream.Core` uses an external PostgreSQL server. `AddVitalStreamData` reads the connection string from
`ConnectionStrings:VitalStream` (environment variable `ConnectionStrings__VitalStream`, for example from an existing
Kubernetes secret). There is no default; the web host does not start without it. The host switches GSS/Kerberos
encryption off (`GSS Encryption Mode=Disable`), so Npgsql does not try to load `libgssapi_krb5`, which the image does
not carry; set `GSS Encryption Mode` in the connection string to choose otherwise.

Migrations are not applied at startup, so that the app can run with a database role that cannot change the schema. Apply
them with the image's `migrate` command (`docker run … <image> migrate`, or `dotnet VitalStream.Web.dll migrate`): it
needs only `ConnectionStrings__VitalStream`, of a role that may change the schema, and exits with a non-zero code when
it fails. The [Helm chart](../deploy/chart/README.md) runs it before every sync; [restoring](restore.md) has its own
runbook.

The migrations create the `btree_gist` extension (shipped with PostgreSQL, and trusted, so the role that applies
migrations needs `CREATE` on the database, not superuser). Managed hosts may allow only listed extensions: on Azure
Database for PostgreSQL add `btree_gist` to the server parameter `azure.extensions` first; check your provider's list
otherwise.

The `ApiReadIndexes` migration builds two indexes on `samples` with a plain `CREATE INDEX`, and `ContextTombstoneIndex`
one more (the deleted rows by user, group and change, for feeds without stored context rows); that blocks writes to the
table until it is done: uploads and deletes wait for it (or time out), reads go on. The time grows with the number
of samples, so on a large database apply it at a quiet time.

The server's own database role needs `SELECT`, `INSERT`, `UPDATE` and `DELETE` on the tables and only `USAGE` on the
`samples_change_seq` sequence. It must not own them or be a superuser: it then cannot disable the triggers or reset the
sequence.

Payloads and key material are stored as opaque bytes. Types, times and counts are stored in plaintext.
