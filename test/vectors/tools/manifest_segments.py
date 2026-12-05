# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/manifest-segments.json: how waiting manifests split into the steps every verifier checks.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/manifest_segments.py
"""
from vs1_canon import write

CORRECTION = 5


def segments(changes):
    """A correction takes every manifest since the one before it; every other manifest after the last one is one step."""
    parts, held = [], []
    for index, change in enumerate(changes):
        held.append(index)
        if change == CORRECTION:
            parts.append(held)
            held = []
    return parts + [[i] for i in held]


CASES = [
    ("one manifest", [0]),
    ("good manifests one by one", [0, 0, 3]),
    ("genesis alone", [1]),
    ("one run", [0, 0, 5]),
    ("a correction alone", [5]),
    ("a run, then a good manifest", [0, 5, 0]),
    ("two runs", [0, 5, 0, 5]),
    ("two corrections in a row", [0, 5, 5]),
    ("a run starting with the genesis, then good ones", [1, 0, 5, 0, 4]),
    ("a run of the longest length", [1] + [0] * 15 + [5]),
    ("good manifests after two runs", [0, 0, 5, 3, 5, 0, 0]),
]

write("manifest-segments.json", {
    "description": "How a list of phone-signed manifests, oldest first, splits into the steps every verifier checks. "
                   "changes are the manifests' change numbers (5 is a time correction). A correction ends a segment that "
                   "holds every manifest since the previous correction; every manifest after the last correction is a "
                   "segment of its own. segments lists the indexes of each segment in order.",
    "cases": [{"name": name, "changes": changes, "segments": segments(changes)} for name, changes in CASES],
})
