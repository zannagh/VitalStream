import crypto from "node:crypto";
import fs from "node:fs";
import { pathToFileURL } from "node:url";

const MAX_AGE_SECONDS = 300;
const b64 = (text) => Buffer.from(text, "base64");
const uuid = (text) => Buffer.from(text.replaceAll("-", ""), "hex");
const hmac = (key, data) => crypto.createHmac("sha256", key).update(data).digest();
const hkdf = (key, info) => Buffer.from(crypto.hkdfSync("sha256", key, Buffer.alloc(0), info, 32));

// Each field with a 2-byte length; numbers as 8 bytes, text as UTF-8, ids already as 16 bytes.
function canon(...fields) {
  return Buffer.concat(fields.flatMap((field) => {
    let bytes = field;
    if (typeof field === "number") {
      bytes = Buffer.alloc(8);
      bytes.writeBigInt64BE(BigInt(field));
    } else if (typeof field === "string") {
      bytes = Buffer.from(field, "utf8");
    }
    const length = Buffer.alloc(2);
    length.writeUInt16BE(bytes.length);
    return [length, bytes];
  }));
}

function parseSecret(text) {
  const match = /^vsw_([0-9a-f]{32})_([A-Za-z0-9_-]{43})$/.exec(text);
  if (!match) throw new Error("not a webhook secret");
  return { credential: Buffer.from(match[1], "hex"), secret: Buffer.from(match[2], "base64url") };
}

// Throws unless the signature is right and the message is fresh. Check it before parsing the body (a Buffer).
export function verify(secretText, headers, body, now = Date.now() / 1000) {
  const { credential, secret } = parseSecret(secretText);
  const delivery = headers["x-vitalstream-delivery"];
  const timestamp = headers["x-vitalstream-timestamp"];
  const key = hkdf(secret, canon("VS1", "webhook-sign", credential));
  const expected = Buffer.from("v1=" + hmac(key, Buffer.concat([Buffer.from(`${delivery}.${timestamp}.`), body])).toString("hex"));
  const given = Buffer.from(headers["x-vitalstream-signature"] ?? "");
  if (given.length !== expected.length || !crypto.timingSafeEqual(given, expected)) throw new Error("wrong signature");
  if (!(Math.abs(now - Number(timestamp)) <= MAX_AGE_SECONDS)) throw new Error("too old");
}

function chachaOpen(key, nonce, sealed, aad) {
  const decipher = crypto.createDecipheriv("chacha20-poly1305", key, nonce, { authTagLength: 16 });
  const body = sealed.subarray(0, -16);
  decipher.setAAD(aad, { plaintextLength: body.length });
  decipher.setAuthTag(sealed.subarray(-16));
  return Buffer.concat([decipher.update(body), decipher.final()]);
}

const extract = (suite, label, ikm, salt = Buffer.alloc(32)) =>
  hmac(salt, Buffer.concat([Buffer.from("HPKE-v1"), suite, Buffer.from(label), ikm]));

// The outputs used here are at most 32 bytes: one HKDF-Expand block.
function expand(suite, prk, label, info, length) {
  const size = Buffer.alloc(2);
  size.writeUInt16BE(length);
  const labeled = Buffer.concat([size, Buffer.from("HPKE-v1"), suite, Buffer.from(label), info, Buffer.from([1])]);
  return hmac(prk, labeled).subarray(0, length);
}

// RFC 9180, base mode: X25519, HKDF-SHA256, ChaCha20-Poly1305.
function hpkeOpen(privateKey, enc, info, sealed) {
  const kem = Buffer.from("KEM\x00\x20", "latin1");
  const suite = Buffer.from("HPKE\x00\x20\x00\x01\x00\x03", "latin1");
  const key = crypto.createPrivateKey({
    key: Buffer.concat([Buffer.from("302e020100300506032b656e04220420", "hex"), privateKey]), format: "der", type: "pkcs8",
  });
  const peer = crypto.createPublicKey({
    key: Buffer.concat([Buffer.from("302a300506032b656e032100", "hex"), enc]), format: "der", type: "spki",
  });
  const own = crypto.createPublicKey(key).export({ format: "der", type: "spki" }).subarray(-32);
  const none = Buffer.alloc(0);
  const eae = extract(kem, "eae_prk", crypto.diffieHellman({ privateKey: key, publicKey: peer }));
  const shared = expand(kem, eae, "shared_secret", Buffer.concat([enc, own]), 32);
  const context = Buffer.concat([Buffer.from([0]), extract(suite, "psk_id_hash", none), extract(suite, "info_hash", info)]);
  const secret = extract(suite, "secret", none, shared);
  return chachaOpen(expand(suite, secret, "key", context, 32), expand(suite, secret, "base_nonce", context, 12), sealed, none);
}

// Returns [{ record, payload }]; the payload is null for a deleted or damaged record.
export function openRecords(privateKeyText, message) {
  const privateKey = b64(privateKeyText.trim());
  const keys = message.keys;
  const user = uuid(keys.userId);
  const groups = new Map(keys.groups.map((g) => {
    const info = canon(
      "VS1", "receiver-wrap", user, uuid(g.wrapId), uuid(keys.credentialId), keys.keyEpoch, g.group, g.groupEpoch);
    return [`${g.group}/${g.groupEpoch}`, hpkeOpen(privateKey, b64(g.enc), info, b64(g.ciphertext))];
  }));

  const commit = canon("VS1", "commit");
  const dataKeys = new Map(keys.dataKeys.map((k) => {
    const info = canon("VS1", "dek", user, k.group, k.groupEpoch);
    const key = hpkeOpen(groups.get(`${k.group}/${k.groupEpoch}`), b64(k.enc), info, b64(k.wrapped));
    const tag = b64(k.commitTag);
    if (!crypto.timingSafeEqual(tag, hmac(hkdf(key, commit), commit))) throw new Error("wrong data key");
    return [k.id, { key, tag, group: k.group }];
  }));

  return message.records.map((r) => {
    if (r.change === "deleted" || !r.ciphertext) return { record: r, payload: null };
    const { key, tag, group } = dataKeys.get(r.dataKeyId);
    const recordAad = canon(
      "VS1", "sample", user, group, uuid(r.uuid), r.type, r.startUs, r.endUs, uuid(r.sourceId), r.payloadVersion, tag);
    const padded = chachaOpen(key, b64(r.nonce), b64(r.ciphertext), recordAad);
    return { record: r, payload: padded.subarray(0, padded.lastIndexOf(0x80)) };
  });
}

// Writes a new private key to a file only you can read, and returns the public key to paste into VitalStream.
export function keygen(path) {
  const { publicKey, privateKey } = crypto.generateKeyPairSync("x25519");
  const raw = (key, type) => key.export({ format: "der", type }).subarray(-32).toString("base64");
  fs.writeFileSync(path, raw(privateKey, "pkcs8") + "\n", { mode: 0o600, flag: "wx" });
  return raw(publicKey, "spki");
}

// The eight words of the public key whose private key is in `path`, as the phone shows them before approving this key
// after the account's keys moved to it. `wordlist` is the EFF large wordlist (its dice numbers are skipped).
export function words(path, wordlist) {
  const listed = fs.readFileSync(wordlist, "utf8").split(/\s+/).filter((w) => w && !/^\d+$/.test(w));
  const der = Buffer.concat([Buffer.from("302e020100300506032b656e04220420", "hex"), Buffer.from(fs.readFileSync(path, "utf8").trim(), "base64")]);
  const spki = crypto.createPublicKey(crypto.createPrivateKey({ key: der, format: "der", type: "pkcs8" }));
  const fingerprint = crypto.createHash("sha256")
    .update(canon("VS1", "fingerprint", "api-receiver", spki.export({ format: "der", type: "spki" }).subarray(-32)))
    .digest();
  return Array.from({ length: 8 }, (_, i) => listed[fingerprint.readUInt32BE(4 * i) % 7776]);
}

if (process.argv[2] === "keygen" && process.argv[3] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  console.log(keygen(process.argv[3]));
}
if (process.argv[2] === "words" && process.argv[4] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  console.log(words(process.argv[3], process.argv[4]).join(" "));
}
