import base64, hashlib, hmac, json, struct, sys, time, uuid
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey, X25519PublicKey
from cryptography.hazmat.primitives.ciphers.aead import ChaCha20Poly1305
from cryptography.hazmat.primitives.kdf.hkdf import HKDF, HKDFExpand

MAX_AGE_SECONDS = 300


def canon(*fields):
    """Each field with a 2-byte length; ids as 16 bytes, numbers as 8 bytes, text as UTF-8."""
    out = b""
    for field in fields:
        if isinstance(field, int):
            field = struct.pack(">q", field)
        elif isinstance(field, uuid.UUID):
            field = field.bytes
        elif isinstance(field, str):
            field = field.encode()
        out += struct.pack(">H", len(field)) + field
    return out


def hkdf(key, info):
    return HKDF(hashes.SHA256(), 32, None, info).derive(key)


def parse_secret(text):
    prefix, credential, secret = text.split("_", 2)
    if prefix != "vsw":
        raise ValueError("not a webhook secret")
    return uuid.UUID(credential), base64.urlsafe_b64decode(secret + "=")


def verify(secret_text, headers, body, now=None):
    """Raises unless the signature is right and the message is fresh. Check it before parsing the body."""
    credential, secret = parse_secret(secret_text)
    delivery, timestamp = headers["X-VitalStream-Delivery"], headers["X-VitalStream-Timestamp"]
    key = hkdf(secret, canon("VS1", "webhook-sign", credential))
    expected = "v1=" + hmac.new(key, f"{delivery}.{timestamp}.".encode() + body, hashlib.sha256).hexdigest()
    if not hmac.compare_digest(expected, headers["X-VitalStream-Signature"]):
        raise ValueError("wrong signature")
    if abs((time.time() if now is None else now) - int(timestamp)) > MAX_AGE_SECONDS:
        raise ValueError("too old")


def hchacha20(key, nonce16):
    s = list(struct.unpack("<16I", b"expand 32-byte k" + key + nonce16))

    def quarter(a, b, c, d):
        for x, y, z, r in ((a, b, d, 16), (c, d, b, 12), (a, b, d, 8), (c, d, b, 7)):
            s[x] = (s[x] + s[y]) & 0xFFFFFFFF
            v = s[z] ^ s[x]
            s[z] = ((v << r) | (v >> (32 - r))) & 0xFFFFFFFF

    for _ in range(10):
        quarter(0, 4, 8, 12), quarter(1, 5, 9, 13), quarter(2, 6, 10, 14), quarter(3, 7, 11, 15)
        quarter(0, 5, 10, 15), quarter(1, 6, 11, 12), quarter(2, 7, 8, 13), quarter(3, 4, 9, 14)
    return struct.pack("<8I", *s[:4], *s[12:])


def unwrap(key, nonce, ciphertext, aad):
    """XChaCha20-Poly1305."""
    return ChaCha20Poly1305(hchacha20(key, nonce[:16])).decrypt(bytes(4) + nonce[16:], ciphertext, aad)


def labeled_extract(suite, salt, label, ikm):
    return hmac.new(salt or bytes(32), b"HPKE-v1" + suite + label + ikm, hashlib.sha256).digest()


def labeled_expand(suite, prk, label, info, length):
    return HKDFExpand(hashes.SHA256(), length, struct.pack(">H", length) + b"HPKE-v1" + suite + label + info).derive(prk)


def hpke_open(private, enc, info, ciphertext):
    """RFC 9180, base mode: X25519, HKDF-SHA256, ChaCha20-Poly1305."""
    key = X25519PrivateKey.from_private_bytes(private)
    kem, suite = b"KEM\x00\x20", b"HPKE\x00\x20\x00\x01\x00\x03"
    dh = key.exchange(X25519PublicKey.from_public_bytes(enc))
    eae = labeled_extract(kem, b"", b"eae_prk", dh)
    shared = labeled_expand(kem, eae, b"shared_secret", enc + key.public_key().public_bytes_raw(), 32)
    context = b"\x00" + labeled_extract(suite, b"", b"psk_id_hash", b"") + labeled_extract(suite, b"", b"info_hash", info)
    secret = labeled_extract(suite, shared, b"secret", b"")
    aead = ChaCha20Poly1305(labeled_expand(suite, secret, b"key", context, 32))
    return aead.decrypt(labeled_expand(suite, secret, b"base_nonce", context, 12), ciphertext, b"")


def open_records(secret_text, message):
    """Yields (record, payload) for every record; the payload of a deleted record is None."""
    credential, secret = parse_secret(secret_text)
    keys = message["keys"]
    user, epoch = uuid.UUID(keys["userId"]), keys["keyEpoch"]
    if uuid.UUID(keys["credentialId"]) != credential:
        raise ValueError("made for another secret")
    b64 = base64.b64decode

    def aad(wrap_id, target, group_epoch):
        return canon("VS1", "wrap", user, wrap_id, "credential", epoch, target, group_epoch, canon("hkdf-sha256"), "")

    kek_info = canon("VS1", "kek", credential)
    access = unwrap(hkdf(secret, kek_info), b64(keys["accessNonce"]), b64(keys["accessCiphertext"]), aad(credential, "access", 0))
    groups = {}
    for g in keys["groups"]:
        wrap_aad = aad(uuid.UUID(g["wrapId"]), g["group"], g["groupEpoch"])
        groups[g["group"], g["groupEpoch"]] = unwrap(hkdf(access, kek_info), b64(g["nonce"]), b64(g["ciphertext"]), wrap_aad)

    data_keys = {}
    commit = canon("VS1", "commit")
    for k in keys["dataKeys"]:
        info = canon("VS1", "dek", user, k["group"], k["groupEpoch"])
        key = hpke_open(groups[k["group"], k["groupEpoch"]], b64(k["enc"]), info, b64(k["wrapped"]))
        tag = b64(k["commitTag"])
        if not hmac.compare_digest(tag, hmac.new(hkdf(key, commit), commit, hashlib.sha256).digest()):
            raise ValueError("wrong data key")
        data_keys[k["id"]] = (key, tag, k["group"])

    for r in message["records"]:
        if r["change"] == "deleted" or "ciphertext" not in r:
            yield r, None
            continue
        key, tag, group = data_keys[r["dataKeyId"]]
        record_aad = canon(
            "VS1", "sample", user, group, uuid.UUID(r["uuid"]), r["type"], r["startUs"], r["endUs"],
            uuid.UUID(r["sourceId"]), r["payloadVersion"], tag)
        padded = ChaCha20Poly1305(key).decrypt(b64(r["nonce"]), b64(r["ciphertext"]), record_aad)
        yield r, padded[: padded.rindex(b"\x80")]
