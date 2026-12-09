# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/client-write.json: a write client's own signature over a write it asks for, on an account whose phone holds
the keys (docs/phone-keys.md). All keys and values are made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/client_write.py
"""
import hashlib
import pathlib
import struct
import uuid

from vs1_canon import USER, canon, ed, pub, seed, write

WORDS = (pathlib.Path(__file__).parents[3] / "src/VitalStream.Authentication/Passphrases/eff-large-wordlist.txt").read_text().split()
assert len(WORDS) == 7776

CLIENT = 0x65
CREDENTIAL = uuid.UUID("00000000-0000-4000-8000-0000000000e2")
SAMPLE = uuid.UUID("00000000-0000-4000-8000-0000000000e3")
AT = 1_796_000_000_000
CREATE = dict(user=USER, credential=CREDENTIAL, key="weigh-in-1", type="HKQuantityTypeIdentifierBodyMass",
              start=1_795_990_000_000_000, end=1_795_990_000_000_000, value=72.5, unit="kg", cycle=None, at=AT)


def bits(value):
    return struct.unpack(">q", struct.pack(">d", value + 0.0))[0]


def create_message(f):
    cycle = "" if f["cycle"] is None else ("true" if f["cycle"] else "false")
    return canon("VS1", "client-write", 1, f["user"], f["credential"], f["key"], "create", f["type"], f["start"], f["end"],
                 bits(f["value"]), f["unit"] or "", cycle, f["at"])


def delete_message(key="delete-1", sample=SAMPLE, at=AT):
    return canon("VS1", "client-write", 1, USER, CREDENTIAL, key, "delete", sample, at)


def create(name, signer=CLIENT, **over):
    f = {**CREATE, **over}
    message = create_message(f)
    return {"name": name, "operation": "create", "user_id": str(f["user"]), "credential_id": str(f["credential"]),
            "idempotency_key": f["key"], "type": f["type"], "start_us": str(f["start"]), "end_us": str(f["end"]),
            "value": f["value"], "unit": f["unit"], "cycle_start": f["cycle"], "signed_at_ms": str(f["at"]),
            "message": message.hex(), "signature": ed(signer).sign(message).hex()}


def delete(name, signer=CLIENT, **over):
    message = delete_message(**over)
    return {"name": name, "operation": "delete", "user_id": str(USER), "credential_id": str(CREDENTIAL),
            "idempotency_key": over.get("key", "delete-1"), "sample_uuid": str(over.get("sample", SAMPLE)),
            "signed_at_ms": str(over.get("at", AT)), "message": message.hex(), "signature": ed(signer).sign(message).hex()}


def refused(name, base, made):
    return {**base, "name": name, "signature": made["signature"]}


BASE = create("a weigh-in")
# The signing key's eight words, as the phone shows them before approving the writer and the client tool prints them;
# their role is not api-receiver, so a receiver key's words never match a signing key's.
FINGERPRINT = hashlib.sha256(canon("VS1", "fingerprint", "api-signer", pub(ed(CLIENT)))).digest()
write("client-write.json", {
    "description": "A write client's Ed25519 signature over a write it asks for, see docs/phone-keys.md. create: canon(\"VS1\", "
                   "\"client-write\", 1, user_id, credential_id, idempotency_key, \"create\", type, start_us, end_us, "
                   "value_bits, unit, cycle_start, signed_at_ms); delete: canon(\"VS1\", \"client-write\", 1, user_id, "
                   "credential_id, idempotency_key, \"delete\", sample_uuid, signed_at_ms). value_bits: the IEEE 754 bits of "
                   "the value as a signed 64-bit integer, negative zero as zero; unit empty when none; cycle_start \"true\", "
                   "\"false\" or empty. Clients sign; the server checks at intake, within five minutes of its clock, and "
                   "the phone checks against the signing key in the grant it signed for the client. not_signable: values (as text) that "
                   "are never signed and that the server refuses at intake: NaN, whose bits could carry any payload, and the "
                   "infinities. client_words: the signing key's eight words, fingerprint = SHA-256(canon(\"VS1\", \"fingerprint\", "
                   "\"api-signer\", key)), word i from bytes 4i..4i+3 as at pairing.",
    "client_seed": seed(CLIENT).hex(),
    "client_public_key": pub(ed(CLIENT)).hex(),
    "client_fingerprint": FINGERPRINT.hex(),
    "client_words": [WORDS[struct.unpack(">I", FINGERPRINT[4 * i:4 * i + 4])[0] % 7776] for i in range(8)],
    "accepted": [
        BASE,
        create("negative zero signs as zero, no unit, a cycle start", value=-0.0, unit=None, cycle=True,
               type="HKCategoryTypeIdentifierMenstrualFlow"),
        delete("a deletion"),
    ],
    "not_signable": [
        {"name": "NaN", "value": "NaN"},
        {"name": "infinity", "value": "Infinity"},
        {"name": "negative infinity", "value": "-Infinity"},
    ],
    "refused": [
        refused("signed for another value", BASE, create("x", value=72.6)),
        refused("signed for another type", BASE, create("x", type="HKQuantityTypeIdentifierHeartRate")),
        refused("signed for another credential", BASE, create("x", credential=uuid.UUID("00000000-0000-4000-8000-0000000000e4"))),
        refused("signed for another account", BASE, create("x", user=uuid.UUID("00000000-0000-4000-8000-000000000002"))),
        refused("signed at another time", BASE, create("x", at=AT + 1)),
        refused("signed by another key", BASE, create("x", signer=0x66)),
        refused("a deletion signed for another sample", delete("a deletion"),
                delete("x", sample=uuid.UUID("00000000-0000-4000-8000-0000000000e5"))),
    ],
})
