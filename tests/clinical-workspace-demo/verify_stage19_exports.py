"""Read-only route/policy check against the Development synthetic workspace. Never submit extraction."""
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import HTTPCookieProcessor, Request, build_opener
import json

base = "http://127.0.0.1:5000"
root = Path(__file__).resolve().parents[2]
client = build_opener(HTTPCookieProcessor(CookieJar()))


def request(path, **kwargs):
    try:
        with client.open(Request(base + path, **kwargs), timeout=15) as response:
            return response.status, response.read(), response.headers
    except HTTPError as error:
        return error.code, error.read(), error.headers


status, _, _ = request("/api/v1/emr/auth/dev-session", data=b"{}", headers={"Content-Type": "application/json"})
assert status == 200, "Development loopback clinician session unavailable"
workspace = "/api/v1/emr/clinical-workspace"
identity = {"uhid": "SYN-UHID-001", "opNumber": "SYN-OP-001-03", "opNoteId": "SYN-NOTE-001-03"}
status, body, _ = request(workspace + "/recommendations?" + urlencode(identity))
assert status == 200
source = json.loads(body)
assert source["recommendations"].startswith("SYNTHETIC DEVELOPMENT RECORD - NOT A REAL PATIENT.")
identity.update({"sourceHash": source["sourceHash"], "sourceVersion": source["sourceVersion"]})
query = {**identity, "extractionId": "00000000-0000-0000-0000-000000000000", "format": "pdf"}
status, body, headers = request(workspace + "/export?" + urlencode(query))
assert status == 400 and json.loads(body)["code"] == "EXPORT_FORMAT_INVALID"
assert "no-store" in headers.get("Cache-Control", "")
query["format"] = "json"
status, _, _ = request(workspace + "/export?" + urlencode(query))
assert status == 404, "An unrelated extraction identity must be denied"
query["sourceHash"] = "changed"
status, body, _ = request(workspace + "/export?" + urlencode(query))
assert status == 409 and json.loads(body)["code"] == "SOURCE_CHANGED"
report = {"syntheticOnly": True, "invalidFormat": 400, "unknownExtraction": 404, "changedSource": 409,
          "secureNoStoreHeader": True, "extractionRequestsSent": 0, "downloadBodiesSaved": 0}
(root / "docs/stage19-evidence/local-route-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
print("Stage 19 local export route verified: format, association, source-version and no-store checks pass. Extraction requests: 0.")
