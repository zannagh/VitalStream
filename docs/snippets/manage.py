"""Sets up VitalStream webhooks with a management key.

The management key is read from VITALSTREAM_MANAGEMENT_KEY. The account's phone holds the group keys: a webhook is made
without any and sends nothing until the owner approves it on the phone. --agent-key is still accepted and no longer used.
"""
import argparse, base64, json, os, urllib.request, uuid


def seal_for(keys, public_key_text):
    """The key part of a new webhook's body: no wraps, as the phone holds the keys (awaitsPhone). Any other answer is
    refused before anything is made."""
    if len(base64.b64decode(public_key_text)) != 32:
        raise SystemExit("The receiver's public key is not 32 bytes.")
    if not keys.get("awaitsPhone"):
        raise SystemExit("The server does not say that the account's phone holds the keys; this script makes webhooks only for such accounts.")
    return {"credentialId": str(uuid.uuid4()), "wraps": []}


def call(server, method, path, body=None):
    request = urllib.request.Request(
        f"{server}/api/v1/webhooks{path}", method=method, data=None if body is None else json.dumps(body).encode(),
        headers={"Authorization": "Bearer " + os.environ["VITALSTREAM_MANAGEMENT_KEY"], "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.loads(response.read() or b"null")


def create(server, name, url, public_key, groups, location_events=None):
    sealed = seal_for(call(server, "GET", "/keys"), public_key)
    choice = {"locationEvents": location_events} if location_events else {}
    return call(server, "POST", "", {"name": name, "url": url, "publicKey": public_key, "groups": groups, **choice, **sealed})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Create a webhook. The signing secret goes to a file, not to the screen.")
    for option in ("server", "name", "url", "public-key", "groups", "secret-file"):
        parser.add_argument("--" + option, required=True)
    parser.add_argument("--agent-key", help="No longer used: the phone holds the keys")
    parser.add_argument("--location-events", help="With the location group: visit,move,track; visit,move when left out")
    args = parser.parse_args()
    events = args.location_events.split(",") if args.location_events else None
    with os.fdopen(os.open(args.secret_file, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as secret_file:
        made = create(args.server, args.name, args.url, args.public_key, args.groups.split(","), events)
        secret_file.write(made["secret"] + "\n")
    print(made["id"])
    if made.get("awaitsPhone"):
        print("It sends nothing until the owner approves it in VitalStream on their phone.")
