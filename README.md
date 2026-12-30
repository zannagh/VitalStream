# VitalStream

[![CI](https://github.com/zannagh/VitalStream/actions/workflows/main.yml/badge.svg)](https://github.com/zannagh/VitalStream/actions/workflows/main.yml)
[![Version](https://img.shields.io/github/v/tag/zannagh/VitalStream?sort=semver&label=version)](https://github.com/zannagh/VitalStream/tags)
[![License: MIT](https://img.shields.io/github/license/zannagh/VitalStream)](LICENSE)

VitalStream copies your Apple Health data from your iPhone to a server you run yourself, encrypted on the phone, and
lets browsers and programs you approve read it.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/demo/demo-overview-dark.png">
    <img src="docs/screenshots/demo/demo-overview-light.png" width="260"
      alt="The iPhone app in demo mode: sync is up to date, with recent uploads of steps, heart rate, energy and sleep">
  </picture>
</p>

**Status:** early, versions 0.1.x, with one maintainer. Things still change between versions, and an upgrade can ask you
to sign in or pair again. The iPhone app is a TestFlight beta. VitalStream is not a medical device.

## What it does

- **Syncs in the background.** The app reads the Health data you allow and uploads what is new, and the history too.
- **Shows your data in the browser**, as tables and charts, once your iPhone has approved that browser.
- **Gives your programs access**, through a [REST API](docs/api.md) and [webhooks](docs/webhooks.md), for the data
  groups you choose. There are clients for .NET and TypeScript, and examples in Python.
- **Writes to Health**, if you allow it: a program queues a value, and your iPhone checks it, asks you where needed and
  writes it ([write queue](docs/api-reference.md#write-queue)).
- **Records location and device events**, only if you turn it on ([context data](docs/context-data.md)).
- **Has accounts for others**, by invite. Sign-in uses passkeys; there are no passwords.

## How it works

The iPhone makes the keys and seals every record before uploading it. The server stores the sealed records. A browser or
an API client has a key of its own; when you approve it on the iPhone, the phone seals the keys of the chosen data
groups to it, and the records are opened there.

```mermaid
flowchart LR
  health[Apple Health] --> phone[iPhone app<br/>makes the keys, seals records]
  phone -- sealed records --> server[(Your server)]
  server -- sealed records --> browser[Approved browser]
  server -- sealed records --> client[API client or webhook]
  phone -. approves .-> browser
  phone -. approves .-> client
```

| The server cannot read | The server can see |
| --- | --- |
| The values in records from the iPhone | Each record's type, start and end time, size and upload time |
| The private keys: it stores only locked copies it cannot open | Your account's name, phones, API keys and webhooks |

Two limits to know:

- A value that a program sends through the API **arrives readable**. The server checks it, then encrypts it for your
  iPhone before storing it.
- The page that opens records in the browser comes from the server. An operator who changes that page can read what an
  open browser reads.

The full list is in [privacy](docs/privacy.md), the key design in [phone keys](docs/phone-keys.md).

## Quickstart

### 1. Host the server

You need a Linux machine with Docker Compose 2.23.1 or later, and a host name that points to it, with ports 80 and 443
reachable from the internet. The phone needs HTTPS; the example gets the certificate by itself. Without a public
address, use a [tailnet](docs/hosting.md#on-a-tailnet) or [your own proxy](docs/hosting.md#your-own-reverse-proxy).

Make a folder, save the [example `compose.yaml`](docs/hosting.md#docker-compose) in it, and run there, with your own
host name and the newest [version](https://github.com/zannagh/VitalStream/pkgs/container/vitalstream):

```bash
VITALSTREAM_HOST=health.example.org
VITALSTREAM_VERSION=0.1.26

# Passwords and the instance key file. Run this once.
(umask 077
printf '%s\n' "VITALSTREAM_HOST=$VITALSTREAM_HOST" "VITALSTREAM_VERSION=$VITALSTREAM_VERSION" \
  "DB_ADMIN_PASSWORD=$(openssl rand -hex 24)" "DB_APP_PASSWORD=$(openssl rand -hex 24)" > .env
printf 'pepper-id=1\npepper=%s\nqsk=%s\n' "$(openssl rand -base64 32)" "$(openssl rand -base64 32)" > vitalstream-keys)
```

Copy `vitalstream-keys` to a safe place off this machine: without it, sessions, phones and API keys stop working. Then:

```bash
# Only the server's user may read the key file.
docker run --rm -v "$PWD:/work" postgres:17 chown 1654:1654 /work/vitalstream-keys
docker compose up -d

# The setup token, which makes you the owner.
docker run --rm -v vitalstream_data:/data:ro postgres:17 cat /data/setup-token
```

Open `https://<your host name>/signin`, choose **Claim a new server**, enter the token and create a passkey. With
version 0.1.26 or older, do this before you restart or upgrade the server ([why](docs/hosting.md#docker-compose)). If
something does not start, see [hosting](docs/hosting.md#docker-compose). For Kubernetes there is a
[Helm chart](deploy/chart/README.md).

### 2. Connect the iPhone

1. Install the app from [TestFlight](https://testflight.apple.com/join/GnRRFEun) (iOS 17 or later), or
   [build it yourself](ios/README.md). "Try with sample data" shows it without a server.
2. On the server's page, agree to the consent text. It then shows a QR code, valid for 15 minutes.
3. In the app, under **Connect to your server**, tap **Scan setup or recovery QR code**, scan it, and check that the
   address shown is your server's.
4. The app shows the **recovery kit**. Write it down and keep it safe: it is the only way to get your keys onto another
   iPhone if this one is lost, and the server cannot show it again. If you lose both the iPhone and the kit, your
   keys are gone: the account has to be [reset](docs/accounts.md#reset), which erases its records on the server.
5. Tap **Allow access to Health and start syncing**.

### 3. Read your data

- **In a browser:** open **Data**, choose **Approve this browser**, and scan the code in the app under Settings, Web
  readers. Approve only if the eight words match.
- **From a program:** make a key pair and a credential under **API access**, then approve it in the app under Settings,
  API keys and webhooks. The [API guide](docs/api.md) has the steps and code to copy.

## Documentation

| For | Page |
| --- | --- |
| Hosting | [Hosting](docs/hosting.md): Compose, tailnet, [instance keys](docs/hosting.md#instance-keys), [data volume](docs/hosting.md#the-data-volume), [database](docs/hosting.md#database), upgrades |
| | [Configuration](docs/configuration.md): every setting, and the health endpoints |
| | [Restore and upgrade](docs/restore.md): what to back up, and the order of work |
| | [Helm chart](deploy/chart/README.md) |
| Using it | [Privacy](docs/privacy.md): what a server stores and sees |
| | [Accounts](docs/accounts.md): sign-in, sessions, reset, deletion |
| | [Context data](docs/context-data.md): location and device events |
| Programs | [API guide](docs/api.md), [API reference](docs/api-reference.md), [webhooks](docs/webhooks.md) |
| Internals | [Phone keys](docs/phone-keys.md), [reading in the browser](docs/web-reading.md), [phones and sync](docs/devices.md) |
| Development | [Development](docs/development.md), [iPhone app](ios/README.md) |

Log and error messages of version 0.1.26 and older that say "see README" mean these:
[manifest anchor](docs/devices.md#manifest-anchor), [instance keys](docs/hosting.md#instance-keys) and
[data protection directory](docs/hosting.md#the-data-volume). The [full index](docs/README.md) lists everything.

## Building and contributing

The server is .NET 10: `dotnet build -c Release`, then `dotnet test -c Release --no-build`. The app needs Xcode 27. Read
[development](docs/development.md) before changing code: it has the layout, the tests that need PostgreSQL, and the
security rules for new code. Questions, bugs and proposals go to the
[issues](https://github.com/zannagh/VitalStream/issues).

**Security problems:** there is no private reporting channel yet. Issues are public, so leave out health data, secrets
and anything that would let others use the problem.

## License

[MIT](LICENSE)
