"""Probe the real database authorization path ONLY against a separately paused localhost backend."""
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import HTTPCookieProcessor, Request, build_opener
import json

ROOT = Path(__file__).resolve().parent
BASE = "http://127.0.0.1:5010"  # Never send these test submissions to the user's live instance.
client = build_opener(HTTPCookieProcessor(CookieJar()))


def call(path, payload=None, csrf=None):
    headers = {"Content-Type": "application/json"}
    if csrf:
        headers["X-XSRF-TOKEN"] = csrf
    request = Request(BASE + path, data=None if payload is None else json.dumps(payload).encode(), headers=headers)
    with client.open(request, timeout=15) as response:
        return json.load(response)


if __name__ == "__main__":
    initial = call("/v1/metrics/clinical")
    assert initial["killSwitches"]["pauseAllExtractions"] is True, "Refusing submissions: backend is not paused"
    assert initial["counters"]["foundryInvocations"] == initial["counters"]["onnxInvocations"] == 0
    call("/api/v1/emr/auth/dev-session", {})
    csrf = call("/api/v1/emr/auth/csrf")["token"]
    dataset = json.loads((ROOT / "seed.json").read_text(encoding="utf-8"))
    verified = 0
    for patient in dataset["patients"]:
        for original in patient["encounters"]:
            identity = {"uhid": patient["uhid"], "opNumber": original["opNumber"], "opNoteId": original["opNoteId"]}
            source = call("/api/v1/emr/clinical-workspace/recommendations?" + urlencode(identity))
            assert source["sourceHash"] == original["sourceHash"]
            identity.update(sourceHash=source["sourceHash"], sourceVersion=source["sourceVersion"])
            try:
                call("/api/v1/emr/clinical-workspace/extract", identity, csrf)
                raise AssertionError("Paused backend unexpectedly completed an extraction")
            except HTTPError as error:
                result = json.load(error)
                assert error.code == 503 and result["code"] == "EXTRACTION_PAUSED_BY_OPERATOR", result
            verified += 1
    metrics = call("/v1/metrics/clinical")
    assert verified == 53
    assert metrics["killSwitches"]["pauseAllExtractions"] is True
    assert metrics["counters"]["foundryInvocations"] == metrics["counters"]["onnxInvocations"] == 0
    assert metrics["counters"]["killSwitchBlocks"] == 53
    result = {"verifiedSyntheticNotes": verified, "passedCloudAuthorizationGate": True,
              "processingStoppedByPauseKillSwitch": True, "foundryInvocations": 0, "onnxInvocations": 0,
              "realHospitalCloudApprovalEnabled": False}
    (ROOT / "cloud-gate-verification.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print("All 53 stored synthetic notes passed authorization; the pause kill switch stopped every submission before inference.")
    print("Foundry invocations: 0. ONNX invocations: 0.")
