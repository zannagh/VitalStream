# Restore and upgrade runbook

For people who run a server and have to restore or upgrade it. Read first: [instance keys](hosting.md#instance-keys),
[passkeys](accounts.md#passkeys), [manifest anchor](devices.md#manifest-anchor) and
[device grants](devices.md#device-grants). They are the reference; this page is the order of work.

## What to back up

| Part | Holds | Backup |
| --- | --- | --- |
| PostgreSQL | Accounts, wrapped keys, encrypted samples, signed manifests and their counters | Regular database backups |
| Files volume | Manifest anchor, device and write grants, Apple refresh tokens, notification hashes, Apple key ring, data protection key ring, row-tag and lost markers, setup token | **Separately** from the database, as its own job with its own retention |
| Instance key file | Pepper and queue-signing key | Offline copy, never in either backup |

The files volume is outside the database on purpose: it is what lets the server notice a database that was put back or
changed. **Never restore both together blindly.** An old anchor restored along with an old database removes that
protection: the pair agrees, and revoked things in it look current. An old volume can also bring back grants of phones
and API credentials that were removed since.

Without the pepper, sessions, codes, device
and API credentials are void. Phones pinned the old queue-signing key.

## Restoring the database only

This is the normal case. A backup older than the anchor file **rolls back `manifest_counter`** and the manifests. The
server then answers the affected accounts with 503 (no freshness statement, no uploads). That is intended. Phones also
refuse any manifest older than the one they pinned.

1. Stop the app (`replicas: 0`) and suspend automatic sync if it would start it again.
2. Copy the files volume and the current database, so that every step can be undone.
3. Restore the database, and apply the migrations of the version you will start (a sync does this).
4. Start the app and see which accounts get 503.
5. **Only after checking that the restore was intended** and that nobody else changed the database: the anchor
   vouches only for phone manifests it recorded, so do not remove an account's entry (without one the account can be
   reset but never set up again). The owner of each affected account asks for a reset (a fresh passkey sign-in, then 72
   hours); its phone then makes a new genesis. An account restored to a row without keys (still in setup) cannot ask for
   a reset and stays refused; there is no way back for it yet. Do not remove the whole anchor file: read "Lost files
   volume" first, because with accounts in the database the start stops.
6. Review what the restore brought back (below). A phone that pinned a newer manifest keeps refusing the restored one;
   there is no way to lower a phone's pin, so plan to pair such a phone again.

A restore undoes the database's side of everything since the backup: revoked API credentials and sessions, unpairings,
removed passkeys and Apple links, key rotations, passphrase changes, deletions and deletion requests. Write grants
removed since stay removed, so a revoked credential cannot write again, **but its restored row can read again** with
its old keys: revoke it again (as leaked if that was the reason). Check each account's passkeys, Apple link, devices
and API credentials. Delete again what was deleted after the backup.

## Restoring the files volume only

Avoid it. An older anchor knows less than the database, and older grant files may list phones and credentials removed
since. If the volume must come from a backup: stop the app, restore it, and before starting compare the grant files with
the database's current devices and credentials and remove stale entries. If accounts are then refused, do not remove
their anchor entries; see step 5. Apple refresh tokens issued since the backup are missing, so the server can no longer
revoke those grants.

## Lost files volume

With accounts in the database and no anchor file, or one that exists but is empty or damaged (`null`, `{}`), the host
stops (`VitalStream:Keys:RefuseStartWithoutAnchorFile`) and writes `<anchor file>.lost`. Restore the volume if you can.
Otherwise check each account's keys, with the app stopped, before you set that option to `false` or remove the marker
([manifest anchor](devices.md#manifest-anchor)). While the marker exists, resets are not carried out, and recoveries and
pairing are refused. Grants are not rebuilt: **pair phones again** (until then they sync but get no writes) and **create
write credentials again**. Passkeys and Apple links without a tag are tagged only with
`VitalStream:Keys:RetagSignInRows`: set it only after checking those rows, then unset it.

## Restoring everything (disaster recovery)

Restore the database, then decide about the volume separately. Prefer the **newest** volume you have, even if it is
newer than the database, and follow "Restoring the database only". If only an old volume exists, follow both sections.
Use the same instance key file and the same public origin (passkeys are bound to its host name).

## Effects of upgrading

Which of these apply depends on the version you come from. Tell users before the upgrade, and
back up both parts first. This runbook has no downgrade of the schema: to go back, restore the backup taken before.

**Never start an older version on a newer anchor file.** An older version does not know the lists of paused and deleted
webhooks and leaked management keys, and drops them the first time it writes the file. Going back loses them: check or
delete every webhook afterwards, and change the keys of the groups they had.

- **Sessions end** and **unused invite and phone codes are voided** when moving to the version with tagged, keyed
  session and code rows: sign in again and issue new codes.
- **Every phone is signed out** when moving to the version with keyed device secrets: **pair them again**.
- **Every API credential is invalid** when moving to the version that tags the credential's name: **create them
  again**. Replacing the pepper does the same.
- Phones paired before the device grant file existed get **no writes until paired again**.
- The first start with passkey row tags tags every existing passkey and Apple link; until that finishes they cannot
  sign in. It **cannot tell a genuine row from one added to the database before**. After upgrading, **the operator
  reviews every account's passkey list and Apple link** and removes any the owner does not recognise. The notice to the
  owner is not enough: whoever can write the database can delete it.
- The `ApiReadIndexes` migration blocks writes to `samples` while it builds two indexes: on a large database, upgrade
  at a quiet time, and raise `migration.activeDeadlineSeconds` if needed.
- The `RemoveServerKeys` migration drops columns the version before it reads: **set `replicas: 0` in a sync of its own
  first** (see the chart README), then upgrade. Going back needs a database restore, or a manual migration down to
  `FirstReadyAt`, which brings the columns back empty; the passphrase and recovery wraps it deletes are gone for good.
