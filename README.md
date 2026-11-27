# VitalStream

A self-hostable open-source application that collects Apple HealthKit data and provides it via a secure REST API.

**Status:** early. The web host has its security baseline and health endpoints only. It does not collect, store or
serve any health data yet.

## Layout

| Path | Purpose (mostly still empty) |
| --- | --- |
| `src/VitalStream.Contracts` | Wire types shared with API clients |
| `src/VitalStream.Crypto` | Encryption suite, no I/O |
| `src/VitalStream.Core` | Entities, database access, services |
| `src/VitalStream.Authentication` | Sign-in, sessions and API credentials |
| `src/VitalStream.Web` | Web host |
| `test/` | xunit tests |
| `src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json` | Sample type to key group map, the single source of truth for server and iOS |
| `test/vectors` | Test vectors shared with other implementations: VS1 encodings and the RFC 9180 suite vector |

## Build and test

You need a .NET `10.0.1xx` SDK (see `global.json`).

```bash
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release --no-build
```

Run the host locally (macOS uses port 5000 for AirPlay, so pick another one). Without
`ASPNETCORE_ENVIRONMENT=Development` it insists on the production settings below.

```bash
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/VitalStream.Web --urls http://localhost:5080
curl http://localhost:5080/health
```

## Configuration

Set these as environment variables, with `__` in place of `:` (`VitalStream__Hosting__PublicOrigin`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `VitalStream:Hosting:PublicOrigin` | none, required | The URL users open, such as `https://health.example.org`. Must be https and have no path. In Development it is optional, but state-changing requests are refused without it |
| `VitalStream:Hosting:TrustedProxies:0`, `:1`, … | none | IP addresses or CIDR ranges of the reverse proxies that terminate TLS. Their `X-Forwarded-Proto` and `X-Forwarded-For` are believed, nobody else's |
| `VitalStream:SignUp:PublicEnabled` | `false` | Open sign-up for people the owner did not invite. Nothing reads it yet |

Outside Development the host does not start without a public origin, or when it listens on plain HTTP and no trusted
proxy is set. It answers plain HTTP requests with 403, except for the health endpoints. List only your proxy's own
addresses: anything in a trusted range can claim that a request arrived over TLS.

| Endpoint | Meaning |
| --- | --- |
| `/alive` | The process answers. Use it for liveness probes |
| `/health` | All health checks pass. Use it for readiness probes and uptime monitoring |
| `/healthz` | Same as `/health` |

## Security rules for new code

* **Logs:** only the template and a few listed fields are written; see `Logging/AllowedLogFields.cs`. Exception
  messages, scopes and all other values are dropped. Keep templates constant (the build enforces it) and never add a
  field that can hold health data, a secret or client-chosen text.
* **Canary:** `LogCanaryTests` plants a marker and fails if it shows up in a log or a response. Add every
  new way of getting data in to it.
* **Content-Security-Policy:** no `unsafe-*` and no foreign sources. A Blazor UI therefore needs a reconnect dialog
  with its own stylesheet (the .NET 10 template's `ReconnectModal`), no inline import map without a nonce, and
  `frame-ancestors` set to `'none'` on its render mode.
* **Origin check:** state changes and WebSocket handshakes need the instance's own `Origin`. Endpoints for
  non-browser clients with bearer tokens will need an explicit exemption, and must then ignore cookies.

## Conventions

* Style rules live in `.editorconfig` and `.stylecop.json`. They run during the build, and every warning is an error.
* Every C# file starts with the license header from `.editorconfig`.
* Package versions are pinned in `Directory.Packages.props`. After changing them, run `dotnet restore --force-evaluate`
  and commit the updated `packages.lock.json` files.

## CI

The `Main` workflow restores, builds and tests every pull request and every push to `main`, with the version taken
from [GitVersion](https://gitversion.net/). The `CodeQL` workflow scans the C# code once the repository is public.
For a private repository with GitHub code security, set the repository variable `CODEQL_ENABLED` to `true`.

## License

[MIT](LICENSE)
