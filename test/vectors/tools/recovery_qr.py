# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/recovery-qr.json: the QR the web page shows to enrol a new iPhone as the account's recovery device.

Same shape as vs1/setup-qr.json, with type "vs-recovery" (docs/phone-keys.md, recovery).
Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/recovery_qr.py
"""
import base64
import json

from vs1_canon import USER, write

CODE = bytes(range(0xE1, 0xF1))
QSK = bytes(range(0x40, 0x60))
SERVER = "https://vitalstream.example"


def b64u(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def payload(**over):
    fields = {"v": 1, "type": "vs-recovery", "server": SERVER, "account": str(USER), "code": b64u(CODE), "qsk": QSK.hex()}
    fields.update(over)
    return json.dumps({k: v for k, v in fields.items() if v is not None}, separators=(",", ":"))


def ok(name, text):
    return {"name": name, "payload": text, "server": SERVER, "account": str(USER), "code": CODE.hex(), "qsk": QSK.hex()}


def bad(name, text):
    return {"name": name, "payload": text}


write("recovery-qr.json", {
    "description": "The QR the web page shows to make a new iPhone the account's recovery device (after a lost phone, "
                   "or to move the keys to a new one): compact JSON with exactly the fields v (1), type "
                   "(\"vs-recovery\"), server (the origin the phone enrols with), account (a UUID in lowercase), code "
                   "(the one-time code, 16 bytes, base64url without padding) and qsk (the fingerprint of the instance's "
                   "queue-signing key, 32 bytes as 64 lowercase hex digits). The shape of vs1/setup-qr.json. The server "
                   "writes the fields in the order of the first accepted payload. Each refused payload must be refused.",
    "accepted": [
        ok("fields in the usual order", payload()),
        ok("fields in another order", json.dumps({"qsk": QSK.hex(), "code": b64u(CODE), "account": str(USER),
                                                   "server": SERVER, "type": "vs-recovery", "v": 1})),
        ok("a server with a port", payload(server=SERVER + ":8443")) | {"server": SERVER + ":8443"},
    ],
    "refused": [
        bad("not JSON", "vs-recovery " + str(USER)),
        bad("version 2", payload(v=2)),
        bad("version as text", payload(v="1")),
        bad("a setup QR", payload(type="vs-setup")),
        bad("a handoff QR", payload(type="vs-phone-handoff")),
        bad("an extra field", payload(ik="00" * 32)),
        bad("no code", payload(code=None)),
        bad("no qsk", payload(qsk=None)),
        bad("an account in upper case", payload(account="00000000-0000-4000-8000-0000000000AB")),
        bad("a code with padding", payload(code=b64u(CODE) + "==")),
        bad("a code 15 bytes long", payload(code=b64u(CODE[:15]))),
        bad("a qsk in upper case", payload(qsk=QSK.hex().upper())),
        bad("a server that is not https", payload(server="http://vitalstream.example")),
        bad("a server with a path", payload(server=SERVER + "/x")),
    ],
})
