# Rehearsal: a test account moves to phone keys

A runbook for moving one synthetic test account to phone-held keys end to end, before any real account moves. It covers
the move, sync, the history re-sync, a reader and a webhook approved on the phone, a phone change and a recovery. It is a
plan: nothing here runs before it is agreed (section 1).

**Never:** the production server, a real person's account, real health data, a passkey or Apple account of a real
person's daily use. Every account, sample and key here is made up for the rehearsal and deleted at the end.

## 1. To decide before anything runs

1. **The server.** One of:
   - **A. A rehearsal instance (recommended).** The same chart and image as `main`, in its own namespace with its own
     Postgres and anchor volume, its own host name and certificate, no backups. `VitalStream:PhoneMoves:AllowedAccounts`
     lists only the test account. It shares nothing with production and is deleted at the end (section 5).
   - **B. A server on the Mac.** The app from `main` with a local Postgres, reached by the phones over Tailscale. It
     needs a container runtime started on the Mac and a certificate the phones trust; it is down whenever the Mac sleeps,
     which breaks the 24-hour recovery wait.
   - Production with a synthetic account, as first planned, is ruled out.
2. **The devices.** Two physical iPhones that nobody uses day to day: **phone A** (the phone that takes the keys) and
   **phone B** (the next phone, and later the recovering one). Each signed in to a test Apple account, with Face ID and
   a passcode. A simulator does not do: no Secure Enclave key that survives as on a phone, no Face ID policy, no camera
   for the QR codes, no Health history from other apps.
3. **The app.** A TestFlight build from `main` at the start of the rehearsal. The app pairs with whatever server the
   pairing QR names, so the same build works with A or B.
4. **Who does what.** The operator holds the phones, signs in with passkeys and taps Face ID. An observer prepares the
   server, watches its logs and notices, runs the client tools on the Mac and records each step's result. Nothing on a
   phone is done by the observer.
5. **The receiver.** `receiver.py` from `docs/snippets` on the Mac, reachable from the server over HTTPS, as the webhook's
   target; the API reader runs from the same Mac with its own key pair.

## 2. Preparation

1. Deploy the instance (decision 1), with the allowlist empty. Check `/healthz` and the web page.
2. Make the test account (invite), sign in, set a passphrase, add a passkey on phone A (a test Apple account's
   keychain, not a personal one).
3. On phone A, put synthetic Health records **from another app**: a Shortcut that logs step counts, heart rates and
   sleep for the last 90 days at fixed times (so the counts are known). Note the counts per type.
4. Pair phone A, allow Health reading for those types, sync. The web shows the counts.
5. Make an API reader (receiver key on the Mac) and a webhook to `receiver.py` for `activity` and `vitals`. Check the
   reader reads and a webhook ping is `delivered`. Make no write client and no management key: the move refuses while
   one is in force (`HasClients`).
6. Pair phone B too, with its own synthetic step records (another Shortcut, 10 records on days phone A has none), and
   sync. The move unpairs every phone but A, so these stay on the server under the old keys while phone A never had
   them: the records "Health no longer has" of step 3.4. Deleting records in Health on phone A would not do: the phone
   sends those deletions when it syncs.
7. Add the test account's id to `AllowedAccounts`, restart. `/auth/me` says `phoneMoveAllowed: true`.

## 3. The rehearsal

Each step: what the operator does, what must be seen, and what to record. Any unexpected result stops the rehearsal at
that step (section 4).

**3.1 The move.** Web: Security, Move, typed words, fresh sign-in and passphrase; QR shown. Phone A: Sync diagnostics,
"Move the keys to this phone", scan, Face ID, recovery code shown, two groups typed back, identity words, date.
- Expect: the web says the keys are on the phone; unlock with the passphrase answers `phone_keys`; the reader and the
  webhook are paused as `move`; phone B is unpaired, with a notice; notices on web and phone.
- Record: the recovery code and identity words on a paper kit kept with the test phones (test only), the kit's key
  epoch and counter.

**3.2 Sync under phone keys.** Log new records on phone A, sync.
- Expect: they upload; the web counts rise; no 4xx or 5xx in the logs for the sync routes.

**3.3 History re-sync.** Let phone A sync until its "History under this iPhone's keys" says read in full for every
group.
- Expect: the web's Retired history page counts per group move from "still from before the move" to "under your
  phone's keys"; a `HistoryResealed` notice for each group with nothing left; `activity` keeps 10 records from before.
- Phone A offers "Records Health no longer has" for `activity` with 10, and nothing for the others.

**3.4 Retire and restore.** On phone A: "Delete them", Face ID.
- Expect: 10 retired, a `HistoryRetired` notice, the web lists the retirement; "Restore these records" (fresh passkey
  sign-in) brings back exactly 10; the phone offers them again; delete them again, or "Keep them" (record which).

**3.5 Reader and webhook.** On phone A, the waiting list: approve the reader and the webhook after comparing the eight
words the client tools print.
- Expect: the reader reads records sealed under the phone's keys, history included; the webhook delivers new records,
  and `receiver.py` checks the signature and opens them.
- Then a **new** reader made on the web (passkey step-up), approved on the phone; and a management key with an agent
  webhook (`manage.py`), approved on the phone, which names the key. Revoke the key: an unapproved second agent webhook
  leaves the phone's list.

**3.6 Phone change.** Phone B: install, sign in with the passkey, "Use this iPhone instead"; phone A: "Move the keys to a
new iPhone", scan, compare the words on both, Face ID; phone B: the recovery code from the kit.
- Expect: phone B is the phone; phone A is unpaired and its keys deleted; `PhoneKeysHandedOver` and `PhoneReplaced`
  notices; sync from B continues; the reader still reads; history counts unchanged.

**3.7 Recovery.** Treat phone B as lost: phone A, erased and set up again, signs in with the passkey, "Recover", the
code from the kit.
- Expect: the request waits 24 hours, shown on the web with a cancel; nothing changes meanwhile; then phone A is the
  phone, phone B's device is ended; the reader and webhook wait for re-approval as after a key change; re-approve them.
- Do **not** cancel from phone B as part of this: a cancel blocks recovery for seven days. If a cancel is to be tried,
  it comes after everything else.

**3.8 Freeze.** Web: Security, "Freeze the phone keys" (fresh passkey). Expect: a phone change is refused for 72 hours;
sync goes on.

## 4. Stopping and recording

- Stop at the first unexpected result: no retry of a step that deletes or moves keys. Record the step, the time (UTC),
  the screens, and the server log lines of that minute.
- The log is a table per step: done at, expected, seen, pass or fail, notes. It is kept with this runbook's results,
  not in the repository.

## 5. Teardown

1. Remove the account id from `AllowedAccounts`.
2. Delete the test account on the web; after its seven days, or at once by deleting the instance.
3. Delete the instance (option A) or the local database (option B), with its anchor volume.
4. Erase both test phones' app data; delete the paper kit; revoke the test passkeys.
5. Write down what failed and what the fixes are before any real account is allowed.
