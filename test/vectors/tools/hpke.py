# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Single-shot HPKE (RFC 9180) base mode: DHKEM(X25519, HKDF-SHA256), HKDF-SHA256, ChaCha20-Poly1305.

Written from the RFC for the vector tools; checked against the device seal in vs1/wraps.json.
"""
import hashlib
import hmac

from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey, X25519PublicKey
from cryptography.hazmat.primitives.ciphers.aead import ChaCha20Poly1305

KEM_ID, KDF_ID, AEAD_ID = 0x0020, 0x0001, 0x0003
KEM_SUITE = b"KEM" + KEM_ID.to_bytes(2, "big")
HPKE_SUITE = b"HPKE" + KEM_ID.to_bytes(2, "big") + KDF_ID.to_bytes(2, "big") + AEAD_ID.to_bytes(2, "big")


def _extract(salt, ikm):
    return hmac.new(salt or bytes(32), ikm, hashlib.sha256).digest()


def _expand(prk, info, length):
    out, block, counter = b"", b"", 1
    while len(out) < length:
        block = hmac.new(prk, block + info + bytes([counter]), hashlib.sha256).digest()
        out, counter = out + block, counter + 1
    return out[:length]


def labeled_extract(suite, salt, label, ikm):
    return _extract(salt, b"HPKE-v1" + suite + label + ikm)


def labeled_expand(suite, prk, label, info, length):
    return _expand(prk, length.to_bytes(2, "big") + b"HPKE-v1" + suite + label + info, length)


def _raw(public):
    return public.public_bytes_raw()


def seal(recipient_public, info, plaintext, ephemeral_private, aad=b""):
    """Returns (enc, ciphertext)."""
    enc = _raw(ephemeral_private.public_key())
    dh = ephemeral_private.exchange(X25519PublicKey.from_public_bytes(recipient_public))
    eae_prk = labeled_extract(KEM_SUITE, b"", b"eae_prk", dh)
    shared = labeled_expand(KEM_SUITE, eae_prk, b"shared_secret", enc + recipient_public, 32)
    psk_id_hash = labeled_extract(HPKE_SUITE, b"", b"psk_id_hash", b"")
    info_hash = labeled_extract(HPKE_SUITE, b"", b"info_hash", info)
    context = b"\x00" + psk_id_hash + info_hash
    secret = labeled_extract(HPKE_SUITE, shared, b"secret", b"")
    key = labeled_expand(HPKE_SUITE, secret, b"key", context, 32)
    nonce = labeled_expand(HPKE_SUITE, secret, b"base_nonce", context, 12)
    return enc, ChaCha20Poly1305(key).encrypt(nonce, plaintext, aad)


if __name__ == "__main__":
    import json
    from pathlib import Path
    seal_vector = json.loads((Path(__file__).parent.parent / "vs1" / "wraps.json").read_text())["device_seal"]
    device = X25519PrivateKey.from_private_bytes(bytes.fromhex(seal_vector["device_private_key"]))
    eph = X25519PrivateKey.from_private_bytes(bytes.fromhex(seal_vector["ephemeral_private_key"]))
    enc, ct = seal(_raw(device.public_key()), bytes.fromhex(seal_vector["info"]), seal_vector["payload_utf8"].encode(), eph)
    assert enc.hex() == seal_vector["enc"] and ct.hex() == seal_vector["ciphertext"], "device seal differs"
    print("device seal matches")
