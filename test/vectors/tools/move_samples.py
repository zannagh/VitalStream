# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/move-samples.json: the server's test-read answer at the move, built from vs1/data-key.json and
vs1/sample-payload.json, whose sealed record the phone must open with the group key (docs/phone-keys.md).

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/move_samples.py
"""
import base64
import json

from vs1_canon import OUT, write

NONCE_SIZE = 12  # the sample payload's ChaCha20-Poly1305 nonce, before its ciphertext

key = json.loads((OUT / "data-key.json").read_text())
payload = json.loads((OUT / "sample-payload.json").read_text())
assert key["context"] == payload["context"] and key["data_key"] == payload["data_key"]
case = next(c for c in payload["cases"] if c["expect"] == "ok")
sealed = bytes.fromhex(case["sealed"])
assert sealed[:NONCE_SIZE].hex() == case["nonce"]
aad = case["aad"]


def b64(hex_text):
    return base64.b64encode(bytes.fromhex(hex_text)).decode()


group, epoch = key["context"]["group"], int(key["context"]["group_epoch"])
write("move-samples.json", {
    "description": "The answer of GET /sync/v1/phone-move/samples, built from data-key.json and sample-payload.json: "
                   "epochs lists every listed group and epoch that holds stored data, records the newest stored record "
                   "of each, its payload as nonce and ciphertext (sealed = nonce || ciphertext), its data key as enc, "
                   "wrapped and commitTag, the bytes in standard base64. The server writes exactly these fields (JSON "
                   "escapes aside); the phone decodes the answer and opens the record with group_private_key.",
    "user_id": key["context"]["user_id"],
    "group_private_key": key["group_private_key"],
    "answer": {
        "epochs": [{"group": group, "groupEpoch": epoch}],
        "records": [{
            "uuid": aad["sample_uuid"], "type": aad["type"], "group": group, "groupEpoch": epoch,
            "startUs": int(aad["start_us"]), "endUs": int(aad["end_us"]), "sourceId": aad["source_id"],
            "payloadVersion": int(aad["payload_version"]),
            "nonce": base64.b64encode(sealed[:NONCE_SIZE]).decode(), "ciphertext": base64.b64encode(sealed[NONCE_SIZE:]).decode(),
            "enc": b64(key["enc"]), "wrapped": b64(key["wrapped_key"]), "commitTag": b64(key["commit_tag"]),
        }],
    },
})
