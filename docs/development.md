# Development

For people who change the code: layout, build and test, and the rules new code has to keep. The iPhone app has [its own
page](../ios/README.md).

## Layout

| Path | Purpose |
| --- | --- |
| `src/VitalStream.Contracts` | Wire types shared with API clients |
| `src/VitalStream.Crypto` | Encryption suite, no I/O |
| `src/VitalStream.Core` | Entities, database access, services |
| `src/VitalStream.Authentication` | Sign-in, sessions and API credentials |
| `src/VitalStream.Web` | Web host |
| `test/` | xunit tests |
| `src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json` | Sample type to key group map, the single source of truth for server and iOS |
| `web/` | TypeScript of the browser reader |
| `ios/` | The [iPhone app](../ios/README.md) and its Swift package |
| `clients/` | API clients for .NET and TypeScript |
| `docker/`, `deploy/chart` | Container image and [Helm chart](../deploy/chart/README.md) |
| `test/vectors` | Test vectors shared with other implementations: VS1 encodings, data keys, sample payloads, key wraps, key manifests and the RFC 9180 suite vector |

## Build and test

You need a .NET `10.0.1xx` SDK (see `global.json`).

```bash
dotnet restore --locked-mode
dotnet build -c Release
dotnet test -c Release --no-build
```

### Postgres tests

Tests that need a database are skipped, with the reason, unless `VITALSTREAM_TEST_PG` holds the connection string of a
PostgreSQL 17 server whose user may create databases and roles (a superuser, as in the container below). They only
create and drop databases and roles named `vitalstream_test_*`. A throwaway server that accepts local connections
without a password:

```bash
docker run -d --rm --name vitalstream-testpg -e POSTGRES_HOST_AUTH_METHOD=trust -p 127.0.0.1:55432:5432 postgres:17
VITALSTREAM_TEST_PG="Host=127.0.0.1;Port=55432;Username=postgres" dotnet test -c Release
docker stop vitalstream-testpg
```

## Run

Run the host locally (macOS uses port 5000 for AirPlay, so pick another one). Without
`ASPNETCORE_ENVIRONMENT=Development` it insists on the production [settings](configuration.md).

```bash
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/VitalStream.Web --urls http://localhost:5080
curl http://localhost:5080/alive
```

In Development, which serves plain HTTP, the antiforgery cookie has no `__Host-` prefix and is not marked Secure. To
sign in there, set `VitalStream__Hosting__PublicOrigin` to the address you open, such as `http://localhost:5080`.

## Database

To add a migration after changing the model, with the `dotnet-ef` tool:

```bash
dotnet ef migrations add <Name> --project src/VitalStream.Core --output-dir Migrations
```

A later migration that adds an index to `samples` should build it with `CREATE INDEX CONCURRENTLY`, so that uploads go
on meanwhile. PostgreSQL does not allow that inside a transaction: run it with
`migrationBuilder.Sql(…, suppressTransaction: true)` in a migration that holds nothing else. A build that fails or is
interrupted leaves an invalid index of that name behind, so run `DROP INDEX CONCURRENTLY IF EXISTS` first, the same way.
Migrations that have shipped stay as they are.

Every row belongs to one user. A database context is bound to the signed-in user (`ICurrentUser`): queries only return
that user's rows, saves can only change them, and with nobody signed in nothing is visible. Code that has to look across
users, such as finding a credential by its hash, must say so with `IgnoreQueryFilters()`. Purge jobs use bulk
`ExecuteDelete` or `ExecuteUpdate` (or an explicit system context, if one is added), not `SaveChanges`. They handle one
user per transaction, filtering each bulk statement to one user: the change feed locks per user until commit, so a
transaction spanning several users can deadlock.

Transient errors, deadlocks among them, are retried. A transaction you open yourself has to run inside
`Database.CreateExecutionStrategy().ExecuteAsync`, which repeats the whole block. Make the block safe to repeat, also
after a commit whose reply was lost, and create a new context for each attempt.

The save guard only covers `SaveChanges`. `ExecuteUpdate`, `ExecuteDelete` and `ExecuteSql` bypass it, and query filters
do not apply to `ExecuteSql`. A database trigger on every user-owned table rejects changing a row's owner. It does not
stop bulk or raw SQL from reading, changing or deleting another user's rows.

A new entity needs an `OwnedBy` line in `VitalStreamDbContext.Ownership.cs` and, in a migration, an owner trigger; the
tests fail without either. `samples.change_seq`, the change feed position, is assigned by a trigger. Writers of one
user's samples wait for each other until commit, so that a reader never sees a number appear below one it has already
seen. What the app's database role may do is in [hosting](hosting.md#database).

Type group names are stored exactly as the crypto suite's `vs1-type-groups.json` spells them. Use `TypeGroupNames` to
convert between a name and the `TypeGroup` enum.

## Web pages

The browser UI is Blazor with static server rendering only: each page is plain HTML and each action a form post with an
antiforgery token. There is no interactive render mode, so no circuit, WebSocket or framework script, and no account
data is held between requests. The scripts are small files of the instance's own: passkeys on the sign-in page, a copy
button for new credentials, the interactive chart on the data page (`wwwroot/js/chart`), and the browser reader
(`wwwroot/js/sealed`, built from `web/reader`). Every page needs a session unless it is marked `[PublicPage]` (only
`/signin` is); without one the request is redirected before anything of the page runs. A form calls the same handler as
the matching JSON route, behind the same per-client limit, so the answers and [limits](accounts.md#limits) apply to the
pages too. The keys for antiforgery tokens are kept in the [data volume](hosting.md#the-data-volume), so a form left
open across a restart still works. A token belongs to the session it was served to. Pages have no `<base>` element (the
policy forbids it), so every link, form target and redirect starts at the root.

## Security rules for new code

* **Logs:** only the template and a few listed fields are written; see `Logging/AllowedLogFields.cs`. Exception
  messages, scopes and all other values are dropped. Keep templates constant (the build enforces it) and never add a
  field that can hold health data, a secret or client-chosen text.
* **Request log:** `RequestLogMiddleware` writes one Information line per request: method, route template (never the
  path), status and duration. Health probes are Debug: a pod that only receives the kubelet's probes logs nothing at
  Information. To see them, set `Logging__LogLevel__VitalStream.Web.Logging.RequestLogMiddleware=Debug`. Never add the
  query string, body, headers, user or device identifiers, type names or counts to it; `RequestLogTests` checks a query
  and a body stay out.
* **Key ring:** the data protection keys live only in `VitalStream:Keys:DataProtectionDirectory`, encrypted under a
  key derived from the instance pepper (`DataProtectionSetup`); never in the database or the image.
* **Context data:** every way location or device data leaves or enters asks `ContextSwitch` (on a phone-keyed account
  the anchored phone manifest alone, which the phone turns on) when it happens: uploads answer 423, API pages and single
  samples of those groups answer 423, the change feed and webhooks keep only their deletions, and webhooks pass over
  stored records for good (a marker under the row tag). Without a vouched manifest the switch is not known: webhooks
  that carry those groups wait. A new way out needs the same check.
* **Canary:** `LogCanaryTests` plants a marker and fails if it shows up in a log, a trace or a response. Add every
  new way of getting data in to it.
* **Traces:** only the tags listed in `Telemetry/SpanAllowListProcessor.cs` are kept, and a span with events or
  links is not exported. Review span names and the processor before adding an activity source.
* **Content-Security-Policy:** no `unsafe-*` and no foreign sources, so pages have no inline script, style element or
  `style` attribute. The one exception to "no foreign sources": with a map tile source set, `/context` alone allows
  images from that one origin. Adding an interactive Blazor render mode needs a reconnect dialog with its own stylesheet
  (the .NET 10 template's `ReconnectModal`), no inline import map without a nonce, `frame-ancestors` set to `'none'` on
  the render mode, and the framework assets switched on again (`RequiresAspNetWebAssets`).
* **Text on pages:** names, device models and anything else a client chose, and later every decrypted value, is
  untrusted. Let Razor encode it; never use `MarkupString` or write HTML from a script. A test searches the sources.
* **Origin check:** state changes and WebSocket handshakes need the instance's own `Origin`. The exemptions are `/sync`
  and `/api`, which take bearer credentials only and never read the session cookie, and Apple's callback and
  notification URLs (see [Sign in with Apple](apple-sign-in.md)). Another exemption needs the same: an explicit rule and
  no cookie authority.

## Conventions

* Style rules live in `.editorconfig` and `.stylecop.json`. They run during the build, and every warning is an error.
* Every C# file starts with the license header from `.editorconfig`.
* Package versions are pinned in `Directory.Packages.props`. After changing them, run `dotnet restore --force-evaluate`
  and commit the updated `packages.lock.json` files.

## CI

The `Main` workflow restores, builds and tests every pull request and every push to `main`, with the version taken from
[GitVersion](https://gitversion.net/). The chart script's tests run on Node's own test runner, without packages: `node
--test "test/js/*.test.mjs"` (Node 22.12 or later). It also builds the container image and smoke-tests it with a
read-only filesystem. On pull requests, `OpenAPI breaking changes` compares `docs/openapi/v1.json` with the target
branch's copy using [oasdiff](https://github.com/oasdiff/oasdiff) and fails on breaking changes. oasdiff runs as its
release binary, pinned by version and the sha256 of its archive, without a token, so the specs are not sent anywhere.
The smoke test uses no bind mounts, so it runs on a runner that is itself a container. The `CodeQL` workflow scans the
C# code. In a private fork with GitHub code security, set the repository variable `CODEQL_ENABLED` to `true`.
