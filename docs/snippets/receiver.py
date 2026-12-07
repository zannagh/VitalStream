import base64, hashlib, hmac, os, struct, sys, time, uuid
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


def open_records(private_key_text, message):
    """Yields (record, payload) for every record; the payload is None for a deleted or damaged one."""
    private, keys, b64 = base64.b64decode(private_key_text), message["keys"], base64.b64decode
    user, credential, epoch = uuid.UUID(keys["userId"]), uuid.UUID(keys["credentialId"]), keys["keyEpoch"]
    groups = {}
    for g in keys["groups"]:
        info = canon(
            "VS1", "receiver-wrap", user, uuid.UUID(g["wrapId"]), credential, epoch, g["group"], g["groupEpoch"])
        groups[g["group"], g["groupEpoch"]] = hpke_open(private, b64(g["enc"]), info, b64(g["ciphertext"]))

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


def keygen(path):
    """Writes a new private key to a file only you can read, and returns the public key to paste into VitalStream."""
    key = X25519PrivateKey.generate()
    with os.fdopen(os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as file:
        file.write(base64.b64encode(key.private_bytes_raw()).decode() + "\n")
    return base64.b64encode(key.public_key().public_bytes_raw()).decode()


def words(path, wordlist):
    """The eight words of the public key whose private key is in `path`, as the phone shows them before approving this
    key after the account's keys moved to it. `wordlist` is the EFF large wordlist (its dice numbers are skipped)."""
    listed = [w for w in open(wordlist, encoding="utf-8").read().split() if not w.isdigit()]
    public = X25519PrivateKey.from_private_bytes(base64.b64decode(open(path).read().strip())).public_key().public_bytes_raw()
    fingerprint = hashlib.sha256(canon("VS1", "fingerprint", "api-receiver", public)).digest()
    return [listed[int.from_bytes(fingerprint[4 * i:4 * i + 4], "big") % 7776] for i in range(8)]


if __name__ == "__main__" and len(sys.argv) == 3 and sys.argv[1] == "keygen":
    print(keygen(sys.argv[2]))
if __name__ == "__main__" and len(sys.argv) == 4 and sys.argv[1] == "words":
    print(" ".join(words(sys.argv[2], sys.argv[3])))
