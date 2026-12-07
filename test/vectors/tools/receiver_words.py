# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/receiver-words.json: an API reader's or webhook's receiver key and its eight words. All keys are made up.

The client tools print these words for their own key; the phone shows them before it re-approves the key after the move
to phone keys (docs/phone-keys.md), and the owner compares the two.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/receiver_words.py
"""
import hashlib
import pathlib
import struct

from vs1_canon import canon, seed, write, xpub

WORDS = (pathlib.Path(__file__).parents[3] / "src/VitalStream.Authentication/Passphrases/eff-large-wordlist.txt").read_text().split()
assert len(WORDS) == 7776


def entry(n):
    key = xpub(n)
    fingerprint = hashlib.sha256(canon("VS1", "fingerprint", "api-receiver", key)).digest()
    words = [WORDS[struct.unpack(">I", fingerprint[4 * i:4 * i + 4])[0] % 7776] for i in range(8)]
    return {"private_key": seed(n).hex(), "public_key": key.hex(), "fingerprint": fingerprint.hex(), "words": words}


write("receiver-words.json", {
    "description": "An API reader's or webhook's X25519 receiver key with its eight words: fingerprint = "
                   "SHA-256(canon(\"VS1\", \"fingerprint\", \"api-receiver\", public_key)); word i is number "
                   "u32_be(fingerprint[4i..4i+3]) mod 7776 (from 0) of the EFF large wordlist, as at pairing. The client "
                   "tools print them for their own key; the phone shows them before re-approving the key.",
    "keys": [entry(0x71), entry(0x72), entry(0x73)],
})
