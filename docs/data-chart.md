# Series for the data page's chart

The data page's table and its server-drawn chart hold the newest 200 samples of a range. This endpoint gives the numbers
of **every** sample starting in a range or running into it, for a chart in the browser. Above 3,000 numbers the server sums them up in at
most 600 steps of time (count, minimum, maximum, mean). What is not in the answer is counted or named in it.

## The endpoint

`POST /account/data/series`, for the page's own script. It authenticates with the session cookie, so it requires the
instance's `Origin`, the page's antiforgery token in `X-CSRF-TOKEN`, and an unlocked session. It is not part of the
REST API.

```json
{ "type": "HKQuantityTypeIdentifierStepCount", "fromUs": 0, "beforeUs": 86400000000 }
```

`fromUs` (included) and `beforeUs` (excluded) are microseconds since the Unix epoch, UTC; either may be left out. The
series holds the samples that start in the range and those that started before `fromUs` and still run at it (a night's
sleep seen from midnight); `startedBefore` counts the latter, each of which appears once, in buckets as at `fromUs`. The
answer holds `mode` (`raw` with `points`, or `buckets` with `buckets` and `bucketUs`), `unit`, `category`, `rows` (samples
read), `omitted` (counts by reason), and `limit` (`rows`, `bytes`, `time` or null) with `coveredFromUs`. The read goes
newest first, the samples running into the range last, so when a limit ends it, samples older than `coveredFromUs`, and
possibly some at that time, are missing; `coveredFromUs` equal to `fromUs` means only samples running into the range are.

| Bound | Value | Past it |
| --- | --- | --- |
| Body | 1 KiB | 413 (400 when sent without a length) |
| Samples read | 100,000 | answers with what was read, `limit: "rows"` |
| Ciphertext opened | 32 MiB | `limit: "bytes"` |
| Reading time | 8 s | `limit: "time"` |
| Whole request, and each query | 15 s, 5 s | 503 |
| One sample's ciphertext | 8 KiB | counted as too large, never loaded |
| One sample's payload | 4,096 characters | counted as too large |
| Reads at once | 2 per account, 3 in all | 429, 503 |
| Requests | 60 per minute per client and per account, counted apart from sign-in, unlock and lock | 429 |

Other refusals: 401 without a session, 400 for a missing token or a bad body, 403 when locked (also if the session is
locked during the read). Refusals are bare statuses. A request the browser abandons stops the read.

## What stays private

Type and range travel in the body, never in an address, and are not logged. Responses are `no-store`. Samples are opened
the same way as for the page's table, held only while the answer is built, and no plaintext or summary is stored.
