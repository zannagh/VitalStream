# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/time-correction.json from docs/phone-keys.md: repairing future-dated manifests, and when the phone may sign.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/time_correction.py
"""
from phone_manifest_base import *  # noqa: F403
from vs1_canon import USER, canon, ed, pub, sha, write, xpub

AT, FUTURE = NOW * 1000, NOW * 1000 + 3650 * DAY
GOOD = chain(m1, m2)
M2 = MADE[m2]
SAME2 = {k: M2[k] for k in ("groups", "grants", "phones", "epoch", "ik")}


def follow(signed, **over):
    """The next manifest: the same content unless `over` says otherwise."""
    f = MADE[signed]
    content = {k: f[k] for k in ("groups", "grants", "phones", "epoch", "ik", "user", "at")}
    return make(**{**content, "prev": sha(signed), "counter": f["counter"] + 1, "change": NONE, "old": None, **over})


def fix(signed, **over):
    return follow(signed, **{"change": CORRECTION, "at": AT, **over})


def content(f):
    return {"ik": pub(f["ik"]), "phone": f["phones"][0], "groups": {g: (e, k) for g, e, k in f["groups"]}, "grants": dict(f["grants"])}


NOTHING = {"ik": None, "phone": None, "groups": {}, "grants": {}}
OLD_CONTENT = {**NOTHING, "ik": pub(OLD_IK), "groups": {g: (e, k) for g, e, k in OLD_GROUPS}}


def review(run, before, memory):
    closing, steps = MADE[run[-1]], []
    for signed in run:
        f, now = MADE[signed], content(MADE[signed])
        names = sorted(n for n in {*before["groups"], *now["groups"]} if before["groups"].get(n) != now["groups"].get(n))
        ids = [sorted(str(i) for i in a["grants"] if a["grants"][i] != b["grants"].get(i)) for a, b in ((now, before), (before, now))]
        steps.append({"counter": str(f["counter"]), "signed_at_ms": str(f["at"]), "change": str(f["change"]),
                      "identity_changed": now["ik"] != before["ik"], "phone_changed": now["phone"] != before["phone"],
                      "groups_changed": names, "grants_added": ids[0], "grants_removed": ids[1]})
        before = now
    good = [t for _, t in memory["recent"] if t <= closing["at"] + DAY]
    return {"last_good_ms": str(good[-1]) if good else "", "steps": steps,
            "pinned_future_ms": [str(t) for _, t in memory["recent"] if t > closing["at"] + DAY]}


def memory_of(*steps):
    memory = start()
    for signed in steps:
        memory = after(memory, MADE[signed])
    return memory


checks = []


def good(name, run, known=(m1, m2), before=None, memory=None, **start_):
    """`known` are the manifests this device accepted one by one."""
    memory = memory if memory is not None else memory_of(*known)
    end = memory
    for signed in run:
        end = after(end, MADE[signed])
    checks.append({"name": name, "expect": "confirm", **(start_ or {"pin": pin(known[-1], memory)}), "run": [s.hex() for s in run],
                   "next_pin": pin(run[-1], end), "review": review(run, before or content(MADE[known[-1]]), memory)})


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
good("the device pinned a run of the longest length", [fix(LONG[15])], (m1, m2, *LONG[:16]))
good("the device started on a future manifest", [fix(m5)], (m5,))
good("correction at the time of the last good manifest", [m5, fix(m5, at=M2["at"])])
good("correction one day ahead of the clock", [m5, fix(m5, at=AT + DAY)])
c1 = fix(m5)
m8 = follow(c1, at=FUTURE)
good("a later run after an earlier correction", [m8, fix(m8)], (m1, m2, m5, c1))
hf = make(**{**PH, "at": FUTURE})
good("future handover", [hf, fix(hf)], before=OLD_CONTENT, memory=OLD_MEMORY, v1_pin=V1PIN)
gf = make(at=FUTURE)
good("future first manifest", [gf, fix(gf)], before=NOTHING, memory=start(), first_use=first())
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
bad("second correction", "bad_correction", [fix(c1)], (m1, m2, m5, c1))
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

assert len({c["name"] for c in checks}) == len(checks)
write("time-correction.json", {
    "description": "Time corrections and the signing-time rule, see docs/phone-keys.md. expect: confirm or the refusal.",
    "now_unix": str(NOW), "checks": checks, "signing_time": times})
print(len(checks), "checks", len(times), "times")
