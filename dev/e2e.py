#!/usr/bin/env python3
"""Test de bout en bout : deux serveurs Jellyfin (Alice et Bob) deviennent amis et se partagent leurs bibliothèques.

Prérequis : `docker compose up -d` dans ce dossier, plugin copié dans data/*/config/plugins (voir e2e.sh).
"""
import glob
import http.client
import http.server
import subprocess
import threading
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

# Les bibliothèques ne portent pas le même nom chez les deux amis : elles sont associées par type.
SERVERS = {
    "alice": {"host": "http://localhost:8101", "internal": "http://alice.localtest.me:8101", "name": "Alice", "libs": ("Films", "Séries")},
    "bob": {"host": "http://localhost:8102", "internal": "http://bob.localtest.me:8102", "name": "Bob", "libs": ("Movies", "TV Shows")},
}
FAILURES = []


class SleepyProxy:
    """Stands in front of Alice like a proxy that stops idle servers (e.g. nginx-hibernator): while "asleep", the
    first request starts the server and gets a 503, and so does every request for the next few seconds."""

    def __init__(self, port, target_port, wake_seconds, target_host="localhost"):
        self.port, self.target_port, self.wake_seconds = port, target_port, wake_seconds
        self.lock = threading.Lock()
        self.state, self.woke_at, self.log = "up", 0.0, []
        proxy = self

        class Handler(http.server.BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def log_message(self, *args):
                pass

            def handle_any(self):
                length = int(self.headers.get("Content-Length") or 0)
                body = self.rfile.read(length) if length else None
                if not proxy.let_through():
                    page = b"<html><body>Starting, please wait...</body></html>"
                    self.send_response(503)
                    self.send_header("Content-Type", "text/html")
                    self.send_header("Content-Length", str(len(page)))
                    self.end_headers()
                    self.wfile.write(page)
                    proxy.record(self.command, self.path, 503)
                    return
                conn = http.client.HTTPConnection(target_host, proxy.target_port, timeout=120)
                skip = ("host", "connection", "keep-alive", "transfer-encoding")
                try:
                    conn.request(self.command, self.path, body=body, headers={k: v for k, v in self.headers.items() if k.lower() not in skip})
                    res = conn.getresponse()
                    data = res.read()
                except (OSError, http.client.HTTPException):
                    # Alice is down (restarting): answer like nginx does.
                    self.send_response(502)
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    proxy.record(self.command, self.path, 502)
                    return
                self.send_response(res.status)
                for k, v in res.getheaders():
                    if k.lower() not in skip + ("content-length",):
                        self.send_header(k, v)
                self.send_header("Content-Length", res.getheader("Content-Length", "0") if self.command == "HEAD" else str(len(data)))
                self.end_headers()
                if self.command != "HEAD":
                    self.wfile.write(data)
                conn.close()
                proxy.record(self.command, self.path, res.status)

            do_GET = do_POST = do_HEAD = do_DELETE = handle_any

        self.server = http.server.ThreadingHTTPServer(("0.0.0.0", port), Handler)
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def let_through(self):
        with self.lock:
            if self.state == "asleep":
                self.state, self.woke_at = "waking", time.time()
            if self.state == "waking" and time.time() - self.woke_at >= self.wake_seconds:
                self.state = "up"
            return self.state == "up"

    def record(self, method, path, status):
        with self.lock:
            self.log.append((method, path.split("?")[0], status))

    def sleep(self):
        with self.lock:
            self.state, self.log = "asleep", []

    def refused(self):
        with self.lock:
            return sum(1 for entry in self.log if entry[2] == 503)


def check(cond, label):
    print(("  ✔ " if cond else "  ✘ ") + label)
    if not cond:
        FAILURES.append(label)
    return cond


def request(base, method, path, body=None, token=None, raw=False, headers=None, attempts=5):
    for attempt in range(attempts):
        try:
            return _request(base, method, path, body, token, raw, headers)
        except (ConnectionError, http.client.RemoteDisconnected, urllib.error.URLError) as err:
            if isinstance(err, urllib.error.HTTPError) or attempt == attempts - 1:
                raise
            time.sleep(2)


def _request(base, method, path, body=None, token=None, raw=False, headers=None):
    auth = 'MediaBrowser Client="e2e", Device="e2e", DeviceId="e2e-%s", Version="1.0"' % base[-4:]
    if token:
        auth += ', Token="%s"' % token
    hdrs = {"Authorization": auth, "Content-Type": "application/json"}
    hdrs.update(headers or {})
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(base + path, data=data, method=method, headers=hdrs)
    try:
        with urllib.request.urlopen(req, timeout=120) as res:
            payload = res.read()
            if raw:
                return res.status, payload, dict(res.headers)
            try:
                return res.status, (json.loads(payload) if payload else None)
            except ValueError:
                return res.status, payload.decode(errors="replace")
    except urllib.error.HTTPError as err:
        payload = err.read()
        if raw:
            return err.code, payload, dict(err.headers)
        try:
            return err.code, json.loads(payload)
        except ValueError:
            return err.code, payload.decode(errors="replace")


def wait_up(base):
    for _ in range(90):
        try:
            status, info = request(base, "GET", "/System/Info/Public", attempts=1)
            if status == 200 and isinstance(info, dict) and info.get("Id"):
                return info
        except (urllib.error.URLError, ConnectionError, OSError):
            pass
        time.sleep(1)
    raise SystemExit("serveur injoignable: " + base)


def setup_server(key, mixed=False, trickplay=False):
    srv = SERVERS[key]
    base = srv["host"]
    info = wait_up(base)
    if not info.get("StartupWizardCompleted"):
        request(base, "POST", "/Startup/Configuration", {"UICulture": "fr", "MetadataCountryCode": "FR", "PreferredMetadataLanguage": "fr", "ServerName": srv["name"]})
        request(base, "GET", "/Startup/User")
        request(base, "POST", "/Startup/User", {"Name": "admin", "Password": "admin"})
        request(base, "POST", "/Startup/RemoteAccess", {"EnableRemoteAccess": True, "EnableAutomaticPortMapping": False})
        request(base, "POST", "/Startup/Complete")
    # Jellyfin 12 answers with an HTML "starting" page for a while: retry until we get a real token.
    for _ in range(60):
        status, auth = request(base, "POST", "/Users/AuthenticateByName", {"Username": "admin", "Pw": "admin"})
        if status == 200 and isinstance(auth, dict):
            break
        time.sleep(2)
    assert status == 200 and isinstance(auth, dict), str(auth)[:200]
    srv["token"] = auth["AccessToken"]
    srv["user"] = auth["User"]["Id"]

    _, folders = request(base, "GET", "/Library/VirtualFolders", token=srv["token"])
    names = {f["Name"] for f in folders}
    movies_name, shows_name = srv["libs"]
    libraries = [(movies_name, "movies", ["/media/movies"]), (shows_name, "tvshows", ["/media/shows"])]
    if mixed:
        libraries = [("Mixed", None, ["/media/movies", "/media/shows"])]
    for name, ctype, paths in libraries:
        if name not in names:
            params = {"name": name, "refreshLibrary": "true"}
            if ctype is not None:
                params["collectionType"] = ctype
            options = {"PathInfos": [{"Path": path} for path in paths], "EnableRealtimeMonitor": False,
                       "EnableTrickplayImageExtraction": trickplay}
            status, res = request(base, "POST", "/Library/VirtualFolders?" + urllib.parse.urlencode(params), {"LibraryOptions": options}, token=srv["token"])
            assert status in (200, 204), res


def api(key, method, path, body=None):
    srv = SERVERS[key]
    return request(srv["host"], method, path, body, token=srv["token"])


def wait_idle(key):
    """Waits for library scans to finish."""
    time.sleep(2)
    for _ in range(180):
        _, tasks = api(key, "GET", "/ScheduledTasks?isHidden=false")
        running = [t for t in tasks if t.get("State") != "Idle"]
        _, folders = api(key, "GET", "/Library/VirtualFolders")
        refreshing = [f for f in folders if f.get("RefreshStatus") not in (None, "Idle")]
        if not running and not refreshing:
            return
        time.sleep(1)


def items(key, types):
    srv = SERVERS[key]
    q = urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": types, "Fields": "Path,ProviderIds,MediaSources,Overview", "userId": srv["user"]})
    _, res = api(key, "GET", "/Items?" + q)
    return res["Items"]


def titles(key, types):
    return sorted(i["Name"] for i in items(key, types))


def episodes(key):
    return sorted("%s S%02dE%02d" % (i["SeriesName"], i.get("ParentIndexNumber", 0), i.get("IndexNumber", 0)) for i in items(key, "Episode"))


def test_trickplay():
    alice = SERVERS["alice"]
    bob = SERVERS["bob"]
    target = urllib.parse.urlsplit(alice["host"])
    proxy = SleepyProxy(8111, target.port, wake_seconds=2, target_host=target.hostname)
    for key, srv in SERVERS.items():
        setup_server(key, trickplay=True)
        code, config = api(key, "GET", "/System/Configuration")
        assert code == 200
        config["TrickplayOptions"].update(Interval=2000, TileWidth=2, TileHeight=2, WidthResolutions=[160],
                                          ProcessThreads=2, EnableKeyFrameOnlyExtraction=False)
        code, _ = api(key, "POST", "/System/Configuration", config)
        assert code == 204
        api(key, "POST", "/Library/Refresh")
        wait_idle(key)
        _, tasks = api(key, "GET", "/ScheduledTasks")
        task = next(t for t in tasks if t["Key"] == "RefreshTrickplayImages")
        code, _ = api(key, "POST", f"/ScheduledTasks/Running/{task['Id']}")
        assert code == 204
        wait_idle(key)
        url = os.environ.get("BLOOM_TEST_TRICKPLAY_PROXY", "http://alice.localtest.me:8111") if key == "alice" else srv["internal"]
        code, _ = api(key, "POST", "/Bloom/Admin/Settings", {"PublicUrl": url, "ServerName": srv["name"], "SkipOwnedItems": True})
        assert code == 204

    def get_movie(key, title):
        movie = next(i for i in items(key, "Movie") if i["Name"] == title)
        code, details = api(key, "GET", f"/Items/{movie['Id']}")
        assert code == 200
        return details

    def get_sheet(key, path, status=200):
        srv = SERVERS[key]
        code, data, headers = request(srv["host"], "GET", path, token=srv["token"], raw=True)
        assert code == status, (path, code)
        if status == 200:
            assert headers["Content-Type"] == "image/jpeg" and data.startswith(b"\xff\xd8\xff"), headers
        return data

    alice_movie = get_movie("alice", "Le Grand Test")
    alice_version = get_movie("alice", "Deux Versions")
    bob_version = get_movie("bob", "Deux Versions")
    width = 160
    width_key = str(width)
    metadata = alice_movie["Trickplay"][alice_movie["Id"]][width_key]
    assert metadata["ThumbnailCount"] > metadata["TileWidth"] * metadata["TileHeight"], metadata
    expected = get_sheet("alice", f"/Videos/{alice_movie['Id']}/Trickplay/{width}/0.jpg")
    expected_version = get_sheet("alice", f"/Videos/{alice_version['Id']}/Trickplay/{width}/0.jpg")
    own_sheet = get_sheet("bob", f"/Videos/{bob_version['Id']}/Trickplay/{width}/0.jpg")
    assert expected_version != own_sheet, "The two media versions must produce different sheets"

    _, status = api("alice", "GET", "/Bloom/Admin/Status")
    libraries = [library["Id"] for library in status["ShareableLibraries"]]
    code, invite = api("alice", "POST", "/Bloom/Admin/Invites", {"SharedLibraryIds": libraries})
    assert code == 200, invite
    code, peer = api("bob", "POST", "/Bloom/Admin/Invites/Accept", {"Code": invite["Code"], "SharedLibraryIds": []})
    assert code == 200, peer
    sync = f"/Bloom/Admin/Peers/{peer['Id']}/Sync"
    code, result = api("bob", "POST", sync)
    assert code == 200, result
    wait_idle("bob")
    assert not any("/Bloom/Peer/Trickplay/" in path for _, path, _ in proxy.log), "Sync should only fetch metadata"

    imported = get_movie("bob", "Le Grand Test")
    assert imported["Trickplay"][imported["Id"]][width_key] == metadata
    prefix = f"/Videos/{imported['Id']}/Trickplay/{width}"
    code, playlist = api("bob", "GET", prefix + "/tiles.m3u8")
    assert code == 200 and playlist.startswith("#EXTM3U"), (code, playlist)
    links = [line for line in playlist.splitlines() if not line.startswith("#")]
    assert len(links) > 1 and links[0].startswith(f"0.jpg?MediaSourceId={imported['Id']}"), links

    options = urllib.parse.urlencode({"MediaSourceId": imported["Id"], "VideoCodec": "h264", "AudioCodec": "aac",
                                     "VideoBitRate": 1000000, "AudioBitRate": 128000, "SegmentContainer": "ts"})
    master_path = f"/Videos/{imported['Id']}/master.m3u8?{options}"
    code, master = api("bob", "GET", master_path)
    assert code == 200 and "#EXT-X-IMAGE-STREAM-INF:" in master and f'Trickplay/{width}/tiles.m3u8?' in master, (code, master)
    code, master = api("bob", "GET", master_path + "&EnableTrickplay=false")
    assert code == 200 and "#EXT-X-IMAGE-STREAM-INF:" not in master, (code, master)

    proxy.sleep()
    assert get_sheet("bob", f"{prefix}/{links[0]}") == expected
    peer_sheet = f"/Bloom/Peer/Trickplay/{alice_movie['Id']}/{width}/0.jpg"
    assert ("GET", peer_sheet, 503) in proxy.log and ("GET", peer_sheet, 200) in proxy.log, proxy.log
    proxy.sleep()
    assert get_sheet("bob", prefix + "/0.jpg") == expected
    assert not proxy.log, "A cached sheet should not contact the friend"
    get_sheet("bob", prefix + "/99999.jpg", status=404)
    assert not proxy.log, "An out-of-range sheet should not contact the friend"

    alternate = get_movie("bob", "Deux Versions")
    assert alternate["Id"] == bob_version["Id"]
    remote_source, = set(alternate["Trickplay"]) - {alternate["Id"]}
    assert alternate["Trickplay"][remote_source][width_key] == alice_version["Trickplay"][alice_version["Id"]][width_key]
    alternate_path = f"/Videos/{alternate['Id']}/Trickplay/{width}/0.jpg"
    assert get_sheet("bob", alternate_path) == own_sheet
    assert get_sheet("bob", alternate_path + f"?MediaSourceId={remote_source}") == expected_version

    episode = next(i for i in items("bob", "Episode") if i["IndexNumber"] == 2)
    code, details = api("bob", "GET", f"/Items/{episode['Id']}")
    assert code == 200 and width_key in details["Trickplay"][episode["Id"]], details
    get_sheet("bob", f"/Videos/{episode['Id']}/Trickplay/{width}/0.jpg")
    code, _ = request(alice["host"], "GET", peer_sheet)
    assert code == 401, "The peer endpoint must require a Bloom signature"

    code, guest = api("bob", "POST", "/Users/New", {"Name": "Guest", "Password": "guest"})
    assert code == 200, guest
    guest["Policy"].update(EnableAllFolders=False, EnabledFolders=[])
    code, _ = api("bob", "POST", f"/Users/{guest['Id']}/Policy", guest["Policy"])
    assert code == 204
    code, auth = request(bob["host"], "POST", "/Users/AuthenticateByName", {"Username": "Guest", "Pw": "guest"})
    assert code == 200, auth
    for path in (prefix + "/0.jpg", prefix + "/tiles.m3u8"):
        code, _ = request(bob["host"], "GET", path, token=auth["AccessToken"])
        assert code == 404, "A user without library access must not get cached previews"

    _, status = api("alice", "GET", "/Bloom/Admin/Status")
    code, _ = api("alice", "POST", f"/Bloom/Admin/Peers/{status['Peers'][0]['Id']}", {"SharedLibraryIds": []})
    assert code == 204
    code, result = api("bob", "POST", sync)
    assert code == 200, result
    wait_idle("bob")
    get_sheet("bob", prefix + "/0.jpg", status=404)
    proxy.server.shutdown()
    print("Native trickplay manifests, playlists, tiles, alternate versions, 503 retry, caching and revocation passed.")


def test_mixed_library():
    for key, srv in SERVERS.items():
        setup_server(key, mixed=key == "alice")
        api(key, "POST", "/Library/Refresh")
        wait_idle(key)
        code, _ = api(key, "POST", "/Bloom/Admin/Settings", {"PublicUrl": srv["internal"], "ServerName": srv["name"]})
        assert code == 204

    _, alice = api("alice", "GET", "/Bloom/Admin/Status")
    library, = alice["ShareableLibraries"]
    assert (library["Name"], library["CollectionType"]) == ("Mixed", "mixed")
    assert {"Name": "Mixed", "CollectionType": "mixed"} in alice["MergeTargets"]
    code, invite = api("alice", "POST", "/Bloom/Admin/Invites", {"SharedLibraryIds": [library["Id"]]})
    assert code == 200, invite
    _, bob = api("bob", "GET", "/Bloom/Admin/Status")
    code, peer = api("bob", "POST", "/Bloom/Admin/Invites/Accept", {
        "Code": invite["Code"], "SharedLibraryIds": [lib["Id"] for lib in bob["ShareableLibraries"]]
    })
    assert code == 200, peer
    sync = f"/Bloom/Admin/Peers/{peer['Id']}/Sync"
    code, result = api("bob", "POST", sync)
    assert code == 200, result
    wait_idle("bob")

    _, bob = api("bob", "GET", "/Bloom/Admin/Status")
    imports = bob["Peers"][0]["Imports"]
    assert {i["CollectionType"]: i["TargetLibrary"] for i in imports} == {"movies": "Movies", "tvshows": "TV Shows"}, imports
    assert len({i["RemoteLibraryId"] for i in imports}) == 2, imports
    assert "Le Grand Test" in titles("bob", "Movie")
    assert "Série de Test S01E02" in episodes("bob")

    _, alice = api("alice", "GET", "/Bloom/Admin/Status")
    bob_id = alice["Peers"][0]["Id"]
    code, result = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}/Sync")
    assert code == 200, result
    wait_idle("alice")
    _, alice = api("alice", "GET", "/Bloom/Admin/Status")
    imports = alice["Peers"][0]["Imports"]
    assert {i["CollectionType"]: i["Mode"] for i in imports} == {"movies": "Separate", "tvshows": "Separate"}, imports
    code, result = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}", {"Imports": [
        {"RemoteLibraryId": i["RemoteLibraryId"], "Mode": "Merge", "TargetLibrary": "Mixed"} for i in imports
    ]})
    assert code == 204, result
    code, result = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}/Sync")
    assert code == 200, result
    wait_idle("alice")
    _, alice = api("alice", "GET", "/Bloom/Admin/Status")
    imports = alice["Peers"][0]["Imports"]
    assert {i["CollectionType"]: (i["Mode"], i["TargetLibrary"]) for i in imports} == {
        "movies": ("Merge", "Mixed"), "tvshows": ("Merge", "Mixed")
    }, imports
    _, folders = api("alice", "GET", "/Library/VirtualFolders")
    mixed, = folders
    assert mixed["Name"] == "Mixed" and len(mixed["Locations"]) == 4, folders
    assert "Le Film de Bob" in titles("alice", "Movie")

    # Bob's copies of what Alice has are versions of hers in her mixed library too, not a second movie or episode.
    def versions(item):
        _, info = api("alice", "POST", f"/Items/{item['Id']}/PlaybackInfo?userId={SERVERS['alice']['user']}", {})
        return [(v["Protocol"], v["Name"]) for v in info["MediaSources"]]
    two = [i for i in items("alice", "Movie") if i["Name"] == "Deux Versions"]
    assert len(two) == 1 and versions(two[0])[0][0] == "File" and versions(two[0])[1:] == [("Http", "Bob SD")], [versions(i) for i in two]
    e3 = [i for i in items("alice", "Episode") if (i.get("ParentIndexNumber"), i.get("IndexNumber")) == (1, 3)]
    assert len(e3) == 1 and versions(e3[0])[0][0] == "File" and versions(e3[0])[1:] == [("Http", "Bob SD")], [versions(i) for i in e3]

    code, _ = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}", {"SharedLibraryIds": []})
    assert code == 204
    code, result = api("bob", "POST", sync)
    assert code == 200, result
    wait_idle("bob")
    assert "Le Grand Test" not in titles("bob", "Movie")
    assert "Série de Test S01E02" not in episodes("bob")

    # A renamed mixed library is still the merge target, even with only one imported path left.
    shows = next(i for i in imports if i["CollectionType"] == "tvshows")
    peer_path = f"/Bloom/Admin/Peers/{bob_id}"
    code, result = api("alice", "POST", peer_path, {"Imports": [
        {"RemoteLibraryId": shows["RemoteLibraryId"], "Mode": "Ignore"}
    ]})
    assert code == 204, result
    code, result = api("alice", "POST", f"{peer_path}/Sync")
    assert code == 200, result
    wait_idle("alice")
    for path in ("/media/movies", "/media/shows"):
        query = urllib.parse.urlencode({"name": "Mixed", "path": path})
        assert api("alice", "DELETE", "/Library/VirtualFolders/Paths?" + query)[0] == 204
    assert api("alice", "POST", "/Library/VirtualFolders/Name?name=Mixed&newName=Renamed")[0] == 204
    _, folders = api("alice", "GET", "/Library/VirtualFolders")
    mixed, = folders
    assert mixed["Name"] == "Renamed" and len(mixed["Locations"]) == 1, folders
    code, result = api("alice", "POST", f"{peer_path}/Sync")
    assert code == 200, result
    wait_idle("alice")
    _, alice = api("alice", "GET", "/Bloom/Admin/Status")
    movies = next(i for i in alice["Peers"][0]["Imports"] if i["CollectionType"] == "movies")
    assert movies["TargetLibrary"] == "Renamed", movies
    assert api("alice", "POST", peer_path, {"Imports": [
        {"RemoteLibraryId": movies["RemoteLibraryId"], "Mode": "Ignore"}
    ]})[0] == 204
    assert api("alice", "POST", f"{peer_path}/Sync")[0] == 200
    wait_idle("alice")
    _, folders = api("alice", "GET", "/Library/VirtualFolders")
    mixed, = folders
    assert mixed["Name"] == "Renamed" and not mixed["Locations"], folders
    print("Mixed-to-specific and specific-to-mixed imports passed.")


def main():
    print("== Préparation des serveurs")
    for key in SERVERS:
        setup_server(key)
    # Each server must have indexed its own media before pairing (scans start asynchronously).
    # Creating two libraries back to back can make Jellyfin skip the second scan: rescan until indexed.
    expected = {"alice": (3, 4), "bob": (3, 2)}
    for key in SERVERS:
        for attempt in range(60):
            wait_idle(key)
            if (len(items(key, "Movie")), len(items(key, "Episode"))) == expected[key]:
                break
            if attempt % 5 == 4:
                api(key, "POST", "/Library/Refresh")
            time.sleep(1)
        check((len(items(key, "Movie")), len(items(key, "Episode"))) == expected[key], f"{key}: médias locaux indexés")
        _, plugins = api(key, "GET", "/Plugins")
        check(any(p["Name"] == "Bloom" and p["Status"] == "Active" for p in plugins), f"{key}: plugin Bloom actif")

    print("== Réglages et identités")
    status = {}
    for key, srv in SERVERS.items():
        code, _ = api(key, "POST", "/Bloom/Admin/Settings", {"PublicUrl": srv["internal"], "ServerName": srv["name"], "SkipOwnedItems": True, "NotifyPeersOnChange": True})
        check(code == 204, f"{key}: réglages enregistrés")
        _, status[key] = api(key, "GET", "/Bloom/Admin/Status")
        print(f"     {key}: empreinte {status[key]['Identity']['Fingerprint']}")

    code, res = api("alice", "GET", "/Bloom/Peer/Info")
    check(code == 200 and res["Fingerprint"] == status["alice"]["Identity"]["Fingerprint"], "Info publique exposée")
    code, _ = request(SERVERS["alice"]["host"], "GET", "/Bloom/Admin/Status")
    check(code == 401, "API d'admin refusée sans authentification")
    alice = SERVERS["alice"]
    code, res = request(alice["host"], "POST", "/Bloom/Admin/Invites/Inspect", {"Code": "nonsense"}, token=alice["token"])
    check(code == 400 and res.get("error") == "Ce n'est pas un lien ou un code d'invitation Bloom.", "les messages suivent la langue du serveur (français)")
    code, res = request(alice["host"], "POST", "/Bloom/Admin/Invites/Inspect", {"Code": "nonsense"}, token=alice["token"], headers={"X-Bloom-Language": "en-US"})
    check(code == 400 and res.get("error") == "This is not a Bloom invite link or code.", "… ou celle de la page qui les demande (anglais)")

    print("== Invitation d'Alice → Bob (échange de clés)")
    alice_libs = [l["Id"] for l in status["alice"]["ShareableLibraries"]]
    bob_libs = [l["Id"] for l in status["bob"]["ShareableLibraries"]]
    check(len(alice_libs) == 2 and len(bob_libs) == 2, "deux bibliothèques partageables de chaque côté")
    code, invite = api("alice", "POST", "/Bloom/Admin/Invites", {"SharedLibraryIds": alice_libs, "Label": "Bob"})
    link = invite.get("Link", "") if isinstance(invite, dict) else ""
    check(code == 200 and link.startswith(SERVERS["alice"]["internal"] + "/Bloom/Join/") and len(link.rsplit("/", 1)[1]) == 43,
          f"Alice crée une invitation : un lien court ({len(link)} caractères)")
    check(invite.get("Qr", "").startswith("<svg") and invite.get("Code", "").startswith("bloom1:"), "… avec son QR code, et le même en code bloom1: pour un Bloom plus ancien")
    link_code = link.rsplit("/", 1)[1]

    code, page, headers = request(link, "GET", "", raw=True, headers={"Accept-Language": "fr-FR,fr;q=0.9,en;q=0.5"})
    page = page.decode()
    check(code == 200 and "Alice vous invite" in page and "Films" in page and "Séries" in page, "le lien ouvre une page d'invitation (en français pour un navigateur français)")
    csp = headers.get("Content-Security-Policy", "")
    check("default-src 'none'" in csp and "script-src 'sha256-" in csp and "unsafe-inline" not in csp and "frame-ancestors 'none'" in csp,
          "… protégée : seuls son script et son style s'exécutent (CSP par empreinte), pas d'iframe")
    check(headers.get("Referrer-Policy") == "no-referrer" and headers.get("Cache-Control") == "no-store" and headers.get("X-Frame-Options") == "DENY",
          "… et le lien ne fuit ni par le Referer ni par un cache")
    _, page_evil, _ = request(SERVERS["alice"]["host"], "GET", "/Bloom/Join/" + link_code, raw=True, headers={"Host": "evil.example"})
    check("evil.example" not in page_evil.decode(), "… et le lien qu'elle transmet vient de l'URL publique, pas de l'en-tête Host")
    check(invite["Code"] in page, "… qui donne le code bloom1: à un ami dont le Bloom est trop ancien")
    check('id="anyway"' in page and "C&#x27;est mon Jellyfin" in page and "unsureTitle" in page,
          "… et qui demande confirmation avant de confier le lien à une adresse qu'elle n'a pas pu vérifier")
    code, page, _ = request(link, "GET", "", raw=True, headers={"Accept-Language": "en-US,en;q=0.9"})
    check(code == 200 and "Alice invites you" in page.decode(), "… ou en anglais")
    code, page, _ = request(SERVERS["alice"]["host"], "GET", "/Bloom/Join/" + link_code[:-1] + ("A" if link_code[-1] != "A" else "B"), raw=True)
    check(code == 404 and ("no longer valid" in page.decode() or "plus valable" in page.decode()), "un lien inconnu ouvre une page « invitation plus valable »")

    code, preview = api("bob", "POST", "/Bloom/Admin/Invites/Inspect", {"Code": link})
    check(code == 200 and preview["Fingerprint"] == status["alice"]["Identity"]["Fingerprint"], "Bob lit le lien : la clé d'Alice correspond à l'identifiant du lien")
    check(sorted(l["Name"] for l in preview.get("Libraries") or []) == ["Films", "Séries"], "… et voit ce qu'Alice lui partage avant d'accepter")

    code, accepted = api("bob", "POST", "/Bloom/Admin/Invites/Accept", {"Code": link, "SharedLibraryIds": bob_libs})
    check(code == 200 and accepted["Name"] == "Alice", f"Bob accepte le lien → ami « {accepted.get('Name') if isinstance(accepted, dict) else accepted} »")
    code, again = api("bob", "POST", "/Bloom/Admin/Invites/Accept", {"Code": link, "SharedLibraryIds": bob_libs})
    check(code == 400, "une invitation ne sert qu'une fois")
    code, again = api("bob", "POST", "/Bloom/Admin/Invites/Accept", {"Code": invite["Code"], "SharedLibraryIds": bob_libs})
    check(code == 400, "… même sous sa forme bloom1:")
    code, page, _ = request(link, "GET", "", raw=True, headers={"Accept-Language": "fr"})
    check(code == 404 and "plus valable" in page.decode(), "le lien utilisé ouvre la page « invitation plus valable »")

    _, st_alice = api("alice", "GET", "/Bloom/Admin/Status")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(len(st_alice["Peers"]) == 1 and st_alice["Peers"][0]["Name"] == "Bob", "Alice connaît Bob")
    check(st_alice["Peers"][0]["Fingerprint"] == status["bob"]["Identity"]["Fingerprint"], "Alice a la bonne clé de Bob")
    check(st_bob["Peers"][0]["Fingerprint"] == status["alice"]["Identity"]["Fingerprint"], "Bob a la bonne clé d'Alice")
    alice_id = st_bob["Peers"][0]["Id"]
    bob_id = st_alice["Peers"][0]["Id"]

    print("== Synchronisation dans les deux sens")
    time.sleep(3)  # laisse finir la synchro automatique lancée par l'acceptation
    code, res = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    check(code == 200, f"Bob synchronise Alice ({res})")
    code, res = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}/Sync")
    check(code == 200, f"Alice synchronise Bob ({res})")
    for key in SERVERS:
        wait_idle(key)

    bob_movies = titles("bob", "Movie")
    alice_movies = titles("alice", "Movie")
    print("     films chez Bob   :", bob_movies)
    print("     films chez Alice :", alice_movies)
    all_movies = ["Deux Versions", "Film en Commun", "Le Film de Bob", "Le Grand Test"]
    check(bob_movies == all_movies, "Bob voit le film d'Alice, sans doublon des films communs")
    check(alice_movies == all_movies, "Alice voit le film de Bob, sans doublon des films communs")
    bob_eps = episodes("bob")
    print("     épisodes chez Bob :", bob_eps)
    all_eps = ["Série de Test S01E01", "Série de Test S01E02", "Série de Test S01E03", "Série de Test S02E01"]
    check(bob_eps == all_eps, "Bob reçoit les épisodes qui lui manquent, sans doublon")
    check(episodes("alice") == all_eps, "Alice a tous les épisodes, sans doublon")
    check(titles("bob", "Series") == ["Série de Test"], "la série d'Alice est fusionnée avec celle de Bob (une seule série)")

    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    imports = {i["RemoteLibraryName"]: i for i in st_bob["Peers"][0]["Imports"]}
    print("     imports chez Bob :", {k: (v["Mode"], v.get("TargetLibrary"), v["ImportedCount"], v["SkippedCount"], v.get("VersionCount")) for k, v in imports.items()})
    check((imports["Films"]["ImportedCount"], imports["Films"]["VersionCount"], imports["Films"]["SkippedCount"]) == (2, 1, 1),
          "Films d'Alice : 2 importés dont 1 autre version, 1 identique ignoré")
    check((imports["Séries"]["ImportedCount"], imports["Séries"]["VersionCount"], imports["Séries"]["SkippedCount"]) == (3, 1, 1),
          "Séries d'Alice : 3 épisodes importés dont 1 autre version, 1 identique ignoré")
    check(imports["Films"]["Mode"] == "Merge" and imports["Films"]["TargetLibrary"] == "Movies", "les « Films » d'Alice arrivent dans « Movies » chez Bob")
    check(imports["Séries"]["Mode"] == "Merge" and imports["Séries"]["TargetLibrary"] == "TV Shows", "les « Séries » d'Alice arrivent dans « TV Shows » chez Bob")
    _, st_alice = api("alice", "GET", "/Bloom/Admin/Status")
    imports = {i["RemoteLibraryName"]: i for i in st_alice["Peers"][0]["Imports"]}
    check(imports["Movies"]["Mode"] == "Merge" and imports["Movies"]["TargetLibrary"] == "Films", "les « Movies » de Bob arrivent dans « Films » chez Alice")
    _, folders = api("bob", "GET", "/Library/VirtualFolders")
    check(sorted(f["Name"] for f in folders) == ["Movies", "TV Shows"], "aucune bibliothèque en plus chez Bob")

    print("== La vidéo des éléments d'Alice est connue avant toute lecture (Jellyseerr s'en sert)")
    def video_of(item):
        source = (item.get("MediaSources") or [{}])[0]
        return next(((s.get("Width"), s.get("Height"), s.get("Codec")) for s in source.get("MediaStreams", []) if s.get("Type") == "Video"), None)
    grand = next(i for i in items("bob", "Movie") if i["Name"] == "Le Grand Test")
    alice_grand = next(i for i in items("alice", "Movie") if i["Name"] == "Le Grand Test")
    print("     « Le Grand Test » chez Bob :", video_of(grand), "· chez Alice :", video_of(alice_grand))
    check(video_of(grand) is not None and video_of(grand) == video_of(alice_grand), "le film d'Alice a sa piste vidéo chez Bob (taille et codec d'Alice), sans avoir été lu")
    friend_eps = [i for i in items("bob", "Episode") if "/bloom/" in (i.get("Path") or "")]
    check(len(friend_eps) == 2 and all(video_of(e) and video_of(e)[:2] == (640, 360) for e in friend_eps), "… comme ses épisodes")

    print("== Ce qui est à Bob et ce qui vient d'Alice (le tableau de bord de Jellyfin additionne tout)")
    _, counts = api("bob", "GET", f"/Items/Counts?userId={SERVERS['bob']['user']}")
    _, summary = api("bob", "GET", "/Bloom/Admin/Library")
    movies, series, eps = summary["Movies"], summary["Series"], summary["Episodes"]
    print("     tableau de bord :", (counts["MovieCount"], counts["SeriesCount"], counts["EpisodeCount"]), "· Bloom :", {k: (v["Own"], v["Friends"], v["New"]) for k, v in summary.items()})
    check((movies["Total"], series["Total"], eps["Total"]) == (counts["MovieCount"], counts["SeriesCount"], counts["EpisodeCount"]), "les totaux de Bloom sont ceux du tableau de bord de Jellyfin")
    check((movies["Own"], movies["Friends"], movies["New"]) == (3, 2, 1), "films : 3 à Bob, 2 copies d'Alice dont 1 qu'il n'a pas (l'autre est une version)")
    check((series["Own"], series["Friends"], series["New"]) == (1, 1, 0) and (eps["Own"], eps["Friends"], eps["New"]) == (2, 3, 2), "séries et épisodes : la série d'Alice complète celle de Bob")
    check(movies["ByFriend"].get(alice_id) == 2, "… et chaque ami a son compte")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    tag = st_bob["Peers"][0].get("Tag")
    q = urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": "Movie,Series", "Tags": tag or "", "userId": SERVERS["bob"]["user"]})
    _, tagged = api("bob", "GET", "/Items?" + q)
    check(tag == "Fédération : Alice" and sorted(i["Name"] for i in tagged["Items"]) == ["Deux Versions", "Le Grand Test", "Série de Test"],
          f"le tag donné par la page filtre les éléments d'Alice dans Jellyfin ({tag})")

    print("== Filtre par serveur dans la bibliothèque Films")
    local_tag = "Bloom · Ce serveur"
    movie_library = next(f["ItemId"] for f in folders if f["CollectionType"] == "movies")
    movie_query = {"userId": SERVERS["bob"]["user"], "parentId": movie_library, "includeItemTypes": "Movie"}
    for endpoint in ("/Items/Filters", "/Items/Filters2"):
        code, options = api("bob", "GET", f"{endpoint}?{urllib.parse.urlencode(movie_query)}")
        check(code == 200 and local_tag in options["Tags"] and tag in options["Tags"],
              f"{endpoint} propose le serveur local et Alice")

    def filtered_movies(tags, **params):
        query = urllib.parse.urlencode({**movie_query, "recursive": "true", "tags": tags, **params})
        _, response = api("bob", "GET", f"/Items?{query}")
        return response

    local = filtered_movies(local_tag, fields="Path")
    check(sorted(i["Name"] for i in local["Items"]) == ["Deux Versions", "Film en Commun", "Le Film de Bob"]
          and all(i["Path"].startswith("/media/") for i in local["Items"]), "seuls les films de Bob sont affichés")
    combined = filtered_movies(f"{local_tag}|{tag}")
    check(sorted(set(i["Name"] for i in combined["Items"])) == all_movies, "les deux tags incluent les films des deux serveurs")
    page = filtered_movies(local_tag, limit=1)
    check(len(page["Items"]) == 1 and page["TotalRecordCount"] == 3, "la pagination compte les films après le filtrage")
    check(not filtered_movies(local_tag, searchTerm="Le Grand Test")["Items"], "la recherche exclut le film d'Alice")

    alice_id = st_bob["Peers"][0]["Id"]
    code, sources_info = api("bob", "GET", f"/Bloom/Sources?{urllib.parse.urlencode({'parentId': movie_library, 'includeItemTypes': 'Movie'})}")
    check(code == 200 and [s["Id"] for s in sources_info["Sources"]] == ["local", alice_id]
          and local_tag in sources_info["HiddenTags"] and tag in sources_info["HiddenTags"],
          "/Bloom/Sources liste le serveur local et Alice pour la catégorie Serveur")
    code, web_html = api("bob", "GET", "/web/index.html")
    check(code == 200 and "../Bloom/Web/library-filter.js" in web_html, "l'interface web injecte le script de filtre par serveur")
    code, js_body = api("bob", "GET", "/Bloom/Web/library-filter.js")
    check(code == 200 and "bloomSources-accordion" in js_body, "le script de filtre par serveur est servi")

    print("== Versions : le même film ou épisode en plusieurs qualités")
    def sources(key, name):
        movie = next(i for i in items(key, "Movie") if i["Name"] == name)
        _, info = api(key, "POST", f"/Items/{movie['Id']}/PlaybackInfo?userId={SERVERS[key]['user']}", {})
        return movie, info["MediaSources"]
    _, common = sources("bob", "Film en Commun")
    check(len(common) == 1 and common[0]["Protocol"] == "File", "même fichier chez Alice et Bob : Bob garde le sien, pas de version en plus")
    two, versions = sources("bob", "Deux Versions")
    print("     versions chez Bob :", [(v["Name"], v["Protocol"]) for v in versions])
    check(len(versions) == 2, "chez Bob, « Deux Versions » a deux versions (une seule fiche)")
    check(bool(two.get("ImageTags", {}).get("Primary")) and two.get("Overview"), "… qui garde son affiche et son résumé")
    check(versions[0]["Protocol"] == "File" and versions[0]["Path"].startswith("/media/"), "… la sienne est lue par défaut")
    check(versions[1]["Name"] == "Alice 720p" and versions[1]["Path"].startswith(SERVERS["alice"]["internal"]), "… l'autre s'appelle « Alice 720p » et vient d'Alice")
    q = urllib.parse.urlencode({"static": "true", "mediaSourceId": versions[1]["Id"], "api_key": SERVERS["bob"]["token"]})
    code, body, _ = request(SERVERS["bob"]["host"], "GET", f"/Videos/{two['Id']}/stream?{q}", raw=True)
    alice_hd = open("data/alice/media/movies/Deux Versions (2017)/Deux Versions (2017).mkv", "rb").read()
    check(code == 200 and body == alice_hd, "choisir « Alice 720p » lit bien le fichier 720p d'Alice")
    _, versions = sources("alice", "Deux Versions")
    print("     versions chez Alice :", [(v["Name"], v["Protocol"]) for v in versions])
    check([v["Protocol"] for v in versions] == ["File", "Http"] and versions[1]["Name"] == "Bob SD", "chez Alice : la sienne d'abord, puis « Bob SD »")
    for key in SERVERS:
        _, folders = api(key, "GET", "/Library/VirtualFolders")
        lib = next(f["ItemId"] for f in folders if f["CollectionType"] == "movies")
        _, latest = api(key, "GET", f"/Items/Latest?userId={SERVERS[key]['user']}&parentId={lib}&limit=20")
        mine = next(i for i in items(key, "Movie") if i["Name"] == "Deux Versions")
        check([i["Id"] for i in latest if i["Name"] == "Deux Versions"] == [mine["Id"]],
              f"{key} : « Récemment ajoutés » montre son « Deux Versions », pas la copie de l'ami")

    def episode_sources(key, season, number):
        ep = next(i for i in items(key, "Episode") if (i.get("ParentIndexNumber"), i.get("IndexNumber")) == (season, number))
        _, info = api(key, "POST", f"/Items/{ep['Id']}/PlaybackInfo?userId={SERVERS[key]['user']}", {})
        return ep, info["MediaSources"]
    _, e1 = episode_sources("bob", 1, 1)
    check(len(e1) == 1 and e1[0]["Protocol"] == "File", "S01E01 identique : Bob garde le sien")
    e3, versions = episode_sources("bob", 1, 3)
    print("     versions de S01E03 chez Bob :", [(v["Name"], v["Protocol"]) for v in versions])
    check([v["Protocol"] for v in versions] == ["File", "Http"] and versions[1]["Name"] == "Alice 720p", "S01E03 chez Bob : le sien, puis « Alice 720p »")
    _, versions = episode_sources("alice", 1, 3)
    check([v["Protocol"] for v in versions] == ["File", "Http"] and versions[1]["Name"] == "Bob SD", "S01E03 chez Alice : le sien, puis « Bob SD »")
    show = next(i for i in items("bob", "Series"))
    _, listing = api("bob", "GET", f"/Shows/{show['Id']}/Episodes?userId={SERVERS['bob']['user']}")
    names = sorted("S%02dE%02d" % (i["ParentIndexNumber"], i["IndexNumber"]) for i in listing["Items"])
    print("     épisodes de la série chez Bob :", names)
    check(names == ["S01E01", "S01E02", "S01E03", "S02E01"], "dans la série, chaque épisode n'apparaît qu'une fois")

    print("== Chez Bob, seuls certains utilisateurs voient les éléments d'Alice")
    bob = SERVERS["bob"]
    tags_alice = {"Shared by Alice", "Fédération : Alice"}

    def login(name):
        # Its own device: logging in from the admin's device would end the admin's session.
        auth = 'MediaBrowser Client="e2e", Device="%s", DeviceId="e2e-%s", Version="1.0"' % (name, name)
        _, res = request(bob["host"], "POST", "/Users/AuthenticateByName", {"Username": name, "Pw": name}, headers={"Authorization": auth})
        auth += ', Token="%s"' % res["AccessToken"]
        uid = res["User"]["Id"]

        def call(method, path, body=None):
            return request(bob["host"], method, path, body, headers={"Authorization": auth})
        return uid, call

    def seen_by(call, uid):
        q = urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": "Movie", "userId": uid})
        movies = sorted(i["Name"] for i in call("GET", "/Items?" + q)[1]["Items"])
        q = urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": "Episode", "userId": uid})
        eps = sorted("S%02dE%02d" % (i["ParentIndexNumber"], i["IndexNumber"]) for i in call("GET", "/Items?" + q)[1]["Items"])
        two = next(i for i in call("GET", "/Items?" + urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": "Movie", "searchTerm": "Deux Versions", "userId": uid}))[1]["Items"])
        _, info = call("POST", f"/Items/{two['Id']}/PlaybackInfo?userId={uid}", {})
        return movies, eps, [v["Name"] for v in info["MediaSources"]]

    def blocked(uid):
        _, user = api("bob", "GET", f"/Users/{uid}")
        return user["Policy"]["BlockedTags"]

    code, teen = api("bob", "POST", "/Users/New", {"Name": "ado", "Password": "ado"})
    check(code == 200, "Bob crée l'utilisateur « ado »")
    _, policy = api("bob", "GET", f"/Users/{teen['Id']}")
    policy = policy["Policy"]
    policy["BlockedTags"] = ["Horreur"]
    api("bob", "POST", f"/Users/{teen['Id']}/Policy", policy)
    teen_id, teen_call = login("ado")
    grand_id = next(i["Id"] for i in items("bob", "Movie") if i["Name"] == "Le Grand Test")
    check(seen_by(teen_call, teen_id)[0] == all_movies, "« ado » voit d'abord les films d'Alice, comme tout le monde")

    code, _ = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}", {"VisibleToEveryone": False, "VisibleTo": [bob["user"]]})
    check(code == 204, "Bob réserve les éléments d'Alice à son compte admin")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(st_bob["Peers"][0]["VisibleTo"] == [bob["user"]] and {u["Name"] for u in st_bob["Users"]} == {"admin", "ado"},
          "la page connaît le choix et la liste des utilisateurs")
    check(blocked(teen_id) == ["Horreur", "Shared by Alice", "Fédération : Alice"], "le contrôle parental d'« ado » bloque le tag d'Alice, en gardant le sien")
    check(not tags_alice & set(blocked(bob["user"])), "… pas celui de l'admin")
    movies, eps, two_versions = seen_by(teen_call, teen_id)
    print("     « ado » voit :", movies, eps, two_versions)
    check(movies == ["Deux Versions", "Film en Commun", "Le Film de Bob"], "« ado » ne voit plus les films d'Alice")
    check(eps == ["S01E01", "S01E03"], "… ni ses épisodes")
    check(len(two_versions) == 1, "… ni sa copie dans le choix de la version de « Deux Versions »")
    code, _ = teen_call("GET", f"/Items/{grand_id}?userId={teen_id}")
    check(code in (403, 404), f"… ni « Le Grand Test » par son identifiant ({code})")
    q = urllib.parse.urlencode({"parentId": movie_library, "includeItemTypes": "Movie"})
    _, teen_sources = teen_call("GET", f"/Bloom/Sources?{q}")
    print("     filtre par serveur d'« ado » :", teen_sources)
    check(alice_id not in [s["Id"] for s in teen_sources["Sources"]] and not tags_alice & set(teen_sources["HiddenTags"]),
          "… ni Alice dans le filtre par serveur")
    movies, _, two_versions = seen_by(lambda m, p, b=None: api("bob", m, p, b), bob["user"])
    check(movies == all_movies and len(two_versions) == 2, "l'admin voit toujours tout, versions comprises")

    code, kid = api("bob", "POST", "/Users/New", {"Name": "enfant", "Password": "enfant"})
    check(code == 200 and tags_alice <= set(kid["Policy"]["BlockedTags"]),
          "un nouvel utilisateur ne voit pas non plus les éléments d'Alice (dès la réponse de création, que l'interface renvoie)")
    kid_id, kid_call = login("enfant")
    check(seen_by(kid_call, kid_id)[0] == ["Deux Versions", "Film en Commun", "Le Film de Bob"], "… et ne voit en effet pas ses films")

    code, _ = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}", {"VisibleToEveryone": True})
    check(code == 204 and blocked(teen_id) == ["Horreur"] and not tags_alice & set(blocked(kid_id)),
          "rendus à tout le monde : les tags d'Alice quittent le contrôle parental, « Horreur » reste")
    movies, eps, two_versions = seen_by(teen_call, teen_id)
    check(movies == all_movies and eps == ["S01E01", "S01E02", "S01E03", "S02E01"] and len(two_versions) == 2,
          "« ado » revoit tout, versions comprises")
    for user_id in (teen_id, kid_id):
        api("bob", "DELETE", f"/Users/{user_id}")
    wait_idle("bob")

    print("== Lecture d'un film d'Alice depuis Bob")
    movie = next(i for i in items("bob", "Movie") if i["Name"] == "Le Grand Test")
    check(bool(movie.get("ImageTags", {}).get("Primary")), "l'affiche a été récupérée")
    original_poster = open("data/alice/media/movies/Le Grand Test (2020)/poster.jpg", "rb").read()
    posters = glob.glob("data/bob/config/data/bloom/media/*/*/Le Grand Test (2020)*/poster.jpg")
    badged = open(posters[0], "rb").read() if len(posters) == 1 else b""
    check(badged[:2] == b"\xff\xd8" and badged != original_poster, "l'affiche porte le nom d'Alice (badge)")
    code, playback = api("bob", "POST", f"/Items/{movie['Id']}/PlaybackInfo?userId={SERVERS['bob']['user']}", {})
    source = playback["MediaSources"][0]
    print("     source :", source["Path"][:90] + "…")
    check(source["Path"].startswith(SERVERS["alice"]["internal"] + "/Bloom/Peer/Stream/"), "la source pointe vers le serveur d'Alice")
    kinds = sorted({s["Type"] for s in source["MediaStreams"]})
    print("     flux :", [(s["Type"], s.get("Codec"), s.get("Language")) for s in source["MediaStreams"]])
    check("Video" in kinds and "Audio" in kinds, "Jellyfin a analysé le flux distant (vidéo + audio)")
    check(any(s["Type"] == "Subtitle" and s.get("IsExternal") for s in source["MediaStreams"]), "les sous-titres externes d'Alice sont disponibles")

    # Lecture via Bob (Bob relaie le flux d'Alice), comme un client qui ne peut pas joindre Alice directement.
    q = urllib.parse.urlencode({"static": "true", "mediaSourceId": source["Id"], "api_key": SERVERS["bob"]["token"]})
    code, body, headers = request(SERVERS["bob"]["host"], "GET", f"/Videos/{movie['Id']}/stream?{q}", raw=True)
    original = open("data/alice/media/movies/Le Grand Test (2020)/Le Grand Test (2020).mkv", "rb").read()
    check(code == 200 and body == original, f"flux complet relayé par Bob identique au fichier d'Alice ({len(body)} octets)")
    code, body, headers = request(SERVERS["bob"]["host"], "GET", f"/Videos/{movie['Id']}/stream?{q}", raw=True, headers={"Range": "bytes=1000-1999"})
    check(code == 206 and body == original[1000:2000], "reprise/avance rapide (HTTP Range) fonctionne")

    # Téléchargement (hors-ligne, ou lecture par certains clients comme Infuse) : la vidéo, pas le .strm.
    code, body, headers = request(SERVERS["bob"]["host"], "GET", f"/Items/{movie['Id']}/Download", token=SERVERS["bob"]["token"], raw=True)
    check(code == 200 and body == original, f"« Télécharger » donne la vidéo d'Alice ({len(body)} octets)")
    check("Le Grand Test (2020) - Alice SD.mkv" in headers.get("Content-Disposition", ""), "… avec le bon nom de fichier")
    code, body, headers = request(SERVERS["bob"]["host"], "GET", f"/Items/{movie['Id']}/Download", token=SERVERS["bob"]["token"], raw=True, headers={"Range": "bytes=1000-1999"})
    check(code == 206 and body == original[1000:2000], "… et l'avance rapide y marche aussi")

    # Lecture directe (client → Alice), comme le fait l'app web quand elle peut joindre Alice.
    direct = source["Path"]
    code, body, _ = request(direct.split("/Bloom")[0], "GET", "/Bloom" + direct.split("/Bloom", 1)[1], raw=True)
    check(code == 200 and body == original, "lecture directe depuis Alice avec le jeton")
    tampered = direct[:-3] + ("AAA" if not direct.endswith("AAA") else "BBB")
    code, _, _ = request(tampered.split("/Bloom")[0], "GET", "/Bloom" + tampered.split("/Bloom", 1)[1], raw=True)
    check(code == 403, "jeton modifié → refusé")
    other = next(i for i in items("alice", "Movie") if i["Name"] == "Film en Commun" and "/media/" in i["Path"])
    stolen = direct.split("/Stream/")[0] + "/Stream/" + other["Id"].replace("-", "") + "?" + direct.split("?", 1)[1]
    code, _, _ = request(stolen.split("/Bloom")[0], "GET", "/Bloom" + stolen.split("/Bloom", 1)[1], raw=True)
    check(code == 403, "jeton d'un film réutilisé pour un autre → refusé")

    print("== Sécurité de l'API entre serveurs")
    lib = alice_libs[0]
    code, res = request(SERVERS["alice"]["host"], "GET", f"/Bloom/Peer/Catalog?library={lib}")
    check(code == 401, "catalogue refusé sans signature")
    code, res = request(SERVERS["alice"]["host"], "GET", f"/Bloom/Peer/Catalog?library={lib}",
                        headers={"X-Bloom-Sender": bob_id, "X-Bloom-Timestamp": str(int(time.time())), "X-Bloom-Nonce": "abc", "X-Bloom-Signature": "AAAA"})
    check(code == 401, "catalogue refusé avec une fausse signature de Bob")
    code, res = request(SERVERS["alice"]["host"], "POST", "/Bloom/Peer/Libraries", {},
                        headers={"X-Bloom-Sender": bob_id, "X-Bloom-Timestamp": "99999999999999999", "X-Bloom-Nonce": "abc", "X-Bloom-Signature": "AAAA"})
    check(code == 401 and isinstance(res, dict) and res.get("code") == "ClockSkew", "horodatage absurde → 401, pas d'erreur 500")
    code, res = request(SERVERS["alice"]["host"], "POST", "/Bloom/Peer/Pair", {},
                        headers={"X-Bloom-Sender": "a" * 20000, "X-Bloom-Timestamp": str(int(time.time())), "X-Bloom-Nonce": "abc", "X-Bloom-Signature": "AAAA"})
    check(code == 401, "identifiant d'expéditeur géant refusé d'emblée")

    if os.environ.get("DEMO") == "1":
        print()
        print("Mode démo : Alice et Bob restent amis.")
        print("  Alice : http://localhost:8101   Bob : http://localhost:8102   (admin / admin)")
        print("  Page de la fédération : Tableau de bord → Bloom")
        sys.exit(1 if FAILURES else 0)

    print("== Serveur en veille (arrêté quand il ne sert pas, relancé à la requête suivante)")
    code, _ = request(SERVERS["alice"]["host"], "POST", "/Bloom/Peer/Wake")
    check(code == 204, "Alice répond à la demande de réveil")
    proxy = SleepyProxy(8111, 8101, wake_seconds=6)
    sleepy_url = "http://alice.localtest.me:8111"
    code, _ = api("alice", "POST", "/Bloom/Admin/Settings", {"PublicUrl": sleepy_url, "ServerName": "Alice", "SkipOwnedItems": True, "NotifyPeersOnChange": True, "SleepsWhenIdle": True})
    check(code == 204, "Alice passe derrière un proxy de mise en veille et coche « se met en veille »")
    code, res = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}/Sync")
    check(code == 200, f"Alice se synchronise avec Bob et lui donne sa nouvelle adresse ({res})")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    peer = st_bob["Peers"][0]
    check(peer["Sleeps"] and peer["Url"] == sleepy_url, "Bob sait qu'Alice se met en veille, et à quelle adresse la joindre")

    proxy.sleep()
    code, res = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    check(code == 200 and proxy.refused() > 0, f"synchro alors qu'Alice dort : Bob attend son réveil au lieu d'échouer ({proxy.refused()} réponses 503, {res})")
    wait_idle("bob")
    check("Le Grand Test" in titles("bob", "Movie"), "les films d'Alice sont toujours là chez Bob")

    proxy.sleep()
    movie = next(i for i in items("bob", "Movie") if i["Name"] == "Le Grand Test")
    started = time.time()
    code, playback = api("bob", "POST", f"/Items/{movie['Id']}/PlaybackInfo?userId={SERVERS['bob']['user']}", {})
    waited = time.time() - started
    source = playback["MediaSources"][0] if code == 200 else {}
    print(f"     lancement de la lecture : {waited:.1f} s, requêtes vues par le proxy : {proxy.log[:3]}…")
    check(proxy.log and proxy.log[0][:2] == ("POST", "/Bloom/Peer/Wake"), "lancer un film d'Alice réveille d'abord son serveur")
    check(code == 200 and waited >= 5 and source.get("Path", "").startswith(sleepy_url), "… et Bob attend qu'il réponde avant de répondre à l'appli")
    check({"Video", "Audio"} <= {s["Type"] for s in source.get("MediaStreams", [])}, "… puis Jellyfin lit le flux d'Alice normalement")

    proxy.sleep()
    code, body, _ = request(SERVERS["bob"]["host"], "GET", f"/Items/{movie['Id']}/Download", token=SERVERS["bob"]["token"], raw=True)
    original = open("data/alice/media/movies/Le Grand Test (2020)/Le Grand Test (2020).mkv", "rb").read()
    check(code == 200 and body == original and proxy.refused() > 0, "« Télécharger » (lecture dans Infuse) attend aussi le réveil d'Alice")

    print("== Au démarrage, Bloom prévient ses amis et se synchronise avec eux")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    _, st_alice = api("alice", "GET", "/Bloom/Admin/Status")
    before_bob, before_alice = st_bob["Peers"][0]["LastSync"], st_alice["Peers"][0]["LastSync"]
    subprocess.run(["docker", "restart", "bloom-alice"], check=True, capture_output=True)
    wait_up(SERVERS["alice"]["host"])
    for _ in range(120):
        _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
        _, st_alice = api("alice", "GET", "/Bloom/Admin/Status")
        if isinstance(st_alice, dict) and st_bob["Peers"][0]["LastSync"] != before_bob and st_alice["Peers"][0]["LastSync"] != before_alice:
            break
        time.sleep(1)
    check(st_bob["Peers"][0]["LastSync"] != before_bob, "Alice redémarre : Bob se synchronise avec elle tout de suite")
    check(isinstance(st_alice, dict) and st_alice["Peers"][0]["LastSync"] != before_alice, "… et Alice se synchronise avec Bob")
    check(not st_bob["Peers"][0].get("LastError"), "… sans erreur")

    code, _ = api("alice", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["alice"]["internal"], "ServerName": "Alice", "SkipOwnedItems": True, "NotifyPeersOnChange": True})
    api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}/Sync")
    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(code == 204 and not st_bob["Peers"][0].get("Sleeps") and st_bob["Peers"][0]["Url"] == SERVERS["alice"]["internal"], "Alice décoche la veille : Bob le sait")
    proxy.server.shutdown()

    print("== Bibliothèque renommée, dossier des amis déplacé")
    q = urllib.parse.urlencode({"name": "Movies", "newName": "Films de Bob", "refreshLibrary": "false"})
    code, _ = api("bob", "POST", "/Library/VirtualFolders/Name?" + q)
    check(code in (200, 204), "Bob renomme « Movies » en « Films de Bob »")
    code, res = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    imports = {i["RemoteLibraryName"]: i for i in st_bob["Peers"][0]["Imports"]}
    check(code == 200 and imports["Films"].get("TargetLibrary") == "Films de Bob", f"Bloom suit le nouveau nom ({res})")
    check("Le Grand Test" in titles("bob", "Movie"), "… et les films d'Alice restent dans la bibliothèque")

    before = titles("bob", "Movie")
    moved = "/config/data/bloom/moved"
    code, _ = api("bob", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["bob"]["internal"], "ServerName": "Bob", "SkipOwnedItems": True, "NotifyPeersOnChange": True, "MediaRoot": moved})
    check(code == 204, "Bob change le dossier des médias de ses amis")
    for _ in range(120):
        _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
        if not st_bob["Peers"][0]["Busy"] and os.path.isdir(f"data/bob/config/data/bloom/moved/{alice_id}"):
            break
        time.sleep(1)
    time.sleep(3)
    wait_idle("bob")
    after = titles("bob", "Movie")
    print("     films chez Bob :", after)
    check(after == before, "les films d'Alice sont réimportés dans le nouveau dossier, sans doublon")
    check(not os.path.exists(f"data/bob/config/data/bloom/media/{alice_id}"), "… et l'ancien dossier a été vidé")
    movie = next(i for i in items("bob", "Movie") if i["Name"] == "Le Grand Test")
    check(movie["Path"].startswith(moved + "/"), "… les films d'Alice viennent bien du nouveau dossier")

    print("== Nom choisi pour un ami")
    code, _ = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}", {"Alias": "Alicia"})
    check(code == 204, "Bob appelle Alice « Alicia » chez lui")
    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    _, versions = sources("bob", "Deux Versions")
    print("     versions chez Bob :", [v["Name"] for v in versions])
    check(st_bob["Peers"][0]["ShownName"] == "Alicia" and st_bob["Peers"][0]["Name"] == "Alice", "la page montre « Alicia », et le nom annoncé par Alice reste connu")
    check([v["Name"] for v in versions][1:] == ["Alicia 720p"], "le sélecteur de versions dit « Alicia 720p »")
    check(titles("bob", "Movie") == after, "… sans doublon après le renommage des fichiers")
    code, _ = api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}", {"Alias": ""})
    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    _, versions = sources("bob", "Deux Versions")
    check(code == 204 and [v["Name"] for v in versions][1:] == ["Alice 720p"], "nom effacé : retour à « Alice 720p »")

    print("== Style du badge")
    def alice_poster():
        found = glob.glob("data/bob/config/data/bloom/*/*/*/Le Grand Test (2020)*/poster.jpg")
        return open(found[0], "rb").read() if len(found) == 1 else b""
    before = alice_poster()
    code, _ = api("bob", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["bob"]["internal"], "ServerName": "Bob", "SkipOwnedItems": True, "NotifyPeersOnChange": True, "MediaRoot": moved, "BadgeStyle": "Ribbon"})
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(code == 204 and st_bob["Settings"]["BadgeStyle"] == "Ribbon", "Bob choisit le ruban comme style de badge")
    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    after_style = alice_poster()
    check(after_style[:2] == b"\xff\xd8" and after_style != before, "les affiches d'Alice sont redessinées avec le nouveau style")

    print("== Intro avant les films d'un ami")
    clip = open("data/alice/media/movies/Le Grand Test (2020)/Le Grand Test (2020).mkv", "rb").read()
    alice = SERVERS["alice"]
    req = urllib.request.Request(alice["host"] + "/Bloom/Admin/Intro", data=clip, method="POST", headers={
        "Authorization": 'MediaBrowser Client="e2e", Device="e2e", DeviceId="e2e-8101", Version="1.0", Token="%s"' % alice["token"],
        "Content-Type": "video/x-matroska"})
    with urllib.request.urlopen(req, timeout=120) as res:
        uploaded = json.loads(res.read())
    _, st_alice = api("alice", "GET", "/Bloom/Admin/Status")
    check(uploaded.get("Size") == len(clip) and st_alice.get("Intro"), "Alice met une intro sur son serveur")
    code, res = api("alice", "POST", "/Bloom/Admin/Intro", {"not": "a video"})
    check(code == 400, "un fichier qui n'est pas une vidéo est refusé")

    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(st_bob["Peers"][0].get("HasIntro"), "Bob récupère l'intro d'Alice")
    def intros(name):
        item = next(i for i in items("bob", "Movie") if i["Name"] == name)
        _, res = api("bob", "GET", f"/Items/{item['Id']}/Intros?userId={SERVERS['bob']['user']}")
        return res.get("Items", []) if isinstance(res, dict) else []
    grand = intros("Le Grand Test")
    check(len(grand) == 1, "Jellyfin propose l'intro d'Alice avant un film d'Alice")
    check(intros("Le Film de Bob") == [], "… mais pas avant un film de Bob")
    if grand:
        _, info = api("bob", "POST", f"/Items/{grand[0]['Id']}/PlaybackInfo?userId={SERVERS['bob']['user']}", {})
        streams = {s["Type"] for s in (info.get("MediaSources") or [{}])[0].get("MediaStreams", [])} if isinstance(info, dict) else set()
        check("Video" in streams, "… et sait la lire")

    code, _ = api("bob", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["bob"]["internal"], "ServerName": "Bob", "SkipOwnedItems": True, "NotifyPeersOnChange": True, "MediaRoot": moved, "BadgeStyle": "Ribbon", "PlayFriendIntros": False})
    check(code == 204 and intros("Le Grand Test") == [], "Bob peut couper les intros de ses amis")
    api("bob", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["bob"]["internal"], "ServerName": "Bob", "SkipOwnedItems": True, "NotifyPeersOnChange": True, "MediaRoot": moved, "BadgeStyle": "Ribbon"})

    code, _ = api("alice", "DELETE", "/Bloom/Admin/Intro")
    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(code == 204 and not st_bob["Peers"][0].get("HasIntro") and intros("Le Grand Test") == [], "Alice retire son intro : elle disparaît chez Bob")
    check(glob.glob("data/bob/config/data/bloom/intros/*") == [], "… et son fichier aussi")

    print("== Retrait du partage puis fin de la fédération")
    movies_lib = next(l["Id"] for l in status["alice"]["ShareableLibraries"] if l["CollectionType"] == "movies")
    code, _ = api("alice", "POST", f"/Bloom/Admin/Peers/{bob_id}", {"SharedLibraryIds": [l for l in alice_libs if l != movies_lib]})
    check(code == 204, "Alice ne partage plus ses films avec Bob")
    api("bob", "POST", f"/Bloom/Admin/Peers/{alice_id}/Sync")
    wait_idle("bob")
    check("Le Grand Test" not in titles("bob", "Movie"), "les films d'Alice disparaissent chez Bob")
    _, versions = sources("bob", "Deux Versions")
    check(len(versions) == 1 and versions[0]["Protocol"] == "File", "… y compris sa version de « Deux Versions » (Bob garde la sienne)")
    check("Série de Test S01E02" in episodes("bob"), "les séries d'Alice restent chez Bob")

    code, _ = api("alice", "DELETE", f"/Bloom/Admin/Peers/{bob_id}")
    check(code == 204, "Alice retire Bob de ses amis")
    time.sleep(3)
    wait_idle("alice")
    wait_idle("bob")
    _, st_bob = api("bob", "GET", "/Bloom/Admin/Status")
    check(st_bob["Peers"][0]["RevokedByPeer"], "Bob est prévenu (Alice a mis fin à la fédération)")
    check(episodes("bob") == ["Série de Test S01E01", "Série de Test S01E03"], "chez Bob, il ne reste que ses propres épisodes")
    _, versions = episode_sources("bob", 1, 3)
    check(len(versions) == 1 and versions[0]["Protocol"] == "File", "… et son S01E03 n'a plus que sa version")
    check(titles("alice", "Movie") == ["Deux Versions", "Film en Commun", "Le Grand Test"], "chez Alice, le film de Bob a disparu")

    print("== Amis à nouveau, avec le code bloom1: d'un Bloom plus ancien")
    code, _ = api("bob", "DELETE", f"/Bloom/Admin/Peers/{alice_id}")
    check(code == 204, "Bob retire Alice à son tour")
    code, invite = api("alice", "POST", "/Bloom/Admin/Invites", {"SharedLibraryIds": [], "Label": "Bob"})
    code, preview = api("bob", "POST", "/Bloom/Admin/Invites/Inspect", {"Code": invite["Code"]})
    check(code == 200 and preview["Fingerprint"] == status["alice"]["Identity"]["Fingerprint"] and preview.get("Libraries") is None,
          "Bob lit le code bloom1: (la clé est dedans, pas la liste des bibliothèques)")
    code, accepted = api("bob", "POST", "/Bloom/Admin/Invites/Accept", {"Code": invite["Code"], "SharedLibraryIds": []})
    check(code == 200 and isinstance(accepted, dict) and accepted.get("Name") == "Alice", "Bob accepte le code bloom1: → amis à nouveau")
    code, _, _ = request(invite["Link"], "GET", "", raw=True)
    check(code == 404, "… et le lien de la même invitation ne sert plus")

    print("== La page d'invitation n'exécute rien de ce qu'on y glisse")
    evil = "Alice <img src=x onerror=alert(1)>\"'</script><script>alert(2)</script>"
    code, _ = api("alice", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["alice"]["internal"], "ServerName": evil, "SkipOwnedItems": True, "NotifyPeersOnChange": True})
    _, invite = api("alice", "POST", "/Bloom/Admin/Invites", {"SharedLibraryIds": alice_libs})
    code, page, _ = request(invite["Link"], "GET", "", raw=True, headers={"Accept-Language": "fr"})
    page = page.decode()
    check(code == 200 and "<img src=x" not in page and "<script>alert(2)" not in page and page.count("</script>") == 2,
          "un nom de serveur piégé reste du texte (HTML)")
    check("&lt;img src=x onerror=alert(1)&gt;" in page and "\\u003Cimg" in page, "… et dans les données du script (JSON)")
    _, page_gone, _ = request(SERVERS["alice"]["host"], "GET", "/Bloom/Join/" + link_code, raw=True)
    check("<img src=x" not in page_gone.decode(), "… y compris sur la page « invitation plus valable »")
    code, _ = api("alice", "POST", "/Bloom/Admin/Settings", {"PublicUrl": SERVERS["alice"]["internal"], "ServerName": "Alice", "SkipOwnedItems": True, "NotifyPeersOnChange": True})
    check(code == 204, "Alice reprend son nom")

    print()
    if FAILURES:
        print(f"ÉCHEC : {len(FAILURES)} vérification(s) ratée(s)")
        for f in FAILURES:
            print("  -", f)
        sys.exit(1)
    print("Tout est OK.")


if __name__ == "__main__":
    if os.environ.get("TRICKPLAY") == "1":
        test_trickplay()
    elif os.environ.get("MIXED") == "1":
        test_mixed_library()
    else:
        main()
