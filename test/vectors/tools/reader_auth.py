# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/reader-auth.json from the layout in docs/web-reading.md. All secrets are made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/reader_auth.py
"""
import hashlib
import hmac
import uuid

from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.kdf.hkdf import HKDF

from vs1_canon import USER, canon, write

REQUEST = uuid.UUID("00000000-0000-4000-8000-0000000000c1")
GRANT = uuid.UUID("00000000-0000-4000-8000-0000000000b1")
SECRET = bytes(range(0x71, 0x71 + 32))
AT = 1_796_000_000_000


def derive(secret, user, request):
    info = canon("VS1", "reader-auth", user, request)
    return HKDF(algorithm=hashes.SHA256(), length=32, salt=None, info=info).derive(secret)


KEY = derive(SECRET, USER, REQUEST)


def signed(name, method, path, grant=GRANT, at=AT):
    message = canon("VS1", "reader-request", method, path, grant, at)
    return {"name": name, "method": method, "path_and_query": path, "grant_id": str(grant), "time_ms": str(at),
            "message": message.hex(), "mac": hmac.new(KEY, message, hashlib.sha256).hexdigest()}


write("reader-auth.json", {
    "description": "A browser reader's request signing, see docs/web-reading.md. key = HKDF-SHA256(secret, salt = empty, "
                   "info = canon(\"VS1\", \"reader-auth\", user_id, request_id), 32); message = canon(\"VS1\", "
                   "\"reader-request\", method, path_and_query, grant_id, time_ms) with path_and_query exactly as sent; "
                   "mac = HMAC-SHA256(key, message). The server accepts time_ms within 120000 of its clock.",
    "secret": SECRET.hex(),
    "user_id": str(USER),
    "request_id": str(REQUEST),
    "key": KEY.hex(),
    "other_request_key": derive(SECRET, USER, uuid.UUID("00000000-0000-4000-8000-0000000000c2")).hex(),
    "max_skew_ms": "120000",
    "requests": [
        signed("types", "GET", "/account/sealed/types"),
        signed("a page with a query", "GET", "/account/sealed/samples?type=HKQuantityTypeIdentifierStepCount&fromUs=0&toUs=86400000000"),
        signed("an escaped query", "GET", "/account/sealed/samples?type=HKQuantityTypeIdentifierStepCount&cursor=a%2Bb%3D"),
        signed("one sample", "GET", "/account/sealed/samples/00000000-0000-4000-8000-0000000000d1"),
        signed("another grant", "GET", "/account/sealed/types", grant=uuid.UUID("00000000-0000-4000-8000-0000000000b2")),
        signed("another time", "GET", "/account/sealed/types", at=AT + 1),
    ],
})
