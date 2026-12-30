# Configuration

For people who run a server: every setting, what the host refuses, and its health endpoints. [Hosting](hosting.md) shows
where they go.

## Settings

Set these as environment variables, with `__` in place of `:` (`VitalStream__Hosting__PublicOrigin`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `VitalStream:Hosting:PublicOrigin` | none, required | The URL users open, such as `https://health.example.org`. Must be https and have no path. Requests for any other host name are refused. In Development it is optional and must be http; without it, state-changing requests are refused |
| `VitalStream:Hosting:TrustedProxies:0`, `:1`, … | none | The IP addresses of the reverse proxies that terminate TLS. Their `X-Forwarded-Proto` and `X-Forwarded-For` are believed, nobody else's. If an address is not stable, a private CIDR range of at most /16 (IPv4) or /48 (IPv6) is accepted |
| `VitalStream:Hosting:HealthPort` | `8081` | The only port on which `/health` exists. The host must also listen on it. Never publish it |
| `VitalStream:Hosting:MaxConcurrentConnections` | `256` | Open connections on each public listener, WebSockets included. The health port has no limit |
| `VitalStream:Hosting:MaxConcurrentUpgradedConnections` | `64` | Open WebSocket connections |
| `VitalStream:Hosting:Replicas` | `1` | How many copies of the host run. Only 1 is supported, because rate limits and sign-in state live in the process; any other value stops the start. A deployment should pass its replica count here |
| `ConnectionStrings:VitalStream` | none, required | The PostgreSQL database (see [Database](hosting.md#database)) |
| `VitalStream:Setup:TokenFile` | `/var/lib/vitalstream/setup-token` | Where an unclaimed instance writes its setup token (see [sign-in](accounts.md#claiming-a-new-instance)). Put it on a volume only the operator can read |
| `VitalStream:Keys:File` | `/run/secrets/vitalstream-keys` | The instance key file (see [instance keys](hosting.md#instance-keys)). Without it the host does not start |
| `VitalStream:Keys:AnchorFile` | `/var/lib/vitalstream/manifest-anchors.json` | Where each account's newest signed manifest is anchored (see [manifest anchor](devices.md#manifest-anchor)). Writable, outside the database and its backups |
| `VitalStream:Keys:DeviceGrantFile` | `/var/lib/vitalstream/device-grants.json` | Which phones, with which key, the server may seal to (see [device grants](devices.md#device-grants)). Writable, outside the database and its backups |
| `VitalStream:Keys:WriteGrantFile` | `/var/lib/vitalstream/write-grants.json` | Which API credentials may queue writes (see [write queue](api-reference.md#write-queue)). Writable, outside the database and its backups |
| `VitalStream:Keys:DataProtectionDirectory` | `/var/lib/vitalstream/data-protection` | The host's data protection key ring (antiforgery tokens), so a restart does not invalidate open forms. Writable, persistent, outside the database and its backups; each key is encrypted with a key derived from the instance pepper. The host does not start if it cannot create and write to it |
| `VitalStream:Keys:RefuseStartWithoutAnchorFile` | `true` | Stop when the anchor file is missing although accounts exist (checked in the background at start). Set to `false` only to start anyway after checking (see [manifest anchor](devices.md#manifest-anchor)): resets, recoveries and pairing then stay refused |
| `VitalStream:Keys:RetagSignInRows` | `false` | Allow tagging existing passkeys and Apple links on an instance with accounts whose anchor file was missing at start or is marked lost (see [passkeys](accounts.md#passkeys)). Set only after checking those rows |
| `VitalStream:Keys:AllowUnlockedMemory` | `false` | Start even though memory cannot be locked, so key material could be swapped out |
| `VitalStream:Apple:Enabled` | `false` | Offer Sign in with Apple (see [Sign in with Apple](apple-sign-in.md)). Off, its endpoints do not exist and its secrets are not needed |
| `VitalStream:Apple:AppBundleId` | `me.zannagh.vitalstream` | The iOS app's bundle id: the audience of identity tokens the app sends |
| `VitalStream:Apple:KeyRingDirectory` | `/var/lib/vitalstream/apple-keyring` | The key ring that seals Apple sign-in state. Writable, persistent, outside the database and its backups |
| `APPLE_SIGNIN_PRIVATE_KEY`, `APPLE_SIGNIN_KEY_ID`, `APPLE_SIGNIN_TEAM_ID`, `APPLE_SIGNIN_SERVICES_ID` | none | The Sign in with Apple key (PEM of the .p8), its key id, the team id and the Services ID, as environment variables. Required when Apple is enabled |
| `VitalStream:Apns:Enabled` | `false` | Send phones a silent hint when a write is queued for them (see [push hint](api-reference.md#push-hint-optional)). Off, phones poll and the push-token paths do not exist |
| `VitalStream:Apns:UseSandbox` | `false` | Send hints through Apple's development gateway |
| `APNS_PRIVATE_KEY`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_TOPIC` | none | The APNs token key (PEM of the .p8), its key id, the team id and the app's bundle id. Read from the process environment only, never from configuration files or other providers. Required when APNs is enabled |
| `VitalStream:Map:TileUrl` | none (off) | Background tiles of the location map, loaded by the viewer's browser; that host learns which areas are viewed. `https://tile.openstreetmap.org/{z}/{x}/{y}.png` turns on OpenStreetMap's. See [context data](context-data.md#the-map) |
| `VitalStream:Map:Attribution` | none | The map's credit; required for a tile host other than OpenStreetMap's |
| `VitalStream:SignUp:PublicEnabled` | `false` | Open sign-up for people the owner did not invite (see [new accounts](accounts.md#new-accounts)) |
| `VitalStream:PhoneSetup:AppLink` | none | Where the setup page sends the owner to get the app (https only) |
| `VitalStream:Consent:OperatorName`, `:OperatorContact` | none | Who runs this server and how to reach them, as the consent text names them. Without them it says "the operator of this server" (see [privacy](privacy.md)) |
| `VitalStream:Consent:PrivacyPolicyUrl` | none | A link to the operator's own privacy policy, shown under the consent text (https only) |
| `VitalStream:Telemetry:OtlpEndpoint` | none (no export) | OTLP/gRPC collector for traces and metrics. Use only one you run yourself |
| `VitalStream:Telemetry:OtlpEndpointIsInCluster` | `false` | The collector address must be https unless this says it is reached inside the cluster or on the same host |
| `VitalStream:Telemetry:TraceSampleRatio` | `1` | Share of requests that are traced, from 0 to 1 |

More settings: [webhooks](webhooks.md#settings-for-the-operator) and [upload budgets](devices.md#upload-budgets).

## HTTPS and the proxy

Outside Development the host does not start without a public origin, or when it listens on plain HTTP and no trusted
proxy is set. It answers plain HTTP requests with 403, and requests whose `Host` is not that of the public origin with
400, except for the health endpoints. Your proxy must therefore pass the original `Host` on. List your proxy's own IP
addresses: anything a trusted entry covers can claim that a request arrived over TLS. `TRACE` gets 405. Incoming
trace and baggage headers are ignored. HTTPS responses carry HSTS with `includeSubDomains`, so every host below the
public host name must serve HTTPS too.

## Health endpoints

| Endpoint | Meaning |
| --- | --- |
| `/alive` | The process answers. Public. Use it for outside uptime monitoring, and on the health port for liveness probes |
| `/health` | The host is up; the database is not checked. Health port only. Use it for readiness probes |
| `/healthz` | Same as `/health` |

For example, listen on both ports with `ASPNETCORE_HTTP_PORTS="8080;8081"` and publish only 8080. Point every probe at
the health port: when the public port is full, a probe sent there fails and a healthy container gets restarted.
