"""Read back every seeded encounter through the real authenticated API. Never invoke extraction."""
from hashlib import sha256
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import HTTPCookieProcessor, Request, build_opener
import json

ROOT = Path(__file__).resolve().parent
BASE = "http://127.0.0.1:5000"
dataset = json.loads((ROOT / "seed.json").read_text(encoding="utf-8"))
client = build_opener(HTTPCookieProcessor(CookieJar()))


def get(path):
    with client.open(BASE + path, timeout=15) as response:
        return json.load(response)


if __name__ == "__main__":
    anonymous = build_opener()
    try:
        anonymous.open(BASE + "/api/v1/emr/clinical-workspace/patients?uhid=SYN-UHID-001", timeout=10)
        raise AssertionError("Anonymous patient access was unexpectedly allowed")
    except HTTPError as error:
        assert error.code == 401, f"Unexpected anonymous response: {error.code}"
    with client.open(Request(BASE + "/api/v1/emr/auth/dev-session", data=b"{}", headers={"Content-Type": "application/json"}), timeout=15) as response:
        doctor = json.load(response)
    found = []
    for patient in dataset["patients"]:
        result = get("/api/v1/emr/clinical-workspace/patients?" + urlencode({"uhid": patient["uhid"]}))
        assert result["uhid"] == patient["uhid"]
        assert len(result["visits"]) == len(patient["encounters"])
        expected = {n["opNoteId"]: n for n in patient["encounters"]}
        assert {n["opNoteId"] for n in result["visits"]} == set(expected)
        for visit in result["visits"]:
            note = get("/api/v1/emr/clinical-workspace/recommendations?" + urlencode({
                "uhid": patient["uhid"], "opNumber": visit["opNumber"], "opNoteId": visit["opNoteId"],
            }))
            original = expected[visit["opNoteId"]]
            assert note["uhid"] == patient["uhid"]
            assert note["opNumber"] == original["opNumber"]
            assert note["opNoteId"] == original["opNoteId"]
            assert note["recommendations"] == original["recommendations"]
            assert note["sourceHash"] == original["sourceHash"] == sha256(note["recommendations"].encode()).hexdigest().upper()
            assert note["sourceVersion"] == note["sourceHash"]
        found.append({"uhid": patient["uhid"], "opEncounters": len(result["visits"])})
    assert len(found) == 15 and sum(p["opEncounters"] for p in found) == 53
    wrong = dataset["patients"][1]["encounters"][0]
    try:
        get("/api/v1/emr/clinical-workspace/recommendations?" + urlencode({
            "uhid": dataset["patients"][0]["uhid"], "opNumber": wrong["opNumber"], "opNoteId": wrong["opNoteId"],
        }))
        raise AssertionError("Cross-patient encounter access was unexpectedly allowed")
    except HTTPError as error:
        assert error.code == 404
    for invalid_uhid in ("SYN-UHID-999", "SYN-UHID-001' OR 1=1 --"):
        try:
            get("/api/v1/emr/clinical-workspace/patients?" + urlencode({"uhid": invalid_uhid}))
            raise AssertionError("Invalid patient lookup unexpectedly succeeded")
        except HTTPError as error:
            assert error.code == 404
    summary = {"datasetId": dataset["datasetId"], "verifiedThrough": BASE,
               "patients": found, "sourceRecommendationsVerified": 53,
               "anonymousAccessBlocked": True, "crossPatientAccessBlocked": True,
               "invalidAndInjectionLookupsBlocked": True, "extractionRequestsSent": 0,
               "hospitalRecordsModified": False}
    (ROOT / "verification.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print("Verified 15 searchable UHIDs and all 53 recommendations through the real authenticated backend.")
    print("Anonymous, invalid, SQL-injection and cross-patient lookups denied. Extraction requests sent: 0.")
