import json
import sys
import urllib.request
from urllib.error import HTTPError

mode, address, statefile = sys.argv[1:]
def request(path, method="GET", decode=True):
    req = urllib.request.Request(address + path, method=method)
    with urllib.request.urlopen(req, timeout=10) as r:
        return json.load(r) if decode else r.read().decode().strip()

def ensure(condition, message):
    if not condition:
        raise RuntimeError(message)

ensure(request("/health", decode=False) == "OK", "Unexpected health response")
if mode == "write":
    entries = {}
    ensure(request("/api/events") == [], "Fresh DB unexpectedly contains events")
    for action, state in [("connect", "ready"), ("run", "passed"), ("fault", "failed"), ("reset", "idle")]:
        result = request("/api/actions/" + action, "POST")
        ensure(result.get("state") == state, "Wrong state for " + action)
        entries[result["id"]] = state
    ensure(len(entries) == 4, "Expected four distinct IDs")
    try:
        request("/api/actions/unknown", "POST")
        raise RuntimeError("Unknown input was accepted")
    except HTTPError as e:
        ensure(e.code == 400, f"Expected HTTP 400, got {e.code}")
    with open(statefile, "w", encoding="utf-8") as file:
        json.dump(entries, file)
elif mode == "verify":
    with open(statefile, encoding="utf-8") as file:
        entries = json.load(file)
else:
    raise ValueError(f"Unknown check mode: {mode}")
observed = request("/api/events")
ensure(len(observed) == 4, "Expected exactly four journal rows")
ensure({x["id"]: x["state"] for x in observed} == entries, "IDs and states differ from the original response")
print("OK:", mode, "- health, four unique records and states verified")

