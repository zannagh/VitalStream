// A browser reader grant signed by the account's identity key (docs/web-reading.md, vector vs1/browser-grant.json).
import { ed25519 } from "@noble/curves/ed25519.js";
import { canon } from "../crypto/canon.js";
import { CanonReader } from "../crypto/canonReader.js";
import { FormatError, uuidBytes } from "../crypto/bytes.js";
import { isAcceptableX25519 } from "../crypto/publicKeyRules.js";
import { GROUPS } from "../generated/typeGroups.js";

export const GRANT_VERSION = 2n;
export const MAX_LIFETIME_MS = 90 * 24 * 60 * 60 * 1000;
export const MAX_AHEAD_MS = 24 * 60 * 60 * 1000;
/** The largest key or group epoch: 2^53 - 1, so every epoch is exact as a number. */
export const MAX_EPOCH = Number.MAX_SAFE_INTEGER;
const X25519_KEY_SIZE = 32;
const SIGNATURE_SIZE = 64;

const KNOWN_GROUPS = new Set(GROUPS);

export type GrantRefusal = "malformed" | "unknown_version" | "other_account" | "bad_signature" | "bad_lifetime" | "clock_ahead" | "expired";

/** The grant was refused; `reason` names the first rule it broke, as the shared vector does. */
export class GrantRefusedError extends Error {
  override name = "GrantRefusedError";

  constructor(readonly reason: GrantRefusal) {
    super(`The browser grant was refused: ${reason}.`);
  }
}

export interface GrantGroup {
  group: string;
  groupEpoch: number;
}

export interface BrowserGrant {
  userId: string;
  grantId: string;
  keyEpoch: number;
  receiverPublicKey: Uint8Array;
  groups: GrantGroup[];
  requestId: string;
  issuedAtMs: number;
  expiresAtMs: number;
}

/**
 * Reads and checks a signed grant in the order every implementation uses: encoding and field rules, account, signature,
 * lifetime, then the clock. The caller still matches the grant id, receiver key and groups to what it expects.
 * A clock that is not a whole number of milliseconds refuses the grant as malformed.
 */
export function verifyBrowserGrant(signed: Uint8Array, userId: string, identityPublicKey: Uint8Array, nowMs: number): BrowserGrant {
  if (!Number.isSafeInteger(nowMs)) throw new GrantRefusedError("malformed");
  const { grant, body, signature } = parse(signed);
  if (grant.userId !== userId.toLowerCase()) throw new GrantRefusedError("other_account");
  if (!verifies(signature, body, identityPublicKey)) throw new GrantRefusedError("bad_signature");
  const lifetime = grant.expires - grant.issued;
  if (lifetime <= 0n || lifetime > BigInt(MAX_LIFETIME_MS)) throw new GrantRefusedError("bad_lifetime");
  if (grant.issued - BigInt(MAX_AHEAD_MS) > BigInt(nowMs)) throw new GrantRefusedError("clock_ahead");
  if (BigInt(nowMs) >= grant.expires) throw new GrantRefusedError("expired");
  return {
    userId: grant.userId,
    grantId: grant.grantId,
    keyEpoch: Number(grant.keyEpoch),
    receiverPublicKey: grant.receiver,
    groups: grant.groups.map(([group, epoch]) => ({ group, groupEpoch: Number(epoch) })),
    requestId: grant.requestId,
    issuedAtMs: Number(grant.issued),
    expiresAtMs: Number(grant.expires),
  };
}

function parse(signed: Uint8Array) {
  try {
    const outer = new CanonReader(signed);
    const body = outer.field();
    const signature = outer.field(SIGNATURE_SIZE);
    outer.end();
    const grant = parseBody(body);
    if (!sameBytes(encodeBody(grant), body)) throw new GrantRefusedError("malformed");
    return { grant, body, signature };
  } catch (error) {
    if (error instanceof GrantRefusedError) throw error;
    if (error instanceof FormatError) throw new GrantRefusedError("malformed");
    throw error;
  }
}

function parseBody(body: Uint8Array) {
  const r = new CanonReader(body);
  r.expect("VS1");
  r.expect("key-grant");
  if (r.int64() !== GRANT_VERSION) throw new GrantRefusedError("unknown_version");
  const [userId, grantId] = [r.uuid(), r.uuid()];
  r.expect("browser");
  r.expect("read");
  const keyEpoch = r.int64();
  const receiver = r.field(X25519_KEY_SIZE);
  const groupsReader = new CanonReader(r.field());
  const groups: [string, bigint][] = [];
  while (!groupsReader.atEnd) groups.push([groupsReader.ascii(), groupsReader.int64()]);
  const [requestId, issued, expires] = [r.uuid(), r.int64(), r.int64()];
  r.end();
  const grant = { userId, grantId, keyEpoch, receiver, groups, requestId, issued, expires };
  if (!followsRules(grant)) throw new GrantRefusedError("malformed");
  return grant;
}

type ParsedGrant = ReturnType<typeof parseBody>;

const ZERO_UUID = "00000000-0000-0000-0000-000000000000";

function followsRules(g: ParsedGrant): boolean {
  const ascending = g.groups.every(([name], i) => i === 0 || (g.groups[i - 1]?.[0] ?? "") < name);
  return g.userId !== ZERO_UUID && g.grantId !== ZERO_UUID && g.requestId !== ZERO_UUID
    && isEpoch(g.keyEpoch) && g.issued >= 1n && isAcceptableX25519(g.receiver)
    && g.groups.length > 0 && ascending && g.groups.every(([name, epoch]) => KNOWN_GROUPS.has(name) && isEpoch(epoch));
}

function encodeBody(g: ParsedGrant): Uint8Array {
  const groups = canon(...g.groups.flatMap(([name, epoch]) => [name, epoch]));
  return canon("VS1", "key-grant", GRANT_VERSION, uuidBytes(g.userId), uuidBytes(g.grantId), "browser", "read", g.keyEpoch,
    g.receiver, groups, uuidBytes(g.requestId), g.issued, g.expires);
}

function verifies(signature: Uint8Array, body: Uint8Array, publicKey: Uint8Array): boolean {
  try {
    return ed25519.verify(signature, body, publicKey, { zip215: false });
  } catch {
    return false;
  }
}

const isEpoch = (value: bigint) => value >= 1n && value <= BigInt(MAX_EPOCH);

const sameBytes = (a: Uint8Array, b: Uint8Array) => a.length === b.length && a.every((x, i) => x === b[i]);
