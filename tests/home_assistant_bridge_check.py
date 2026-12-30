"""Exercise the real headless host and the HA HTTP adapter with isolated data."""
import asyncio
import importlib.util
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import wave

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "artifacts/ha-python-deps"))
import aiohttp
spec = importlib.util.spec_from_file_location("cratebase_api", ROOT / "home-assistant/custom_components/cratebase/api.py")
api = importlib.util.module_from_spec(spec)
spec.loader.exec_module(api)

async def check(base, key):
    async with aiohttp.ClientSession() as session:
        client = api.CratebaseClient(session, base + "/web/", key)
        state = await client.state()
        assert state["trackId"] is None and state["volumeAvailable"] is False
        catalog = await client.catalog()
        assert any(t["key"] == "dark" for t in catalog["tags"])
        root = await client.browse()
        folder = next(i for i in root["items"] if i["title"].endswith("Music"))
        page = await client.browse(folder["id"])
        assert len(page["items"]) == 50 and page["total"] == 55 and page["next"]
        following = await client.browse(page["next"])
        assert len(following["items"]) == 5
        assert not {i["id"] for i in page["items"]}.intersection(i["id"] for i in following["items"])
        found = await client.browse(folder["id"], "Song 054")
        assert len(found["items"]) == 1 and "054" in found["items"][0]["title"]
        playing = await client.play(found["items"][0]["id"])
        assert playing["playing"] and playing["trackId"]
        paused = await client.control("pause")
        assert not paused["playing"]
        tagged = await client.control("tag", field="dark", trackId=paused["trackId"])
        assert next(t for t in tagged["tags"] if t["key"] == "dark")["own"]
        try:
            await client.control("tag", field="dark", trackId=999999)
        except api.CratebaseError:
            pass
        else:
            raise AssertionError("Stale track ID was accepted")
        link = await client.invitation()
        assert "#join=" in link["invitation"]
        assert key not in json.dumps(state) and key not in json.dumps(catalog)
        wrong = api.CratebaseClient(session, base, "wrong")
        try:
            await wrong.state()
        except api.CratebaseAuthError:
            pass
        else:
            raise AssertionError("Missing owner authentication")
        response = await session.post(base + "/api/home-assistant/control", json={"action": "delete"}, headers={"Authorization": "Bearer " + key})
        assert response.status == 400
        response = await session.get(base + "/api/home-assistant/library")
        assert response.status == 401
        try:
            await client.control("volume_set", value=50)
        except api.CratebaseError:
            pass
        else:
            raise AssertionError("A headless host claimed it could change a nonexistent local output")
        for invalid in ["file:///etc/passwd", "http://user:pass@localhost", "http://localhost/private", "http://localhost/?key=secret"]:
            try:
                api.normalize_url(invalid)
            except ValueError:
                continue
            raise AssertionError("Unsafe configuration URL accepted")
        print("PASS: real headless server, owner authentication, folder navigation, 50-item paging, search, shared-room playback, pause, own tags, stale-ID rejection and private PC invitation")

with tempfile.TemporaryDirectory(prefix="cratebase-ha-check-") as directory:
    data = Path(directory)
    music = data / "Music"
    music.mkdir()
    for i in range(55):
        with wave.open(str(music / f"Song {i:03}.wav"), "wb") as audio:
            audio.setparams((1, 2, 8000, 0, "NONE", "not compressed"))
            audio.writeframes(bytes(8000 * 2 * 60))
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    base = f"http://127.0.0.1:{port}"
    key = "H" * 64
    options = data / "options.json"
    options.write_text(json.dumps({"name": "HA fixture", "public_address": base, "api_key": key,
        "storage_path": str(data / "Collection"), "music_folders": [str(music)], "port": port}))
    env = {**os.environ, "CRATEBASE_DATA": str(data / "data")}
    with (data / "server.log").open("w") as log:
        process = subprocess.Popen(["dotnet", str(ROOT / "artifacts/home-assistant/server/Cratebase.HomeServer.dll"), "--options", str(options)], env=env, stdout=log, stderr=log)
        try:
            deadline = time.monotonic() + 30
            while True:
                try:
                    request = urllib.request.Request(base + "/api/home-assistant/library?search=Song", headers={"Authorization": "Bearer " + key})
                    with urllib.request.urlopen(request, timeout=1) as response:
                        if json.load(response)["total"] == 55:
                            break
                except (OSError, ValueError):
                    pass
                if process.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError((data / "server.log").read_text())
                time.sleep(0.1)
            asyncio.run(check(base, key))
        finally:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
