// The phone's side of the walk-through: it answers a browser's request with a signed grant, a manifest that lists it and
// wrapped group keys. Either made here for the key the browser really made, or the approval the phone's Swift code made
// (vs1/browser-approval-roundtrip.json), which fits only that file's browser key.
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";
import { x25519 } from "@noble/curves/ed25519.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { toBase64 } from "../../../../clients/typescript/src/crypto/bytes.js";
import { verifyBrowserGrant } from "../../../../clients/typescript/src/grants/browserGrant.js";
import { type Account, page, type RecordShape, signGrant, signManifest, USER } from "../fixtures.js";

export interface BrowserRequest {
  requestId: string;
  publicKey: Uint8Array;
}

export interface Approval {
  grantId: string;
  grant: Uint8Array;
  manifest: Uint8Array;
  /** A sealed page with one record of the activity group. */
  samples(payload: string, shape: RecordShape): object;
}

export interface Phone {
  requestId: string;
  approve(request: BrowserRequest): Approval;
  /** The browser key the approval was made for, and the time it holds at; without them any key and the real time. */
  fixed?: { privateKey: Uint8Array; publicKey: Uint8Array; nowMs: number };
}

// The parts of a stored reader the fixtures seal to. The browser's private key and signing key never leave the browser.
const receiver = (request: BrowserRequest, grantId: string) =>
  ({ userId: USER, requestId: request.requestId, grantId, publicKey: request.publicKey }) as Account["stored"];

export function madePhone(): Phone {
  const identity = crypto.getRandomValues(new Uint8Array(32));
  const groups = new Map(["activity", "vitals"].map((g) => [g, { epoch: 1, key: x25519.utils.randomSecretKey() }]));
  return {
    requestId: randomUUID(),
    approve(request) {
      const stored = receiver(request, randomUUID());
      const grantId = stored.grantId ?? "";
      const grant = signGrant(identity, stored, ["activity"], request.publicKey, Date.now());
      const manifest = signManifest(identity, groups, [[grantId, sha256(grant)]]);
      const account: Account = { identity, groups, stored, grant, manifest };
      return { grantId, grant, manifest, samples: (payload, shape) => page(account, "activity", [payload], undefined, undefined, shape) };
    },
  };
}

interface Wrap { wrap_id: string; group: string; group_epoch: string; enc: string; ciphertext: string }
interface GroupKey { group: string; group_epoch: string; private_key: string }

export function vectorPhone(): Phone {
  const file = JSON.parse(readFileSync(new URL("../../../test/vectors/vs1/browser-approval-roundtrip.json", import.meta.url), "utf8"));
  const hex = (text: string) => new Uint8Array(Buffer.from(text, "hex"));
  const [grant, manifest, identity, nowMs] = [hex(file.grant), hex(file.manifest), hex(file.identity_public_key), Number(file.now_ms)];
  const groups = new Map((file.group_private_keys as GroupKey[]).map((k) => [k.group, { epoch: Number(k.group_epoch), key: hex(k.private_key) }]));
  const wraps = (file.wraps as Wrap[]).map((w) => ({
    wrapId: w.wrap_id, group: w.group, groupEpoch: Number(w.group_epoch), enc: toBase64(hex(w.enc)), ciphertext: toBase64(hex(w.ciphertext)),
  }));
  return {
    requestId: file.request_id,
    fixed: { privateKey: hex(file.browser_private_key), publicKey: hex(file.browser_public_key), nowMs },
    approve(request) {
      const { grantId } = verifyBrowserGrant(grant, file.user_id, identity, nowMs);
      const account: Account = { identity, groups, stored: receiver(request, grantId), grant, manifest };
      return {
        grantId, grant, manifest,
        samples(payload, shape) {
          const sealed = page(account, "activity", [payload], undefined, undefined, shape);
          return { ...sealed, keys: { ...sealed.keys, groups: wraps } };
        },
      };
    },
  };
}
