"""Local web host for the production Unity combat-lab batch bridge."""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import threading
import time
from typing import Any
import uuid
import webbrowser


ROOT = Path(__file__).resolve().parents[2]
PAGE = Path(__file__).with_name("index.html")
MAX_BODY = 128 * 1024
EXCLUDED_ASSETS = {
    "Art", "Content", "GameIcon", "Mods", "Prefabs", "Resources", "Scenes",
    "StreamingAssets", "TextMesh Pro",
}


@dataclass(frozen=True)
class Config:
    unity: Path
    content: Path
    work: Path
    pack: str = ""
    game: Path | None = None
    timeout: int = 1200
    source: Path = ROOT


def validate_request(value: object) -> dict[str, Any]:
    if not isinstance(value, dict):
        raise ValueError("A JSON object is required.")
    if value.get("action") == "catalog":
        return {"action": "catalog"}
    if value.get("action") not in ("run", "save"):
        raise ValueError("Unknown action.")
    for key in ("attackerFaction", "defenderFaction"):
        if not isinstance(value.get(key), str) or not value[key]:
            raise ValueError(f"{key} is required.")
    if value["attackerFaction"] == value["defenderFaction"]:
        raise ValueError("Choose different factions.")
    for key in ("attacker", "defender"):
        items = value.get(key)
        if not isinstance(items, list) or not 1 <= len(items) <= 512:
            raise ValueError("Select at least one unit on each side (maximum 512).")
        seen = set()
        total = 0
        for item in items:
            if not isinstance(item, dict) or not isinstance(item.get("typeId"), str):
                raise ValueError("Each selection needs a unit typeId.")
            if not item["typeId"] or item["typeId"] in seen:
                raise ValueError("Unit typeIds must be present and unique.")
            seen.add(item["typeId"])
            count = item.get("count")
            if type(count) is not int or not 1 <= count <= 512:
                raise ValueError("Counts must be integers between 1 and 512.")
            total += count
        if total > 512:
            raise ValueError("Each side is limited to 512 ships/squadrons.")
    bounds = {"seed": (0, 2147483647)}
    if value["action"] == "run":
        bounds.update(trials=(1, 100), maxSeconds=(1, 3600))
        if value.get("mode") not in ("auto", "tactical"):
            raise ValueError("Choose auto or tactical mode.")
    for key, (minimum, maximum) in bounds.items():
        number = value.get(key)
        if type(number) is not int or not minimum <= number <= maximum:
            raise ValueError(f"{key} must be an integer between {minimum} and {maximum}.")
    return value


def prepare_worker(config: Config) -> Path:
    """Synchronize source only; never let Unity import the installed mod directory."""
    for tree in ("Assets", "Packages", "ProjectSettings"):
        if config.work.resolve().is_relative_to((config.source / tree).resolve()):
            raise ValueError("The work directory must be outside Assets, Packages and ProjectSettings.")
    worker = config.work / "unity"
    marker = worker / ".combat-lab-worker"
    identity = str(config.source.resolve())
    if worker.exists() and (not marker.is_file() or marker.read_text() != identity):
        raise ValueError(f"Refusing to modify an unrecognized worker directory: {worker}")
    worker.mkdir(parents=True, exist_ok=True)
    marker.write_text(identity)
    manifest_path = worker / ".combat-lab-inputs.json"
    stored = json.loads(manifest_path.read_text()) if manifest_path.exists() else []
    if not isinstance(stored, list) or not all(isinstance(item, str) for item in stored):
        raise ValueError("The worker input manifest must be a list of relative paths.")
    previous = set(stored)
    current: set[str] = set()
    for tree in ("Assets", "Packages", "ProjectSettings"):
        source = config.source / tree
        for parent, directories, filenames in os.walk(source):
            if Path(parent) == source and tree == "Assets":
                directories[:] = [name for name in directories if name not in EXCLUDED_ASSETS]
            for name in filenames:
                if Path(parent) == source and tree == "Assets" and name.removesuffix(".meta") in EXCLUDED_ASSETS:
                    continue
                path = Path(parent) / name
                relative = path.relative_to(config.source)
                key = str(relative)
                current.add(key)
                destination = worker / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                if (not destination.exists()
                        or path.stat().st_mtime_ns != destination.stat().st_mtime_ns
                        or path.stat().st_size != destination.stat().st_size):
                    shutil.copy2(path, destination)
    for key in previous - current:
        target = worker / key
        if not target.resolve().is_relative_to(worker.resolve()):
            raise ValueError("Invalid worker manifest path.")
        target.unlink(missing_ok=True)
    manifest_path.write_text(json.dumps(sorted(current)))
    settings = worker / "ProjectSettings" / "ProjectSettings.asset"
    text = settings.read_text(encoding="utf-8")
    text = re.sub(r"(?m)^  companyName:.*$", "  companyName: CombatLab", text)
    text = re.sub(r"(?m)^  productName:.*$", "  productName: Combat Lab Worker", text)
    if settings.read_text(encoding="utf-8") != text:
        settings.write_text(text, encoding="utf-8")
    return worker


class Lab:
    def __init__(self, config: Config):
        self.config = config
        self.token = secrets.token_urlsafe(32)
        self.lock = threading.Lock()
        self.jobs: dict[str, dict[str, Any]] = {}
        self.executor = ThreadPoolExecutor(max_workers=1)

    def submit(self, request: object) -> str:
        validated = validate_request(request)
        with self.lock:
            if any(job["status"] == "running" for job in self.jobs.values()):
                raise BlockingIOError("A Unity job is already running. Please wait.")
            job_id = uuid.uuid4().hex
            self.jobs[job_id] = {"id": job_id, "status": "running", "action": validated["action"]}
            self.executor.submit(self._run, job_id, validated)
        return job_id

    def job(self, job_id: str) -> dict[str, Any]:
        with self.lock:
            return dict(self.jobs[job_id])

    def directory(self, job_id: str) -> Path:
        self.job(job_id)
        return self.config.work / "jobs" / job_id

    def _run(self, job_id: str, request: dict[str, Any]) -> None:
        directory = self.config.work / "jobs" / job_id
        try:
            directory.mkdir(parents=True)
            worker = prepare_worker(self.config)
            source = directory / "request.json"
            response = directory / "response.json"
            source.write_text(json.dumps({**request, "pack": self.config.pack}), encoding="utf-8")
            command = [
                str(self.config.unity), "-batchmode", "-nographics",
                "-projectPath", str(worker), "-executeMethod", "CombatLabBatch.Run",
                "-contentPath", str(self.config.content),
                "-combatLabRequest", str(source), "-combatLabOutput", str(response),
                "-logFile", str(directory / "worker.log"),
            ]
            completed = subprocess.run(
                command, cwd=worker, timeout=self.config.timeout,
                stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT, check=False,
            )
            result = json.loads(response.read_text(encoding="utf-8")) if response.exists() else None
            if completed.returncode != 0 or result is None or "error" in result:
                detail = result.get("error") if isinstance(result, dict) else None
                raise RuntimeError(detail or f"Unity failed with exit code {completed.returncode}. See worker log.")
            with self.lock:
                self.jobs[job_id].update(status="complete", result=result)
        except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
            with self.lock:
                self.jobs[job_id].update(status="failed", error=str(error))

    def save_path(self, job_id: str) -> Path:
        job = self.job(job_id)
        if job["status"] != "complete" or job["action"] != "save":
            raise ValueError("Generate a save successfully first.")
        filename = job["result"]["file"]
        if Path(filename).name != filename or not filename.endswith(".sav"):
            raise ValueError("Invalid generated save filename.")
        path = self.directory(job_id) / filename
        if not path.is_file():
            raise FileNotFoundError("The generated save is missing.")
        return path

    def launch(self, job_id: str) -> int:
        path = self.save_path(job_id)
        game = self.config.game
        if game is None or not game.is_file():
            raise ValueError("Start the host with --game pointing to the game executable.")
        with (path.parent / "game.log").open("ab") as log:
            process = subprocess.Popen(
                [str(game), "-contentPath", str(self.config.content),
                 "-saveDirectory", str(path.parent)],
                cwd=game.parent, stdout=log, stderr=subprocess.STDOUT,
            )
        time.sleep(0.5)
        if process.poll() is not None:
            raise RuntimeError(f"The game exited during startup ({process.returncode}).")
        return process.pid

    def thumbnail_path(self, job_id: str, filename: str) -> Path:
        job = self.job(job_id)
        if (job["status"] != "complete" or job["action"] != "catalog"
                or not re.fullmatch(r"[a-f0-9]{32}\.(png|jpe?g)", filename)
                or not any(unit.get("thumbnail") == filename
                           for faction in job["result"]["factions"]
                           for unit in faction["units"])):
            raise FileNotFoundError("Thumbnail not found in this catalog.")
        return self.directory(job_id) / filename


def handler_for(lab: Lab) -> type[BaseHTTPRequestHandler]:
    class Handler(BaseHTTPRequestHandler):
        def respond(self, status: int, value: object) -> None:
            self.send_bytes(status, json.dumps(value).encode(), "application/json")

        def send_bytes(self, status: int, body: bytes, kind: str) -> None:
            self.send_response(status)
            self.send_header("Content-Type", kind)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(body)

        def trusted_host(self) -> bool:
            server = self.server
            return isinstance(server, ThreadingHTTPServer) and self.headers.get("Host") in {
                f"127.0.0.1:{server.server_port}",
                f"localhost:{server.server_port}",
            }

        def do_GET(self) -> None:
            if not self.trusted_host():
                self.respond(403, {"error": "Only local browser requests are allowed."})
                return
            try:
                if self.path == "/":
                    self.send_bytes(200, PAGE.read_bytes(), "text/html; charset=utf-8")
                elif self.path == "/api/config":
                    self.respond(200, {"token": lab.token, "gameAvailable": lab.config.game is not None})
                elif match := re.fullmatch(r"/api/jobs/([a-f0-9]{32})", self.path):
                    self.respond(200, lab.job(match[1]))
                elif match := re.fullmatch(r"/api/save/([a-f0-9]{32})", self.path):
                    self.send_bytes(200, lab.save_path(match[1]).read_bytes(), "application/octet-stream")
                elif match := re.fullmatch(r"/api/thumbnail/([a-f0-9]{32})/([a-f0-9]{32}\.(?:png|jpe?g))", self.path):
                    path = lab.thumbnail_path(match[1], match[2])
                    self.send_bytes(200, path.read_bytes(),
                                    "image/png" if path.suffix == ".png" else "image/jpeg")
                elif match := re.fullmatch(r"/api/log/([a-f0-9]{32})", self.path):
                    with (lab.directory(match[1]) / "worker.log").open("rb") as log:
                        log.seek(0, 2)
                        log.seek(max(0, log.tell() - 65536))
                        self.send_bytes(200, log.read(), "text/plain; charset=utf-8")
                else:
                    self.respond(404, {"error": "Not found."})
            except (KeyError, FileNotFoundError):
                self.respond(404, {"error": "Job or file not found."})
            except ValueError as error:
                self.respond(400, {"error": str(error)})

        def do_POST(self) -> None:
            origin = self.headers.get("Origin")
            expected_origin = f"http://{self.headers.get('Host')}"
            if (not self.trusted_host()
                    or (origin is not None and origin != expected_origin)
                    or self.headers.get("X-Combat-Lab-Token") != lab.token):
                self.respond(403, {"error": "Invalid local request token or origin."})
                return
            try:
                length = int(self.headers.get("Content-Length", "0"))
                if not 0 < length <= MAX_BODY:
                    raise ValueError("Request body must be between 1 and 131072 bytes.")
                if self.headers.get_content_type() != "application/json":
                    raise ValueError("Content-Type must be application/json.")
                value = json.loads(self.rfile.read(length))
                if self.path == "/api/jobs":
                    self.respond(202, {"id": lab.submit(value)})
                elif self.path == "/api/launch":
                    if not isinstance(value, dict) or not isinstance(value.get("jobId"), str):
                        raise ValueError("jobId is required.")
                    self.respond(200, {"pid": lab.launch(value["jobId"]),
                                       "message": "In the game choose Load Game, then the Combat Lab save."})
                else:
                    self.respond(404, {"error": "Not found."})
            except BlockingIOError as error:
                self.respond(409, {"error": str(error)})
            except (ValueError, KeyError) as error:
                self.respond(400, {"error": str(error)})
            except (OSError, RuntimeError) as error:
                self.respond(500, {"error": str(error)})

    return Handler


def find_unity() -> Path:
    program_files = os.environ.get("ProgramFiles")
    if not program_files:
        raise ValueError("Cannot locate Unity Hub automatically; provide --unity with the editor executable path.")
    version_file = ROOT / "ProjectSettings" / "ProjectVersion.txt"
    match = re.search(r"m_EditorVersion: (\S+)", version_file.read_text())
    if match is None:
        raise ValueError(f"No Unity version found in {version_file}")
    version = match.group(1)
    return Path(program_files) / "Unity" / "Hub" / "Editor" / version / "Editor" / "Unity.exe"


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", type=Path, help="Unity editor executable; defaults to Unity Hub under Windows Program Files.")
    parser.add_argument("--content", type=Path, default=ROOT / "Assets" / "Content")
    parser.add_argument("--pack", default="", help="Pack/mod ID; defaults to catalog's active pack.")
    parser.add_argument("--game", type=Path, help="Optional Windows game executable.")
    parser.add_argument("--work-dir", type=Path, default=ROOT / ".combat-lab")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--timeout", type=int, default=1200, help="Unity wall-clock timeout in seconds.")
    parser.add_argument("--open-browser", action="store_true", help="Open the local frontend on startup.")
    args = parser.parse_args()
    if args.unity is None:
        try:
            args.unity = find_unity()
        except ValueError as error:
            parser.error(str(error))
    for path in (args.unity, args.content / "catalog.xml"):
        if not path.is_file():
            parser.error(f"Required file not found: {path}")
    if args.game is not None and not args.game.is_file():
        parser.error(f"Game executable not found: {args.game}")
    if not 1 <= args.port <= 65535 or args.timeout < 1:
        parser.error("Provide a valid port and a positive timeout.")
    config = Config(args.unity.resolve(), args.content.resolve(), args.work_dir.resolve(),
                    args.pack, args.game.resolve() if args.game else None, args.timeout)
    lab = Lab(config)
    server = ThreadingHTTPServer(("127.0.0.1", args.port), handler_for(lab))
    print(f"Combat Lab: http://127.0.0.1:{args.port}", flush=True)
    print("The first catalog load prepares and compiles an isolated Unity worker.", flush=True)
    if args.open_browser and not webbrowser.open(f"http://127.0.0.1:{args.port}"):
        print("Could not open a browser automatically; use the URL above.", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        print("\nStopping after the current Unity job finishes.", flush=True)
    finally:
        server.server_close()
        lab.executor.shutdown(wait=True)


if __name__ == "__main__":
    main()
