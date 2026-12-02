"""Fetches sealed records from the VitalStream API and opens them here. Needs receiver.py next to it."""
import json, urllib.parse, urllib.request

from receiver import open_records


def get(base, token, path, **query):
    query = {k: v for k, v in query.items() if v is not None}
    url = f"{base}/api/v1/{path}" + ("?" + urllib.parse.urlencode(query) if query else "")
    request = urllib.request.Request(url, headers={"Authorization": f"Bearer {token}"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def samples(base, token, private_key, sample_type, from_us=None, to_us=None):
    """Yields (record, payload) for all samples of one type; the payload is None when there is nothing to open."""
    cursor = None
    while True:
        page = get(base, token, "samples", type=sample_type, fromUs=from_us, toUs=to_us, limit=500, cursor=cursor)
        yield from open_records(private_key, page)
        cursor = page["nextCursor"]
        if not cursor:
            return
