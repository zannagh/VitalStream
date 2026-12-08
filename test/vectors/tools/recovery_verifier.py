# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/recovery-verifier.json: what the server keeps to check a recovery code, see docs/phone-keys.md.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/recovery_verifier.py
"""
import hashlib
import hmac
import uuid

from vs1_canon import USER, canon, write

OTHER = uuid.UUID("00000000-0000-4000-8000-000000000002")
RECOVERY = uuid.UUID("00000000-0000-4000-8000-0000000000e7")
OTHER_RECOVERY = uuid.UUID("00000000-0000-4000-8000-0000000000e8")
CODE = bytes(range(0xC0, 0xD4))


def hkdf(ikm, info):
    prk = hmac.new(bytes(32), ikm, hashlib.sha256).digest()
    return hmac.new(prk, info + b"\x01", hashlib.sha256).digest()


def entry(name, code=CODE, user=USER, recovery=RECOVERY):
    info = canon("VS1", "recovery-verify", 2, user, recovery)
    return {"name": name, "code": code.hex(), "user_id": str(user), "recovery_id": str(recovery), "info": info.hex(),
            "verifier": hkdf(code, info).hex()}


def proof(name, manifest, code=CODE, user=USER, recovery=RECOVERY):
    verifier = hkdf(code, canon("VS1", "recovery-verify", 2, user, recovery))
    message = canon("VS1", "recovery-proof", 2, user, recovery, hashlib.sha256(manifest).digest())
    return {"name": name, "code": code.hex(), "user_id": str(user), "recovery_id": str(recovery), "manifest": manifest.hex(),
            "verifier": verifier.hex(), "proof": hmac.new(verifier, message, hashlib.sha256).hexdigest()}


HANDOFF = uuid.UUID("00000000-0000-4000-8000-0000000000c1")


def phone_change(name, manifest, handoff=HANDOFF, code=CODE, user=USER, recovery=RECOVERY):
    verifier = hkdf(code, canon("VS1", "recovery-verify", 2, user, recovery))
    message = canon("VS1", "phone-change-proof", 2, user, recovery, handoff, hashlib.sha256(manifest).digest())
    return {"name": name, "code": code.hex(), "user_id": str(user), "recovery_id": str(recovery), "handoff_id": str(handoff),
            "manifest": manifest.hex(), "verifier": verifier.hex(), "proof": hmac.new(verifier, message, hashlib.sha256).hexdigest()}


def refused(name, user=USER, recovery=RECOVERY, manifest=b"synthetic change 4"):
    made = proof(name, manifest, user=user, recovery=recovery)
    return {"name": name, "code": CODE.hex(), "user_id": str(USER), "recovery_id": str(RECOVERY),
            "manifest": b"synthetic change 4".hex(), "proof": made["proof"]}


write("recovery-verifier.json", {
    "description": "The recovery code's verifier, which the server keeps so it can let one recovery through a freeze "
                   "without ever holding the code: HKDF-SHA256(ikm = the 20-byte code, salt = none, info = "
                   "canon(\"VS1\", \"recovery-verify\", 2, user_id, recovery_id), 32 bytes). Its own label, so it "
                   "never equals a key that opens the recovery seal. Every accepted entry's verifier differs from the "
                   "others; a code of another length is refused.",
    "accepted": [entry("the code"), entry("another account", user=OTHER), entry("another recovery id", recovery=OTHER_RECOVERY),
                 entry("another code", code=bytes(range(0x10, 0x24)))],
    "refused": [{"name": n, "code": c.hex(), "user_id": str(USER), "recovery_id": str(RECOVERY)}
                for n, c in [("code one byte short", CODE[:19]), ("code one byte long", CODE + b"\x00"), ("no code", b"")]],
    "proof_description": "A recovering phone's proof that it holds the code, bound to its change 4: HMAC-SHA256(key = the "
                         "verifier, canon(\"VS1\", \"recovery-proof\", 2, user_id, recovery_id, SHA-256(manifest))). The "
                         "code never leaves the phone; the server checks the proof with the verifier it keeps.",
    "proofs": [proof("a change 4", b"synthetic change 4"), proof("another change 4", b"another synthetic change 4"),
               proof("another account", b"synthetic change 4", user=OTHER)],
    "refused_proofs_description": "Each entry names the account, recovery id and change 4 a server checks, with the code; its "
                                  "proof was made for something else and must not match.",
    "refused_proofs": [refused("made for another account", user=OTHER), refused("made for another recovery id", recovery=OTHER_RECOVERY),
                       refused("made for another change 4", manifest=b"another synthetic change 4")],
    "phone_change_description": "The owner's proof of the code for a move to a new phone, bound to the handoff and its "
                                "change 3: HMAC-SHA256(key = the verifier, canon(\"VS1\", \"phone-change-proof\", 2, user_id, "
                                "recovery_id, handoff_id, SHA-256(manifest))). Its own label: it never equals the recovery "
                                "proof of the same manifest.",
    "phone_change_proofs": [phone_change("a change 3", b"synthetic change 3"),
                            phone_change("another handoff", b"synthetic change 3",
                                         handoff=uuid.UUID("00000000-0000-4000-8000-0000000000c3"))],
})
