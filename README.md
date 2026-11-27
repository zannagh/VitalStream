# VitalStream

A self-hostable open-source application that collects Apple HealthKit data and provides it via a secure REST API.

**Status:** early skeleton. The web host only answers `GET /healthz`. It does not collect, store or serve any
health data yet.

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

Run the host locally (macOS uses port 5000 for AirPlay, so pick another one):

```bash
dotnet run --project src/VitalStream.Web --urls http://localhost:5080
curl http://localhost:5080/healthz
```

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
