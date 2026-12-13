"""Launch all five built services against a dedicated PostgreSQL database and exercise REST boundaries.
Requires COUPLETRAVEL_SMOKE_POSTGRES; never uses paid providers. Processes are cleaned up on exit.
"""
import json
import os
from pathlib import Path
import subprocess
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[1]
ARTIFACTS = ROOT / "artifacts" / "smoke"
PORTS = {"Gateway": 18080, "BusinessService": 18081, "DatabaseService": 18082, "ExternalGateway": 18083, "AgentService": 18084}
processes = {}
logs = []

def request(path, method="GET", body=None, port=18080, headers=None):
    data = None if body is None else json.dumps(body).encode()
    hdrs = {"Content-Type": "application/json", "X-Correlation-ID": "smoke-run", **(headers or {})}
    req = urllib.request.Request(f"http://127.0.0.1:{port}{path}", data=data, method=method, headers=hdrs)
    try:
        with urllib.request.urlopen(req, timeout=5) as response:
            raw = response.read()
            value = json.loads(raw) if raw and "json" in response.headers.get("Content-Type", "") else raw.decode()
            return response.status, value
    except urllib.error.HTTPError as error:
        raw = error.read()
        return error.code, json.loads(raw) if raw else None

def wait_health(name):
    deadline = time.monotonic() + 40
    while time.monotonic() < deadline:
        if processes[name].poll() is not None:
            raise RuntimeError(f"{name} exited; inspect artifacts/smoke/{name}.log")
        try:
            if request("/health", port=PORTS[name])[0] == 200:
                return
        except (OSError, urllib.error.URLError):
            pass
        time.sleep(.1)
    raise TimeoutError(f"{name} did not become healthy")

def start(name, database, research_mode="Mock"):
    service = ROOT / "src" / f"CoupleTravel.{name}"
    binary = service / "bin" / "Debug" / "net10.0" / f"CoupleTravel.{name}.dll"
    env = os.environ.copy()
    # Force mock configuration even when the parent shell has production provider variables.
    env.update({
        "OpenAI__Mode": "Mock", "OpenAI__ApiKey": "", "OpenAI__Model": "",
        "WebSearch__Mode": "Mock", "WebSearch__ApiKey": "", "Collection__Enabled": "false",
        "Research__Mode": research_mode,
        "ExternalConfigPath": str(ARTIFACTS / "empty-provider.json"),
        "ConnectionStrings__Travel": database,
        "Services__Database": "http://127.0.0.1:18082/",
        "Services__External": "http://127.0.0.1:18083/",
        "ReverseProxy__Clusters__business__Destinations__primary__Address": "http://127.0.0.1:18081/",
        "Worker__LeaseSeconds": "10", "Worker__RenewSeconds": "2",
        "Worker__PollMilliseconds": "100", "WebSearch__MockDelayMilliseconds": "400",
        "Logging__LogLevel__Default": "Warning",
    })
    stream = open(ARTIFACTS / f"{name}.log", "a", encoding="utf-8")
    logs.append(stream)
    processes[name] = subprocess.Popen(["dotnet", str(binary), "--urls", f"http://127.0.0.1:{PORTS[name]}"],
        cwd=service, env=env, stdout=stream, stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
    wait_health(name)

def stop(name, crash=False):
    process = processes[name]
    if crash:
        process.kill()
    else:
        process.terminate()
    process.wait(timeout=10)

def poll_job(job_id, predicate, timeout=30, port=18080):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        code, job = request(f"/api/v1/research/jobs/{job_id}", port=port)
        assert code == 200, (code, job)
        if predicate(job):
            return job
        time.sleep(.5)
    raise TimeoutError(f"Job {job_id} did not reach expected state")

def seed_stored_content():
    """Save invented items as real ones through the internal routes. No provider is called."""
    port = PORTS["DatabaseService"]
    marker = uuid.uuid4().hex
    code, lease = request("/internal/v1/collection/runs", "POST", {"trigger": "Manual", "countries": ["VN"]}, port=port)
    assert code == 200, (code, lease)
    run = f"/internal/v1/collection/runs/{lease['runId']}"
    urls = [f"https://site{i}.example.org/{marker}" for i in range(3)]
    items = [{"url": url, "urlKey": url, "title": f"Smoke Cove guide {i}", "snippet": "A quiet beach.", "isMock": False} for i, url in enumerate(urls)]
    code, saved = request(f"{run}/items", "POST", {"token": lease["token"], "country": "VN", "query": marker, "items": items}, port=port)
    assert code == 200 and saved["added"] == 3, (code, saved)
    code, unread = request("/internal/v1/collection/items/unread?country=VN&limit=200", port=port)
    assert code == 200, (code, unread)
    mine = [item["itemId"] for item in unread if item["url"] in urls]
    notes = [{"itemId": item, "place": "Smoke Cove", "placeKey": "smoke cove", "tags": ["beach", "quiet"], "romance": 0.8,
              "dailyCostUsd": 40, "months": [11], "isMock": False} for item in mine]
    code, result = request(f"{run}/notes", "POST", {"token": lease["token"], "country": "VN", "readItemIds": mine, "blockedItemIds": [], "notes": notes}, port=port)
    assert code == 200 and result["added"] == 3, (code, result)
    # A failed run deletes nothing.
    assert request(f"{run}/finish", "POST", {"token": lease["token"], "succeeded": False, "errorCode": "smoke_seed"}, port=port)[0] == 200

def check_stored_research(database):
    seed_stored_content()
    stop("AgentService")
    start("AgentService", database, research_mode="Stored")
    payload = {"country": "VN", "destination": "Smoke Cove", "budget": 100000, "currency": "INR", "durationDays": 5, "travellers": 3, "preferences": ["beach", "quiet"]}
    runs = []
    for _ in range(2):
        _, accepted = request("/api/v1/research/jobs", "POST", payload)
        job = poll_job(accepted["jobId"], lambda j: j["status"] in ["Completed", "Failed"])
        assert job["status"] == "Completed", job
        runs.append(request(accepted["resultsUrl"])[1])
    first = runs[0]["destinations"]
    assert first == runs[1]["destinations"], "The same data and input gave another result"
    assert not runs[0]["isMock"] and [d["name"] for d in first] == ["Smoke Cove"], first
    # 40 USD for 5 days and 3 travellers, at 88 INR for each USD.
    assert first[0]["estimatedCost"] == 52800, first[0]
    _, missing = request("/api/v1/research/jobs", "POST", {**payload, "destination": "No Such Place"})
    job = poll_job(missing["jobId"], lambda j: j["status"] in ["Completed", "Failed"])
    assert job["status"] == "Failed" and job["errorCode"] == "too_little_content", job
    print("Stored research: same result twice, no mock data, cost for 3 travellers, clear failure without content.")
    check_new_country(payload)

def check_new_country(payload):
    """A country with no data waits for a collection. Mock items never count, so the job then fails clearly."""
    # The Business Service directly: the earlier steps used most of the Gateway rate limit.
    port = PORTS["BusinessService"]
    def search():
        code, accepted = request("/api/v1/research/jobs", "POST", {**payload, "country": "MN", "destination": None}, port=port)
        assert code == 202, (code, accepted)
        return poll_job(accepted["jobId"], lambda j: j["status"] in ["Completed", "Failed"], timeout=60, port=port)
    first, second = search(), search()
    statuses = [[s["status"] for s in job["stages"]] for job in (first, second)]
    assert first["status"] == "Failed" and first["errorCode"] in ["too_little_content", "new_country_limit"], first
    # A database that was used in the last 24 hours starts no second collection.
    if first["errorCode"] == "too_little_content":
        assert second["errorCode"] == "too_little_content" and "WaitingForCollection" not in statuses[1], second
    print(f"New country: first search {statuses[0]}, next search did not wait.")

def main():
    database = os.environ.get("COUPLETRAVEL_SMOKE_POSTGRES")
    if not database:
        raise SystemExit("Set COUPLETRAVEL_SMOKE_POSTGRES to a dedicated PostgreSQL database.")
    ARTIFACTS.mkdir(parents=True, exist_ok=True)
    payload = {"country": "ID", "destination": "Bali", "budget": 2500, "currency": "USD", "durationDays": 7, "preferences": ["beaches", "quiet", "food"]}
    try:
        for name in ["ExternalGateway", "DatabaseService", "AgentService", "BusinessService", "Gateway"]:
            start(name, database)
        assert request("/internal/v1/jobs/claim", "POST", {})[0] == 404
        code, countries = request("/api/v1/countries")
        assert code == 200 and any(c["code"] == "ID" for c in countries), (code, countries)
        assert request("/api/v1/research/jobs", "POST", {"budget": -1})[0] == 400
        assert request("/api/v1/research/jobs", "POST", {**payload, "country": "ZZ"})[0] == 400
        key = str(uuid.uuid4())
        code, accepted = request("/api/v1/research/jobs", "POST", payload, headers={"Idempotency-Key": key})
        assert code == 202, (code, accepted)
        assert request("/api/v1/research/jobs", "POST", payload, headers={"Idempotency-Key": key})[1]["jobId"] == accepted["jobId"]
        job = poll_job(accepted["jobId"], lambda j: j["status"] in ["Completed","Failed"])
        assert job["status"] == "Completed", job
        code, results = request(accepted["resultsUrl"])
        assert code == 200 and len(results["destinations"]) == 4 and results["isMock"], (code, results)
        assert [d["rank"] for d in results["destinations"]] == [1,2,3,4]
        expected = ["Queued","PreparingResearch","DiscoveringDestinations","CollectingSources","EvaluatingSources","RankingDestinations","Completed"]
        assert [s["status"] for s in job["stages"]] == expected, job
        assert all(s["isMock"] for d in results["destinations"] for s in d["evidence"])
        # A collection run stores items. The Gateway has no route to it.
        assert request("/internal/v1/collection/runs", "POST", {})[0] == 404
        code, run = request("/internal/v1/collection/runs", "POST", {"countries": ["TH"]}, port=PORTS["AgentService"])
        # Five fixed questions, and the planned question of the mock model when it is new.
        assert code == 200 and run["status"] == "Succeeded" and run["searches"] >= 5 and run["aiCostUsd"] == 0, (code, run)
        # A database that was used before has no new items, so it has no new notes.
        assert run["itemsAdded"] == 0 or run["notesAdded"] > 0, run
        print(f"Collection run: {run['searches']} searches, {run['itemsAdded']} new items, {run['notesAdded']} notes.")
        # Persisted data remains readable after Database Service restarts.
        stop("DatabaseService")
        start("DatabaseService", database)
        assert request(accepted["resultsUrl"])[0] == 200
        # Kill the actual worker process while a job owns a lease; the replacement must reclaim it.
        _, abandoned = request("/api/v1/research/jobs", "POST", payload)
        poll_job(abandoned["jobId"], lambda j: j["status"] == "CollectingSources")
        stop("AgentService", crash=True)
        start("AgentService", database)
        recovered = poll_job(abandoned["jobId"], lambda j: j["status"] in ["Completed","Failed"], timeout=35)
        assert recovered["status"] == "Completed" and recovered["attempt"] == 2, recovered
        # A terminal cancellation must remain cancelled after the workflow has time to finish.
        _, cancelled = request("/api/v1/research/jobs", "POST", payload)
        assert request(cancelled["statusUrl"] + "/cancel", "POST")[0] == 204
        time.sleep(1)
        assert request(cancelled["statusUrl"])[1]["status"] == "Cancelled"
        assert request(cancelled["resultsUrl"])[0] == 409
        check_stored_research(database)
        code, spec = request("/api/v1/openapi.json")
        assert code == 200 and "/api/v1/research/jobs" in spec["paths"] and "/api/v1/countries" in spec["paths"]
        docs = ROOT / "docs"
        docs.mkdir(exist_ok=True)
        (docs / "openapi.json").write_text(json.dumps(spec, indent=2), encoding="utf-8")
        (ARTIFACTS / "sample-results.json").write_text(json.dumps(results, indent=2), encoding="utf-8")
        print("PASS: five health checks; gateway isolation; validation; idempotency; complete ranked workflow; collection run; database restart; worker crash/lease recovery; cancellation; exported OpenAPI.")
    finally:
        for process in processes.values():
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=5)
        for stream in logs:
            stream.close()

if __name__ == "__main__":
    main()

