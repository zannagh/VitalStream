"""Sets up VitalStream webhooks with a management key. Needs receiver.py next to it.

The management key is read from VITALSTREAM_MANAGEMENT_KEY, the agent's private key from a file (receiver.py keygen).
"""
import argparse, base64, json, os, urllib.request, uuid

from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey, X25519PublicKey
from cryptography.hazmat.primitives.ciphers.aead import ChaCha20Poly1305

from receiver import canon, hpke_open, labeled_expand, labeled_extract


def hpke_seal(public, info, plaintext):
    """RFC 9180, base mode: X25519, HKDF-SHA256, ChaCha20-Poly1305."""
    key = X25519PrivateKey.generate()
    enc, kem, suite = key.public_key().public_bytes_raw(), b"KEM\x00\x20", b"HPKE\x00\x20\x00\x01\x00\x03"
    eae = labeled_extract(kem, b"", b"eae_prk", key.exchange(X25519PublicKey.from_public_bytes(public)))
    shared = labeled_expand(kem, eae, b"shared_secret", enc + public, 32)
    context = b"\x00" + labeled_extract(suite, b"", b"psk_id_hash", b"") + labeled_extract(suite, b"", b"info_hash", info)
    secret = labeled_extract(suite, shared, b"secret", b"")
    aead = ChaCha20Poly1305(labeled_expand(suite, secret, b"key", context, 32))
    return enc, aead.encrypt(labeled_expand(suite, secret, b"base_nonce", context, 12), plaintext, b"")


def seal_for(private_key_text, keys, public_key_text, groups):
    """Opens the agent's group keys and seals those of `groups` to a receiver. Nothing secret is returned.

    When the account's phone holds the keys (awaitsPhone) there is nothing to seal: the webhook is made without wraps and
    waits for the owner's approval on the phone."""
    if keys.get("awaitsPhone"):
        return {"credentialId": str(uuid.uuid4()), "wraps": []}
    private, public, b64 = base64.b64decode(private_key_text), base64.b64decode(public_key_text), base64.b64decode
    user, own, epoch, credential = uuid.UUID(keys["userId"]), uuid.UUID(keys["credentialId"]), keys["keyEpoch"], uuid.uuid4()

    def info(wrap_id, owner, g):
        return canon("VS1", "receiver-wrap", user, wrap_id, owner, epoch, g["group"], g["groupEpoch"])

    wraps = []
    for g in (g for g in keys["groups"] if g["group"] in groups):
        group_key = hpke_open(private, b64(g["enc"]), info(uuid.UUID(g["wrapId"]), own, g), b64(g["ciphertext"]))
        wrap_id = uuid.uuid4()
        enc, sealed = hpke_seal(public, info(wrap_id, credential, g), group_key)
        wraps.append({
            "wrapId": str(wrap_id), "group": g["group"], "groupEpoch": g["groupEpoch"],
            "enc": base64.b64encode(enc).decode(), "ciphertext": base64.b64encode(sealed).decode()})
    return {"credentialId": str(credential), "wraps": wraps}


def call(server, method, path, body=None):
    request = urllib.request.Request(
        f"{server}/api/v1/webhooks{path}", method=method, data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": "Bearer " + os.environ["VITALSTREAM_MANAGEMENT_KEY"], "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.loads(response.read() or b"null")


def create(server, private_key_text, name, url, public_key, groups, location_events=None):
    sealed = seal_for(private_key_text, call(server, "GET", "/keys"), public_key, groups)
    choice = {"locationEvents": location_events} if location_events else {}
    return call(server, "POST", "", {"name": name, "url": url, "publicKey": public_key, "groups": groups, **choice, **sealed})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Create a webhook. The signing secret goes to a file, not to the screen.")
    for option in ("server", "agent-key", "name", "url", "public-key", "groups", "secret-file"):
        parser.add_argument("--" + option, required=True)
    parser.add_argument("--location-events", help="With the location group: visit,move,track; visit,move when left out")
    args = parser.parse_args()
    events = args.location_events.split(",") if args.location_events else None
    with os.fdopen(os.open(args.secret_file, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as secret_file:
        with open(args.agent_key) as key_file:
            made = create(args.server, key_file.read(), args.name, args.url, args.public_key, args.groups.split(","), events)
        secret_file.write(made["secret"] + "\n")
    print(made["id"])
    if made.get("awaitsPhone"):
        print("It sends nothing until the owner approves it in VitalStream on their phone.")
