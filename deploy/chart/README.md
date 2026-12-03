# VitalStream chart

Published as `oci://ghcr.io/zannagh/charts/vitalstream` when a release `vX.Y.Z` is published: chart version = app
version, with the release's image pinned by digest in `image.digest`. Do not override `image.*` in your values.

## Publishing

Only pushing a tag `vX.Y.Z` runs the publish job; `X.Y.Z` becomes the chart version, the `appVersion` and the image tag.
A tag with a suffix (`v1.2.0-rc1`), a push to `main`, a manual run and a pull request publish nothing. The job follows
the tag push, not the GitHub release, because release-triggered runs never get the self-hosted runners: creating the
release in the GitHub UI or with `gh release create` pushes the tag and publishes.

## What you provide

The chart creates no Secret, database or volume. All of these must exist **before the first sync**, because the
migration runs before everything else (`PreSync`): do not create them in the same sync phase as this chart.

| What | Value | Contents |
| --- | --- | --- |
| PostgreSQL 17 | | A database. The migrating role needs `CREATE` on it (`btree_gist`, see the app README, Database) |
| Connection string secret | `database.connectionStringSecret.name`, `.key` | An Npgsql connection string, **not** a `postgresql://` URI (so not CloudNativePG's `uri` key as it is) |
| Migration secret (optional) | `migration.connectionStringSecret.name`, `.key` | The same, for the schema owner. Without it the app uses one role for both |
| Instance key secret | `keys.secretName`, `keys.secretKey` | The key file (app README, Instance keys). Keep an offline copy |
| Files volume | `files.existingClaim` | A `ReadWriteOnce` claim, backed up apart from the database (see [restore](../../docs/restore.md)) |
| Apple secret, if `apple.enabled` | `apple.secretName` | `APPLE_SIGNIN_PRIVATE_KEY`, `APPLE_SIGNIN_KEY_ID`, `APPLE_SIGNIN_TEAM_ID`, `APPLE_SIGNIN_SERVICES_ID` |
| APNs secret, if `apns.enabled` | `apns.secretName` | `APNS_PRIVATE_KEY`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_TOPIC` |
| TLS secret, if `ingress.enabled` | `ingress.tlsSecretName` | The certificate of `ingress.host` |

The Apple and APNs secrets are loaded whole (`envFrom`): put nothing else in them.

If you use a separate app role, you must also give it its grants (app README, Database); neither the chart nor the
migrations do.

## Required values

* `publicOrigin`: https, no path. Choose it before claiming: passkeys are bound to its host name.
* `trustedProxies`: the host does not start behind an ingress without one. For a pod network, a private CIDR of at most
  /16. Anything it covers can claim that a request arrived over TLS.
* `database.connectionStringSecret.name`, `keys.secretName`, `files.existingClaim`.
* For access from outside: `ingress.enabled`, `className`, `host`, `tlsSecretName`, `annotations`. `ingress.host`
  must be the host of `publicOrigin`, and the proxy must pass `Host` on.

`map.tileUrl` is empty by default: the location map has no background and no browser asks another host for anything.
`https://tile.openstreetmap.org/{z}/{x}/{y}.png` turns OpenStreetMap's tiles on (set it in a values file); another
host also needs `map.attribution`. What the tile host learns: [context data](../../docs/context-data.md#the-map).

Flags: `apple.enabled`, `apns.enabled`, `apns.useSandbox`. `nodeSelector`, `tolerations`, `resources`,
`podSecurityContext` and `securityContext` can be set; see `values.yaml`.

## Data protection keys

The host keeps its data protection key ring (antiforgery tokens) in `data-protection/` on the files volume, encrypted
with a key derived from the instance keys in `keys.secretName`. No new setting or secret is needed: the chart's mount
at `/var/lib/vitalstream` already covers the default `VitalStream:Keys:DataProtectionDirectory`. Without a writable
files volume the host refuses to start, naming that setting. Open forms survive a restart. Back the directory up
with the files volume; losing it only invalidates tokens that are open at that moment.

## One replica

`replicas` is 0 or 1. The anchor, grant and Apple files live on one volume, and rate limits and sign-in state live in
the process. The strategy is `Recreate`, so every upgrade has a short outage.

## Migrations

The app never migrates at startup. The Job `<release>-migrate` runs the same image with the argument `migrate`
(`dotnet VitalStream.Web.dll migrate`, EF Core `MigrateAsync`) as an Argo CD `PreSync` hook (`pre-install` and
`pre-upgrade` for plain Helm). It needs only the connection string. If it fails, the sync stops and the running version
stays. Its log names the pending migrations and, on failure, exception types without messages; the database server's
log has the reason. The Job is kept until the next sync. A line about `libgssapi_krb5.so.2` is harmless: the database
driver probes for Kerberos, which the image does not carry.

The old pod still runs while the Job migrates. For a release whose migration the old version cannot live with, set
`replicas: 0` in a sync of its own first. Back up the database and the files volume before an upgrade, and read the
[runbook](../../docs/restore.md), including what an upgrade ends or voids.

## Security

All containers run as user 1654 with a read-only root filesystem, no capabilities, no privilege escalation and no
Kubernetes API token. `/tmp` is in memory. Only port 8080 is in the Service; 8081 (health) serves the probes. The chart
adds no NetworkPolicy: restrict access to both ports in the cluster if other workloads share it.

**Key file.** The secret is mounted read-only with `defaultMode: 0440` at
`/run/vitalstream/keys/vitalstream-keys` (`VitalStream__Keys__File`). The file belongs to root and to the pod's
`fsGroup` (1654, the app's group), and the app, running as user 1654, reads it through that group. The app does not warn
about this: group read is accepted when the file's group is one of the process's own groups and the file is neither
readable nor writable by others and not writable by the group. It warns otherwise (a different group, world access,
group write). Keep `fsGroup` equal to the app's group if you change `podSecurityContext`.

**Data protection keys.** The host keeps its data protection keys (antiforgery tokens) in memory, on purpose: nothing
protected by them has to survive a restart, so there is no key volume. ASP.NET Core's warning about unpersisted keys is
expected; a form left open across a restart has to be loaded again.

**Node.** The app locks key memory (at least 4 MiB, plus about 44 to 176 KiB per unlocked session) and refuses to start
otherwise. Kubernetes cannot set `ulimit memlock` per pod, so the node's container runtime must allow it. Setting
`env.VitalStream__Keys__AllowUnlockedMemory: "true"` starts anyway, and keys can then be swapped out. Run nodes without
swap and without core dump collection.

## Tests

`deploy/chart/tests/chart-test.sh` (helm, yq, kubeconform) with the synthetic values in `ci/`.
