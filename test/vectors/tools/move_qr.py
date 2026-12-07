# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/move-qr.json: the QR the web page shows to move an account to phone keys (docs/phone-keys.md).

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/move_qr.py
"""
import base64
import json
import uuid

from vs1_canon import USER, write

MOVE = uuid.UUID("00000000-0000-4000-8000-0000000000d1")
CODE = bytes(range(0xA1, 0xB1))
SERVER = "https://vitalstream.example"


def b64u(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def payload(**over):
    fields = {"v": 1, "type": "vs-phone-move", "server": SERVER, "account": str(USER), "move": str(MOVE), "code": b64u(CODE)}
    fields.update(over)
    return json.dumps({k: v for k, v in fields.items() if v is not None}, separators=(",", ":"))


def ok(name, text):
    return {"name": name, "payload": text, "server": SERVER, "account": str(USER), "move": str(MOVE), "code": CODE.hex()}


def bad(name, text):
    return {"name": name, "payload": text}


write("move-qr.json", {
    "description": "The QR the web page shows to move an account from server keys to phone keys: compact JSON with "
                   "exactly the fields v (1), type (\"vs-phone-move\"), server (the origin the phone is paired with), "
                   "account and move (UUIDs in lowercase) and code (the one-time move code, 16 bytes, base64url without "
                   "padding). The server writes the fields in the order of the first accepted payload. The phone refuses "
                   "a QR for another server or another account than its own, which it takes from its pairing and pin. "
                   "Each refused payload must be refused.",
    "accepted": [
        ok("fields in the usual order", payload()),
        ok("fields in another order", json.dumps({"code": b64u(CODE), "move": str(MOVE), "account": str(USER),
                                                   "server": SERVER, "type": "vs-phone-move", "v": 1})),
    ],
    "refused": [
        bad("not JSON", "vs-phone-move " + str(MOVE)),
        bad("version 2", payload(v=2)),
        bad("version as text", payload(v="1")),
        bad("version 1.0", payload(v=1.0)),
        bad("a browser reader QR", payload(type="vs-browser-reader")),
        bad("an extra field", payload(key=b64u(bytes(32)))),
        bad("no code", payload(code=None)),
        bad("no move", payload(move=None)),
        bad("a move id in upper case", payload(move=str(MOVE).upper())),
        bad("an account that is not a UUID", payload(account="me")),
        bad("a code with padding", payload(code=b64u(CODE) + "==")),
        bad("a code in standard base64", payload(code=base64.b64encode(bytes([0xFB] * 16)).decode().rstrip("="))),
        bad("a code 15 bytes long", payload(code=b64u(CODE[:15]))),
        bad("a code 17 bytes long", payload(code=b64u(CODE + b"\x00"))),
        bad("a server that is not https", payload(server="http://vitalstream.example")),
        bad("a server with a path", payload(server=SERVER + "/x")),
    ],
})
