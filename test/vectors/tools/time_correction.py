# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/time-correction.json from docs/phone-keys.md: repairing future-dated manifests, and when the phone may sign.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/time_correction.py
"""
from phone_manifest_base import *  # noqa: F403
from vs1_canon import USER, canon, ed, pub, sha, write, xpub

AT, FUTURE = NOW * 1000, NOW * 1000 + 3650 * DAY
M2 = MADE[m2]


def follow(signed, **over):
    """The next manifest: the same content unless `over` says otherwise."""
    f = MADE[signed]
    content = {k: f[k] for k in ("groups", "grants", "phones", "epoch", "ik", "user", "at")}
    return make(**{**content, "prev": sha(signed), "counter": f["counter"] + 1, "change": NONE, "old": None, **over})


def fix(signed, **over):
    return follow(signed, **{"change": CORRECTION, "at": AT, **over})


def review(run, memory):
    """What the owner sees: every future manifest, already pinned or new, then the correction."""
    for signed in run[:-1]:
        memory = after(memory, MADE[signed])
    closing = MADE[run[-1]]
    good = [s for s in memory["recent"] if int(s["signed_at_ms"]) <= closing["at"] + DAY]
    future = [s for s in memory["recent"] if int(s["signed_at_ms"]) > closing["at"] + DAY]
    return {"last_good_ms": good[-1]["signed_at_ms"] if good else "", "steps": future + [change_step(memory["content"], closing)]}


def memory_of(*steps):
    memory = start()
    for signed in steps:
        memory = after(memory, MADE[signed])
    return memory


checks = []


def good(name, run, known=(m1, m2), memory=None, **start_):
    """`known` are the manifests this device accepted one by one, or `memory` what it knows."""
    memory = memory if memory is not None else memory_of(*known)
    end = memory
    for signed in run:
        end = after(end, MADE[signed])
    checks.append({"name": name, "expect": "confirm", **(start_ or {"pin": pin(known[-1], memory)}), "run": [s.hex() for s in run],
                   "next_pin": pin(run[-1], end), "review": review(run, memory)})


def bad(name, reason, run, known=(m1, m2), **start_):
    checks.append({"name": name, "expect": reason, **(start_ or {"pin": chain(*known)}), "run": [s.hex() for s in run]})


NEW = groups(0xD0, 4)
ROTATED = dict(change=ROTATION, epoch=2, old=IK1, ik=IK2, groups=NEW, phones=PHONES2)
m5, G3 = follow(m2, at=FUTURE), uuid.UUID("00000000-0000-4000-8000-0000000000b3")
m6 = follow(m5, at=FUTURE + 5, groups=[M2["groups"][0], (M2["groups"][1][0], 3, xpub(0xE0))], grants=[(G3, sha(b"three"))])
m7 = follow(m6, at=FUTURE + 5, **ROTATED)
m7c = follow(m6, at=FUTURE + 5, **{**ROTATED, "change": FOR_CAUSE})
LONG = [m5]
while len(LONG) < 17:
    LONG.append(follow(LONG[-1]))

# Accepted, always with the owner's question.
good("one future manifest", [m5, fix(m5)])
good("a run with group, grant, phone and identity changes", [m5, m6, m7, fix(m7)])
good("a run that ends with a change for cause", [m5, m6, m7c, fix(m7c)])
good("a run of the longest length", LONG[:16] + [fix(LONG[15])])
good("the device pinned the future manifest", [fix(m5)], (m1, m2, m5))
good("the device pinned part of the run", [m6, m7, fix(m7)], (m1, m2, m5))
good("the device pinned the whole run", [fix(m7)], (m1, m2, m5, m6, m7))
good("the device pinned a run of the longest length", [fix(LONG[15])], (m1, m2, *LONG[:16]))
good("the device started on a future manifest", [fix(m5)], (m5,))
good("correction at the time of the last good manifest", [m5, fix(m5, at=M2["at"])])
good("correction one day ahead of the clock", [m5, fix(m5, at=AT + DAY)])
c1 = fix(m5)
m8 = follow(c1, at=FUTURE)
good("a later run after an earlier correction", [m8, fix(m8)], (m1, m2, m5, c1))
# A device with a correct clock and one that pinned the future manifests must be asked the same question.
SAME = [("one future manifest", "the device pinned the future manifest"),
        ("a run with group, grant, phone and identity changes", "the device pinned part of the run"),
        ("a run of the longest length", "the device pinned a run of the longest length")]
hf = make(**{**PH, "at": FUTURE})
good("future handover", [hf, fix(hf)], memory=OLD_MEMORY, v1_pin=V1PIN)
# A handover's correction may not be dated before the old manifest's counter, which follows the server's clock in
# milliseconds and may lead it by a day.
OLD3 = bytes.fromhex(next(c for c in V1["checks"] if c["name"] == "counter one day ahead of the clock")["signed"])
OLD3_COUNTER = AT + DAY
V1PIN3 = {**V1PIN, "counter": str(OLD3_COUNTER), "manifest_hash": sha(OLD3).hex(), "signed": OLD3.hex()}
hf3 = make(**{**PH, "prev": sha(OLD3), "counter": OLD3_COUNTER + 1, "at": FUTURE})
def fields(encoded):
    out, i = [], 0
    while i < len(encoded):
        n = int.from_bytes(encoded[i:i + 2], "big")
        out.append(encoded[i + 2:i + 2 + n])
        i += 2 + n
    return out


BODY3 = fields(fields(OLD3)[0])
ROWS3 = fields(BODY3[7])
OLD3_GROUPS = [(ROWS3[i].decode(), int.from_bytes(ROWS3[i + 1], "big"), ROWS3[i + 2]) for i in range(0, len(ROWS3), 3)]
MEMORY3 = start(OLD3_GROUPS, [sha(k) for k in [BODY3[5], BODY3[6]] + [g[2] for g in OLD3_GROUPS]],
                before=old_content(BODY3[5], OLD3_GROUPS), floor=OLD3_COUNTER - DAY)
assert BODY3[5] == pub(OLD_IK) and int.from_bytes(BODY3[4], "big") == OLD3_COUNTER
good("future handover corrected to a day before the old counter", [hf3, fix(hf3, at=AT)], memory=MEMORY3, v1_pin=V1PIN3)
bad("future handover corrected to before a day before the old counter", "bad_correction", [hf3, fix(hf3, at=AT - 1)], v1_pin=V1PIN3)
PINNED_HF3 = pin(hf3, after(MEMORY3, MADE[hf3]))
good("the device pinned the future handover", [fix(hf3, at=AT)], memory=after(MEMORY3, MADE[hf3]), pin=PINNED_HF3)
bad("the device pinned the future handover, corrected below the floor", "bad_correction", [fix(hf3, at=AT - 1)], pin=PINNED_HF3)
hf3_next = follow(hf3, at=FUTURE + 5)
AFTER_HF3_NEXT = after(after(MEMORY3, MADE[hf3]), MADE[hf3_next])
PINNED_HF3_NEXT = pin(hf3_next, AFTER_HF3_NEXT)
good("the device pinned the future handover and the next manifest", [fix(hf3_next, at=AT)], memory=AFTER_HF3_NEXT, pin=PINNED_HF3_NEXT)
bad("the device pinned the future handover and the next manifest, corrected below the floor", "bad_correction",
    [fix(hf3_next, at=AT - 1)], pin=PINNED_HF3_NEXT)
bad("the device pinned the future handover, the run brings the next one, corrected below the floor", "bad_correction",
    [hf3_next, fix(hf3_next, at=AT - 1)], pin=PINNED_HF3)
good("the device pinned the future handover, the run brings the next one", [hf3_next, fix(hf3_next, at=AT)],
     memory=after(MEMORY3, MADE[hf3]), pin=PINNED_HF3)
# The first manifest of a handover or first-use run is new too, so it must be future-dated as well.
hin = make(**{**PH, "at": AT})
hin_next = follow(hin, at=FUTURE)
bad("handover run that starts in time", "bad_correction", [hin, hin_next, fix(hin_next)], v1_pin=V1PIN)
gin = make(at=AT - 5000)
gin_next = follow(gin, at=FUTURE)
bad("first-use run that starts in time", "bad_correction", [gin, gin_next, fix(gin_next)], first_use=first())
gf = make(at=FUTURE)
good("future first manifest", [gf, fix(gf)], memory=start(), first_use=first())
bad("first use of a run that starts with a correction", "bad_correction", [c1x := fix(m5), fix(c1x)], first_use=first())
# The correction itself.
for label, over in {"a group key": {"groups": [M2["groups"][0], (M2["groups"][1][0], 3, xpub(0xE0)), M2["groups"][2]]},
                    "a group left out": {"groups": M2["groups"][:1]}, "the grants": {"grants": []}}.items():
    bad(f"correction changes {label}", "bad_correction", [m5, fix(m5, **over)])
    bad(f"correction of a pinned manifest changes {label}", "bad_correction", [fix(m5, **over)], (m1, m2, m5))
bad("correction changes the phone", "bad_correction", [m5, fix(m5, phones=PHONES2)])
bad("correction changes the identity key", "bad_correction", [m5, fix(m5, ik=IK2)])
bad("correction changes the key epoch", "bad_correction", [m5, fix(m5, epoch=2)])
bad("correction with a previous identity key", "malformed", [m5, fix(m5, old=IK2)])
bad("correction before the last good manifest", "bad_correction", [m5, fix(m5, at=M2["at"] - 1)])
bad("correction of a pinned manifest before the last good one", "bad_correction", [fix(m5, at=M2["at"] - 1)], (m1, m2, m5))
bad("correction more than one day ahead of the clock", "clock_ahead", [m5, fix(m5, at=AT + DAY + 1)])
bad("correction without a future manifest", "bad_correction", [fix(m2)])
soon = follow(m2, at=AT + DAY)
bad("correction of a manifest one day ahead", "bad_correction", [soon, fix(soon)])
bad("run that starts with a manifest in time", "bad_correction", [m4f := follow(m2, at=AT), m5f := follow(m4f, at=FUTURE), fix(m5f)])
bad("correction right after a correction", "bad_correction", [fix(c1)], (m1, m2, m5, c1))
bad("second correction a day earlier than the first", "bad_correction", [fix(m8, at=AT - DAY - 1)], (m1, m2, m5, c1, m8))
bad("second correction just before the first", "bad_correction", [fix(m8, at=AT - 1)], (m1, m2, m5, c1, m8))
good("second correction at the time of the first", [fix(m8, at=AT)], (m1, m2, m5, c1, m8))
c1b = fix(m5, at=AT + DAY)
m8b = follow(c1b, at=FUTURE)
bad("second correction that would re-date the first", "bad_correction", [fix(m8b, at=AT - 5000)], (m1, m2, m5, c1b, m8b))
bad("two corrections in one run", "bad_correction", [m5, c1, fix(c1)])
bad("correction inside a run", "bad_correction", [m5, c1, m8, fix(m8)])
bad("older correction again after a newer manifest", "rollback", [c1], (m1, m2, m5, c1, m8))
bad("run without a correction", "bad_correction", [m5, m6])
bad("empty run", "bad_correction", [])
bad("handover run with the correction only", "bad_correction", [fix(hf)], v1_pin=V1PIN)
# Length.
bad("run longer than the cap", "run_too_long", [*LONG, fix(LONG[16])])
bad("pinned run longer than the cap", "run_too_long", [fix(LONG[16])], (m1, m2, *LONG))
bad("pinned and new manifests together longer than the cap", "run_too_long", [*LONG[10:], fix(LONG[16])], (m1, m2, *LONG[:10]))
bad("eighteen manifests", "run_too_long", [m5] * 18)
# The normal rules hold inside the run.
bad("run skips a manifest", "gap", [m6, fix(m6)])
bad("run forks from the pin", "broken_chain", [m5x := follow(m1, at=FUTURE, counter=3), fix(m5x)])
bad("run goes back in time inside", "rollback", [m5, b := follow(m5, at=FUTURE - 1), fix(b)])
bad("run out of order", "gap", [m6, m5, fix(m6)])
bad("run repeats a manifest", "rollback", [m5, m5, fix(m5)])
bad("run repeats the pinned manifest", "rollback", [m5, fix(m5)], (m1, m2, m5))
bad("run brings back an old group key", "key_reuse",
    [k := follow(m2, at=FUTURE, groups=[M2["groups"][0], (M2["groups"][1][0], 3, MADE[m1]["groups"][1][2])]), fix(k)])
bad("run changes the phone without a key change", "phone_changed", [p := follow(m2, at=FUTURE, phones=PHONES2), fix(p)])
bad("run signed by another key", "bad_signature", [w := follow(m2, at=FUTURE, signer_key=IK3), fix(w)])
bad("correction signed by another key", "bad_signature", [m5, fix(m5, signer_key=IK3)])
bad("run rotates without the old key", "bad_cross_signature", [r := follow(m2, at=FUTURE, **{**ROTATED, "cross_key": IK3}), fix(r)])
bad("run of another account", "wrong_user", [u := follow(m2, at=FUTURE, user=OTHER), fix(u)])
bad("run holds an old-format manifest", "downgrade", [OLD, c1])
bad("run damaged", "malformed", [m5[:-1], c1])
bad("correction with another previous hash", "broken_chain", [m5, fix(m5, prev=sha(b"fork"))])


def decide(now, server, last):
    """Rule 1 of docs/phone-keys.md."""
    if now < 1:
        return "unusable", None, []
    if last is not None and last - now > DAY:
        return "repair", None, []
    reasons = ["no_last"] if last is None else ["long_ago"] if now - last > 30 * DAY else []
    if server is None or server < 1:
        reasons.append("server_missing")
    elif abs(now - server) > 600_000:
        reasons.append("server_differs")
    return "ask" if reasons else "sign", max(now, last or 0), reasons


MAX = 2**63 - 1
times = []
for name, now, server, last in [
    ("all agree", AT, AT, AT - 1), ("phone slightly slow", AT, AT, AT + 5), ("last exactly a day ahead", AT, AT, AT + DAY),
    ("last over a day ahead", AT, AT, AT + DAY + 1), ("last exactly 30 days old", AT, AT, AT - 30 * DAY),
    ("last over 30 days old", AT, AT, AT - 30 * DAY - 1), ("server 10 minutes ahead", AT, AT + 600_000, AT),
    ("server over 10 minutes ahead", AT, AT + 600_001, AT), ("server over 10 minutes behind", AT, AT - 600_001, AT),
    ("server 10 minutes behind", AT, AT - 600_000, AT), ("no server time", AT, None, AT), ("server time 0", AT, 0, AT),
    ("server time negative", AT, -MAX - 1, AT), ("server time largest", AT, MAX, AT), ("first manifest", AT, AT, None),
    ("first manifest without a server", AT, None, None), ("long ago and server differs", AT, 1, AT - 31 * DAY),
    ("phone clock 0", 0, AT, AT), ("phone clock negative", -MAX - 1, AT, AT), ("phone clock largest", MAX, AT, AT),
    ("last is the largest time", AT, AT, MAX)]:
    result, at, reasons = decide(now, server, last)
    times.append({"name": name, "now_ms": str(now), "server_ms": "" if server is None else str(server),
                  "last_ms": "" if last is None else str(last), "expect": result, "at_ms": "" if at is None else str(at), "reasons": reasons})

# An ordinary check never accepts a correction, also not at first use.
ordinary = [{"name": "first use of a correction", "signed": c1.hex(), "first_use": first(), "expect": "bad_correction"},
            {"name": "a correction against its pin", "signed": c1.hex(), "pin": chain(m1, m2, m5), "expect": "bad_correction"}]
assert len({c["name"] for c in checks}) == len(checks)
write("time-correction.json", {
    "description": "Time corrections and the signing-time rule, see docs/phone-keys.md. expect: confirm or the refusal.",
    "now_unix": str(NOW), "checks": checks, "same_question": [list(p) for p in SAME + [("a run with group, grant, phone and identity changes", "the device pinned the whole run")]],
    "ordinary": ordinary, "signing_time": times})
print(len(checks), "checks", len(times), "times")
