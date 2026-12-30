# Documentation

For everyone: where each subject is described. Start with the [quickstart](../README.md#quickstart).

## Running a server

| Page | About |
| --- | --- |
| [Hosting](hosting.md) | Docker Compose, reverse proxy, tailnet, Kubernetes, instance keys, data volume, database |
| [Configuration](configuration.md) | Every setting, HTTPS and proxy rules, health endpoints |
| [Restore and upgrade](restore.md) | What to back up, restoring, and what an upgrade ends |
| [Helm chart](../deploy/chart/README.md) | Values, secrets and migrations on Kubernetes |
| [Sign in with Apple](apple-sign-in.md) | Setup and rules, for servers with accounts linked earlier |

## Using it

| Page | About |
| --- | --- |
| [Privacy](privacy.md) | What a server stores and sees |
| [Accounts](accounts.md) | Sign-in, invites, setup, reset, deletion, and the web pages |
| [Context data](context-data.md) | Location and device events, and the map |
| [Data chart](data-chart.md) | The chart on the data page |

## Reading and writing with programs

| Page | About |
| --- | --- |
| [API guide](api.md) | Key pair, credential, endpoints and code to copy |
| [API reference](api-reference.md) | Exact rules of credentials, reads and the write queue |
| [Webhooks](webhooks.md) | Messages, signature check, retries, automation |
| [OpenAPI document](openapi/v1.json) | Every field |

## How it is built

| Page | About |
| --- | --- |
| [Development](development.md) | Layout, build and test, database rules, security rules for new code, CI |
| [Phone keys](phone-keys.md) | The formats and checks of keys held by the phone, and recovery |
| [Reading in the browser](web-reading.md) | How a browser is approved and opens records |
| [Phones and sync](devices.md) | Pairing, device credentials, upload, manifest anchor, device grants |
| [iPhone app](../ios/README.md) | Building the app, sync and write queue on the phone |
| [Test vectors](../test/vectors/README.md) | For other implementations |
| [App Review notes](app-review-notes.md) | The text for App Store Connect |
