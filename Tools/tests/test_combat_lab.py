import copy
from http.client import HTTPConnection
from http.server import ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "combat_lab"))
from server import Config, Lab, find_unity, handler_for, main, prepare_worker, validate_request


def request():
    return {
        "action": "run", "mode": "auto", "seed": 42, "trials": 2, "maxSeconds": 60,
        "attackerFaction": "first", "defenderFaction": "second",
        "attacker": [{"typeId": "cruiser", "count": 1}],
        "defender": [{"typeId": "fighter", "count": 2}],
    }


class CombatLabTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="combat lab ")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.config = Config(self.root / "Unity.exe", self.root / "Content", self.root / "work")

    def lab(self):
        lab = Lab(self.config)
        self.addCleanup(lab.executor.shutdown, wait=True)
        return lab

    def connection(self, lab):
        server = ThreadingHTTPServer(("127.0.0.1", 0), handler_for(lab))
        thread = threading.Thread(target=server.serve_forever)
        thread.start()
        self.addCleanup(server.server_close)
        self.addCleanup(thread.join)
        self.addCleanup(server.shutdown)
        connection = HTTPConnection("127.0.0.1", server.server_port)
        self.addCleanup(connection.close)
        return connection

    def test_unity_discovery_uses_the_system_install_location_and_project_version(self):
        settings = self.root / "ProjectSettings"
        settings.mkdir()
        (settings / "ProjectVersion.txt").write_text("m_EditorVersion: 6000.0.0f1\n")
        installation = self.root / "custom Program Files"
        with patch("server.ROOT", self.root), patch.dict(
                os.environ, {"ProgramFiles": str(installation)}, clear=True):
            self.assertEqual(find_unity(),
                             installation / "Unity/Hub/Editor/6000.0.0f1/Editor/Unity.exe")

    def test_unity_discovery_requests_an_explicit_path_when_unavailable(self):
        with patch.dict(os.environ, {}, clear=True):
            with self.assertRaisesRegex(ValueError, "--unity"):
                find_unity()

    def test_startup_resolves_relative_overrides_without_unity_auto_discovery(self):
        for name in ("editor/Unity.exe", "content/catalog.xml", "build/game.exe"):
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.touch()
        previous = Path.cwd()
        os.chdir(self.root)
        self.addCleanup(os.chdir, previous)
        with (
            patch.object(sys, "argv", [
                "server.py", "--unity", "editor/Unity.exe", "--content", "content",
                "--game", "build/game.exe", "--work-dir", "working directory",
            ]),
            patch("server.find_unity", side_effect=AssertionError("Unexpected auto-discovery")),
            patch("server.Lab") as lab,
            patch("server.ThreadingHTTPServer") as server,
        ):
            server.return_value.serve_forever.side_effect = KeyboardInterrupt
            main()
        config = lab.call_args.args[0]
        self.assertEqual(config.unity, self.root / "editor/Unity.exe")
        self.assertEqual(config.content, self.root / "content")
        self.assertEqual(config.game, self.root / "build/game.exe")
        self.assertEqual(config.work, self.root / "working directory")

    def test_rejects_fractional_boolean_negative_and_excessive_quantities(self):
        for count in (1.5, True, 0, -1, 513):
            with self.subTest(count=count):
                value = request()
                value["attacker"][0]["count"] = count
                with self.assertRaises(ValueError):
                    validate_request(value)
        value = request()
        value["attacker"] = [{"typeId": "a", "count": 300}, {"typeId": "b", "count": 300}]
        with self.assertRaisesRegex(ValueError, "limited"):
            validate_request(value)

    def test_rejects_duplicate_ids_empty_sides_and_invalid_run_controls(self):
        for update in ({"attacker": []}, {"trials": True}, {"seed": -1},
                       {"maxSeconds": 3601}, {"mode": "approximation"},
                       {"attacker": [{"typeId": "a", "count": 1}] * 2}):
            with self.subTest(update=update):
                value = request()
                value.update(update)
                with self.assertRaises(ValueError):
                    validate_request(value)
        self.assertEqual(validate_request(request()), request())
        save = request()
        save.update(action="save", trials="ignored", mode="ignored")
        self.assertEqual(validate_request(save), save)

    def test_worker_excludes_media_preserves_source_and_synchronizes_deletions(self):
        source = self.root / "source"
        for name in ("Assets/Scripts/Content/Code.cs", "Assets/Mods/secret.glb",
                     "Assets/Art/model.glb", "Packages/manifest.json",
                     "ProjectSettings/ProjectSettings.asset"):
            path = source / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("  companyName: Original\n  productName: Original\n")
        config = Config(self.config.unity, self.config.content, self.config.work, source=source)
        worker = prepare_worker(config)
        self.assertTrue((worker / "Assets/Scripts/Content/Code.cs").exists())
        self.assertFalse((worker / "Assets/Mods").exists())
        self.assertFalse((worker / "Assets/Art").exists())
        self.assertIn("Combat Lab Worker", (worker / "ProjectSettings/ProjectSettings.asset").read_text())
        self.assertNotIn("Combat Lab", (source / "ProjectSettings/ProjectSettings.asset").read_text())
        (source / "Assets/Scripts/Content/Code.cs").unlink()
        prepare_worker(config)
        self.assertFalse((worker / "Assets/Scripts/Content/Code.cs").exists())

    def test_worker_refuses_an_existing_unowned_project(self):
        (self.config.work / "unity").mkdir(parents=True)
        with self.assertRaisesRegex(ValueError, "unrecognized"):
            prepare_worker(self.config)

    def test_worker_rejects_recursive_work_directory(self):
        config = Config(self.config.unity, self.config.content, self.root / "Assets" / "lab",
                        source=self.root)
        with self.assertRaisesRegex(ValueError, "outside"):
            prepare_worker(config)

    def test_unity_errors_and_timeout_are_not_success_results(self):
        lab = self.lab()
        cases = [
            (subprocess.CompletedProcess([], 1), {"error": "Missing mod dependency."}),
            (subprocess.CompletedProcess([], 1), {"runs": []}),
            (subprocess.TimeoutExpired("Unity", 1), None),
        ]
        for index, (completion, response) in enumerate(cases):
            job_id = str(index)
            lab.jobs[job_id] = {"id": job_id, "status": "running", "action": "run"}

            def execute(*args, **kwargs):
                if response is not None:
                    (lab.directory(job_id) / "response.json").write_text(json.dumps(response))
                if isinstance(completion, Exception):
                    raise completion
                return completion

            with patch("server.prepare_worker", return_value=self.root), patch("server.subprocess.run", side_effect=execute):
                lab._run(job_id, request())
            self.assertEqual(lab.job(job_id)["status"], "failed")
            self.assertTrue(lab.job(job_id)["error"])

    def test_only_one_job_is_admitted_at_a_time(self):
        lab = self.lab()
        with patch.object(lab.executor, "submit"):
            job_id = lab.submit(request())
            with self.assertRaises(BlockingIOError):
                lab.submit(request())
        self.assertEqual(lab.job(job_id)["status"], "running")

    def test_catalog_default_is_transported_in_json_not_an_empty_unity_argument(self):
        lab = self.lab()
        lab.jobs["transport"] = {"status": "running", "action": "catalog"}

        def execute(command, **kwargs):
            self.assertNotIn("", command)
            source = Path(command[command.index("-combatLabRequest") + 1])
            self.assertEqual(json.loads(source.read_text())["pack"], "")
            Path(command[command.index("-combatLabOutput") + 1]).write_text('{"pack":"default"}')
            return subprocess.CompletedProcess(command, 0)

        with patch("server.prepare_worker", return_value=self.root), patch("server.subprocess.run", side_effect=execute):
            lab._run("transport", {"action": "catalog", "pack": "browser-must-not-choose"})
        self.assertEqual(lab.job("transport")["status"], "complete")

    def test_launch_uses_host_configured_paths_and_the_requested_save(self):
        game = self.root / "game.exe"
        game.touch()
        lab = Lab(Config(self.config.unity, self.config.content, self.config.work, game=game))
        self.addCleanup(lab.executor.shutdown, wait=True)
        lab.jobs["save"] = {"status": "complete", "action": "save", "result": {"file": "battle.sav"}}
        directory = lab.directory("save")
        directory.mkdir(parents=True)
        (directory / "battle.sav").touch()
        process = Mock(pid=1234)
        process.poll.return_value = None
        with patch("server.subprocess.Popen", return_value=process) as launch, patch("server.time.sleep"):
            self.assertEqual(lab.launch("save"), 1234)
        self.assertEqual(launch.call_args.args[0],
                         [str(game), "-contentPath", str(self.config.content), "-saveDirectory", str(directory)])

    def test_http_rejects_foreign_hosts_tokens_origins_and_paths(self):
        lab = self.lab()
        connection = self.connection(lab)
        headers = {"Content-Type": "application/json", "X-Combat-Lab-Token": lab.token}
        for update in ({"Host": "attacker.invalid"}, {"Origin": "http://attacker.invalid"},
                       {"X-Combat-Lab-Token": "bad"}):
            candidate = copy.copy(headers)
            candidate.update(update)
            connection.request("POST", "/api/jobs", json.dumps(request()), candidate)
            response = connection.getresponse()
            self.assertEqual(response.status, 403)
            response.read()
        connection.request("GET", "/api/save/../../file")
        response = connection.getresponse()
        self.assertEqual(response.status, 404)
        response.read()
        connection.request("GET", "/api/config")
        response = connection.getresponse()
        self.assertEqual(json.loads(response.read())["token"], lab.token)
        with patch.object(lab, "submit", return_value="a" * 32):
            connection.request("POST", "/api/jobs", json.dumps(request()), headers)
            response = connection.getresponse()
            self.assertEqual(response.status, 202)
            self.assertEqual(json.loads(response.read())["id"], "a" * 32)

    def test_http_serves_only_artwork_exported_by_the_completed_catalog(self):
        lab = self.lab()
        job_id, filename, unlisted = "a" * 32, "b" * 32 + ".png", "c" * 32 + ".png"
        lab.jobs[job_id] = {
            "status": "complete", "action": "catalog",
            "result": {"factions": [{"units": [{"thumbnail": filename}]}]},
        }
        directory = lab.directory(job_id)
        directory.mkdir(parents=True)
        image = b"\x89PNG\r\n\x1a\nexisting artwork"
        (directory / filename).write_bytes(image)
        (directory / unlisted).write_bytes(b"not catalog artwork")
        connection = self.connection(lab)
        connection.request("GET", f"/api/thumbnail/{job_id}/{filename}")
        response = connection.getresponse()
        self.assertEqual(response.status, 200)
        self.assertEqual(response.getheader("Content-Type"), "image/png")
        self.assertEqual(response.read(), image)
        for path in (f"/api/thumbnail/{job_id}/{unlisted}",
                     f"/api/thumbnail/{job_id}/../request.json"):
            connection.request("GET", path)
            response = connection.getresponse()
            self.assertEqual(response.status, 404)
            response.read()
        lab.jobs[job_id]["action"] = "run"
        connection.request("GET", f"/api/thumbnail/{job_id}/{filename}")
        response = connection.getresponse()
        self.assertEqual(response.status, 404)
        response.read()


if __name__ == "__main__":
    unittest.main()
