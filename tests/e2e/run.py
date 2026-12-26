#!/usr/bin/env python3
"""End-to-end test: a real Jellyfin in Docker with the built plugin against a fake Seerr and Ombi.

    python3 tests/e2e/run.py --abi 12    --plugin-dir publish
    python3 tests/e2e/run.py --abi 10.11 --plugin-dir publish-1011

--keep leaves the server running (for tests/e2e/ui.py) and prints how to reach it.
"""
import argparse
import json
import os
import shutil
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.request
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
KEY = "e2e-key"
GUID = "3b8a51d4-6f0e-4c7a-9d2b-8e14f5a0c6b7"
IMAGES = {"12": "jellyfin/jellyfin:latest", "10.11": "jellyfin/jellyfin:10.11.11"}
PASSWORD = uuid.uuid4().hex


def docker(*args):
    return subprocess.run(["docker", *args], check=True, capture_output=True, text=True).stdout.strip()


class Jellyfin:
    def __init__(self, base):
        self.base, self.token, self.user = base, None, None

    def raw(self, path, method="GET", body=None, headers=None, token=True):
        auth = 'MediaBrowser Client="e2e", Device="e2e", DeviceId="%s", Version="1"' % (self.user or "e2e")
        if token and self.token:
            auth += ', Token="%s"' % self.token
        headers = dict(headers or {})
        if token:
            headers["Authorization"] = auth
        data = None
        if body is not None:
            data, headers["Content-Type"] = json.dumps(body).encode(), "application/json"
        request = urllib.request.Request(self.base + path, data, headers, method=method)
        try:
            with urllib.request.urlopen(request, timeout=120) as response:
                return response.status, response.read()
        except urllib.error.HTTPError as error:
            return error.code, error.read()

    def api(self, path, method="GET", body=None):
        status, data = self.raw(path, method, body)
        if status >= 300:
            raise AssertionError("%s %s -> %s %s" % (method, path, status, data[:300]))
        return json.loads(data) if data else None

    def login(self, name):
        self.token = self.user = None
        result = self.api("/Users/AuthenticateByName", "POST", {"Username": name, "Pw": PASSWORD})
        self.token, self.user = result["AccessToken"], result["User"]["Id"]


def wait(what, check, seconds=180):
    end = time.time() + seconds
    while True:
        try:
            value = check()
            if value:
                return value
        except (AssertionError, OSError, KeyError):
            pass
        if time.time() > end:
            raise AssertionError("timed out waiting for " + what)
        time.sleep(2)


def ok(what, condition, detail=""):
    print(("  ok   " if condition else "  FAIL ") + what + ("" if condition else "  " + str(detail)[:600]), flush=True)
    if not condition:
        raise AssertionError(what)


def titles_of(jf):
    return [n["title"] for n in jf.api("/JellyNotify/Me")["notifications"]]


def seerr_request(identifier, tmdb, user_id, media_status=5, status=2, kind="movie"):
    return {"id": identifier, "status": status, "is4k": False,
            "media": {"status": media_status, "mediaType": kind, "tmdbId": tmdb},
            "requestedBy": {"jellyfinUserId": user_id, "displayName": "someone"}}


def run(abi, plugin_dir, work, tag, keep):
    data, config, media = (os.path.join(work, x) for x in ("data", "config", "media"))
    plugin = os.path.join(config, "plugins", "JellyNotify_1.0.0")
    for folder in (data, plugin, media):
        os.makedirs(folder, exist_ok=True)
    shutil.copy(os.path.join(plugin_dir, "Jellyfin.Plugin.JellyNotify.dll"), plugin)
    image = IMAGES[abi]

    def ffmpeg(*args):
        docker("run", "--rm", "--user", "%d:%d" % (os.getuid(), os.getgid()), "-v", work + ":/out",
               "--entrypoint", "/usr/lib/jellyfin-ffmpeg/ffmpeg", image, "-v", "error", *args)

    ffmpeg("-f", "lavfi", "-i", "testsrc=size=320x180:rate=24", "-t", "5", "-c:v", "libx264", "-pix_fmt", "yuv420p", "/out/video.mkv")

    colors = {"Sintel": ("0x1b2a4a", "0xe0823d"), "Big Buck Bunny": ("0x14532d", "0xa3e635"),
              "Tears of Steel": ("0x0f172a", "0x38bdf8"), "Elephants Dream": ("0x3b0764", "0xf472b6")}

    def add_movie(name, year, tmdb):
        folder = "%s (%d) [tmdbid-%d]" % (name, year, tmdb)
        os.makedirs(os.path.join(media, "movies", folder), exist_ok=True)
        base = os.path.join(media, "movies", folder)
        relative = "/out/media/movies/" + folder + "/"
        first, second = colors[name]
        for art, size in (("backdrop.jpg", "1280x720"), ("poster.jpg", "400x600")):
            ffmpeg("-f", "lavfi", "-i", "gradients=size=%s:c0=%s:c1=%s:duration=1:speed=0.00001" % (size, first, second),
                   "-frames:v", "1", relative + art)
        with open(os.path.join(base, "movie.nfo"), "w") as handle:
            handle.write("<movie><title>%s</title><year>%d</year><tmdbid>%d</tmdbid></movie>" % (name, year, tmdb))
        shutil.copy(os.path.join(work, "video.mkv"), os.path.join(base, folder + ".mkv"))

    add_movie("Sintel", 2010, 45745)
    add_movie("Big Buck Bunny", 2008, 10378)

    state = {"seerr": [], "ombiMovies": [], "ombiShows": [], "seasons": [[1, 5], [2, 3]],
             "titles": {"45745": "Sintel", "10378": "Big Buck Bunny", "133701": "Tears of Steel", "70523": "Dark"}}

    def publish():
        with open(os.path.join(data, "state.json.tmp"), "w") as handle:
            json.dump(state, handle)
        os.replace(os.path.join(data, "state.json.tmp"), os.path.join(data, "state.json"))

    publish()
    docker("network", "create", tag)
    docker("run", "-d", "--name", tag + "-fake", "--network", tag, "--network-alias", "fake", "-v", data + ":/data:ro",
           "-v", HERE + ":/app:ro", "python:3.12-alpine", "python3", "-I", "/app/fake_requests.py")
    docker("run", "-d", "--name", tag + "-jf", "--network", tag, "-p", "127.0.0.1::8096", "--user", "%d:%d" % (os.getuid(), os.getgid()),
           "-v", config + ":/config", "-v", media + ":/media", "--tmpfs", "/cache:mode=1777", "--memory", "2g", "--cpus", "2", image)
    jf = Jellyfin("http://" + docker("port", tag + "-jf", "8096/tcp").splitlines()[0])

    print("Jellyfin " + abi)
    wait("Jellyfin", lambda: jf.api("/System/Info/Public")["Version"])

    def wizard():
        jf.api("/Startup/Configuration", "POST", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
        jf.api("/Startup/User")
        jf.api("/Startup/User", "POST", {"Name": "admin", "Password": PASSWORD})
        jf.api("/Startup/Complete", "POST")
        return True

    wait("the setup wizard", wizard)
    wait("the login", lambda: jf.login("admin") or True)
    alice = jf.api("/Users/New", "POST", {"Name": "alice", "Password": PASSWORD})["Id"]

    options = {"LibraryOptions": {"EnableRealtimeMonitor": False, "PathInfos": [{"Path": "/media/movies"}],
                                  "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": []}]}}
    jf.api("/Library/VirtualFolders?name=Movies&collectionType=movies&refreshLibrary=true", "POST", options)

    def movies():
        return jf.api("/Items?userId=%s&Recursive=true&IncludeItemTypes=Movie" % jf.user)["Items"]

    jf.api("/Library/Refresh", "POST")
    wait("the films in Jellyfin", lambda: len(movies()) == 2)

    code, page = jf.raw("/web/index.html", token=False)
    ok("the web page carries the client script", code == 200 and page.count(b"JellyNotify/client.js") == 1, (code, page[-300:]))
    for name in ("client.js", "client.css"):
        ok(name + " is served", jf.raw("/JellyNotify/" + name, token=False)[0] == 200)

    path = "/Plugins/%s/Configuration" % GUID
    settings = jf.api(path)
    token = settings["WebhookToken"]
    ok("a webhook token was created", len(token) == 48, token)
    ok("personal data needs a login", jf.raw("/JellyNotify/Me", token=False)[0] == 401)
    jf.login("alice")
    ok("admin endpoints are closed to users", jf.raw("/JellyNotify/Admin/Status")[0] == 403)
    ok("plugin settings are closed to users", jf.raw(path)[0] == 403)
    jf.login("admin")

    def mine(user="alice"):
        jf.login(user)
        result = jf.api("/JellyNotify/Me")
        jf.login("admin")
        return result

    def titles(user="alice"):
        return [n["title"] for n in mine(user)["notifications"]]

    def source(name):
        return jf.api("/JellyNotify/Admin/Status")["sources"].get(name)

    def sync():
        jf.api("/JellyNotify/Admin/Sync", "POST")
        time.sleep(3)

    ok("connection test succeeds", jf.api("/JellyNotify/Admin/Test", "POST", {"source": "seerr", "url": "http://fake:8000", "apiKey": KEY})["ok"])
    ok("a wrong key is reported", not jf.api("/JellyNotify/Admin/Test", "POST", {"source": "ombi", "url": "http://fake:8000", "apiKey": "no"})["ok"])

    state["seerr"] = [seerr_request(1, 45745, alice)]
    state["ombiMovies"] = [{"id": 1, "available": True, "title": "Sintel", "theMovieDbId": 45745, "requestedUser": {"userName": "alice"}}]
    publish()
    settings.update(SeerrUrl="http://fake:8000", SeerrApiKey=KEY, OmbiUrl="http://fake:8000/", OmbiApiKey=KEY)
    jf.api(path, "POST", settings)
    sync()
    wait("both sources", lambda: source("seerr") and source("ombi") and source("seerr")["ok"] and source("ombi")["ok"], 60)
    ok("history is not announced", titles() == [], titles())
    sync()
    ok("and stays quiet on the next check", titles() == [], titles())

    # Seerr knows no details of number 3, and of the series in number 4 only the other season is there.
    state["seerr"].append(seerr_request(3, 999999, alice))
    state["seerr"].append(dict(seerr_request(4, 70523, alice, media_status=4, kind="tv"), seasons=[{"seasonNumber": 2, "status": 2}]))
    state["seerr"].append(seerr_request(2, 10378, alice))
    publish()
    sync()
    note = wait("the Seerr notification", lambda: mine()["notifications"], 60)[0]
    ok("a finished Seerr request is announced with its library item",
       note["title"] == "Big Buck Bunny" and note["itemId"] and note["kind"] == "available", note)
    ok("others do not see it", titles("admin") == [])
    ok("a season that is not there yet is not announced", "Dark" not in titles(), titles())
    sync()
    ok("it is announced once", len(titles()) == 1, titles())

    state["ombiShows"] = [{"title": "Pioneer One", "tvDbId": 170551, "childRequests": [
        {"id": 5, "denied": True, "deniedReason": "Too long", "requestedUser": {"userName": "admin"}}]}]
    publish()
    sync()
    declined = wait("the Ombi notification", lambda: mine("admin")["notifications"], 60)[0]
    ok("a declined Ombi request is announced", declined["kind"] == "declined" and declined["text"] == "Too long", declined)

    def hook(name, body, headers=None, query=""):
        code, result = jf.raw("/JellyNotify/Webhook/%s%s" % (name, query), "POST", body, headers, token=False)
        return code, json.loads(result) if code == 200 else result

    body = {"notification_type": "MEDIA_AVAILABLE", "subject": "Sintel (2010)", "media": {"media_type": "movie", "tmdbId": "45745"},
            "request": {"request_id": "70", "requestedBy_username": "admin"}}
    ok("webhooks need the token", hook("seerr", body)[0] == 401 and hook("seerr", body, {"Authorization": "x" * 48})[0] == 401)
    code, result = hook("seerr", body, {"Authorization": token})
    ok("the Seerr webhook works", code == 200 and result["results"] == ["queued"], (code, result))
    ok("a repeated webhook is ignored", hook("jellyseerr", body, {"Authorization": token})[1]["results"] == ["duplicate"])
    code, result = hook("radarr", {"eventType": "Download", "movie": {"title": "Big Buck Bunny", "tmdbId": 10378, "tags": ["1-admin", "kids"]}},
                        query="?token=" + token)
    ok("the Radarr webhook reads the request tag", result["results"] == ["queued", "unknown-user"], result)
    code, result = hook("ombi", {"notificationType": "RequestDeclined", "title": "Other", "type": "Movie", "requestedUser": "admin"},
                        {"Access-Token": token})
    ok("the Ombi webhook works", result["results"] == ["queued"], result)
    ok("unknown users are listed for the admin", "kids" in jf.api("/JellyNotify/Admin/Status")["unmatched"])

    code, result = hook("generic", {"user": "alice", "title": "Tears of Steel", "type": "movie", "tmdbId": 133701}, {"X-JellyNotify-Token": token})
    ok("a title that is not there yet waits", result["results"] == ["waiting"], result)
    ok("nothing is shown while waiting", "Tears of Steel" not in titles())

    settings["EnableWishlist"] = True
    jf.api(path, "POST", settings)
    jf.login("alice")
    added = jf.api("/JellyNotify/Me/Wishes", "POST", {"title": "Elephants Dream", "mediaType": "movie", "year": 2006})
    ok("a wish can be added", added["ok"], added)
    ok("the same wish is not added twice", not jf.api("/JellyNotify/Me/Wishes", "POST", {"title": "elephants dream", "mediaType": "movie", "year": 2006})["ok"])
    existing = jf.api("/JellyNotify/Me/Wishes", "POST", {"title": "Sintel", "mediaType": "movie"})
    ok("existing titles are pointed out", not existing["ok"] and existing.get("itemId"), existing)
    jf.api("/JellyNotify/Me/Wishes", "POST", {"title": "Something Else", "mediaType": "series"})
    jf.login("admin")
    wishes = jf.api("/JellyNotify/Admin/Status")["wishes"]
    other = next(w for w in wishes if w["title"] == "Something Else")
    jf.api("/JellyNotify/Admin/Wishes/" + other["id"], "POST", {"status": "declined"})
    ok("the admin can decline a wish", "Something Else" in titles())

    policy = jf.api("/Users/" + alice)["Policy"]
    jf.api("/Users/%s/Policy" % alice, "POST", dict(policy, EnableAllFolders=False, EnabledFolders=[]))
    jf.login("alice")
    ok("the test user sees no films now", len(movies()) == 0)
    secret = jf.api("/JellyNotify/Me/Wishes", "POST", {"title": "Sintel", "mediaType": "movie"})
    ok("the wishlist does not reveal titles the user may not see", secret["ok"] and not secret.get("itemId"), secret)
    wish = next(w for w in jf.api("/JellyNotify/Me")["wishes"] if w["title"] == "Sintel")
    jf.api("/JellyNotify/Me/Wishes/" + wish["id"], "DELETE")
    jf.login("admin")
    jf.api("/Users/%s/Policy" % alice, "POST", policy)

    add_movie("Tears of Steel", 2012, 133701)
    add_movie("Elephants Dream", 2006, 9761)
    jf.api("/Library/Refresh", "POST")
    wait("the new films", lambda: len(movies()) == 4)
    wait("the waiting title and the wish", lambda: {"Tears of Steel", "Elephants Dream"} <= set(titles()), 90)
    ok("both arrive once the library has them", True)

    jf.api("/JellyNotify/Admin/Broadcast", "POST", {"title": "Maintenance", "message": "Back soon."})
    ok("a message reaches everyone", "Maintenance" in titles() and "Maintenance" in titles("admin"))

    jf.login("alice")
    look = jf.api("/JellyNotify/Me")["appearance"]
    ok("a new installation starts with AMOLED and Island", (look["theme"], look["layout"], look.get("ownTheme"), look.get("ownLayout")) == ("amoled", "island", None, None), look)
    jf.api("/JellyNotify/Me/Preferences", "POST", {"theme": "neon", "layout": "toast", "accent": "#ff0000", "popups": True})
    look = jf.api("/JellyNotify/Me")["appearance"]
    ok("users keep their own look", (look["theme"], look["layout"], look["accent"]) == ("neon", "toast", "#ff0000"), look)
    jf.api("/JellyNotify/Me/Preferences", "POST", {"theme": "<script>", "layout": "x", "accent": "red;}", "popups": False})
    look = jf.api("/JellyNotify/Me")["appearance"]
    ok("invalid choices fall back to the defaults", (look["theme"], look["layout"], look.get("accent"), look["popups"]) == ("amoled", "island", None, False), look)
    ids = [n["id"] for n in jf.api("/JellyNotify/Me")["notifications"]]
    jf.api("/JellyNotify/Me/Read", "POST", {"ids": ids})
    # A page that waits is told at once, and only when something changed for its own user.
    before = jf.api("/JellyNotify/Me")["revision"]
    ok("an outdated page is answered at once", jf.api("/JellyNotify/Me/Changes?since=1")["revision"] == before)
    waiter = Jellyfin(jf.base)
    waiter.token, waiter.user = jf.token, jf.user
    answers = []
    thread = threading.Thread(target=lambda: answers.append((waiter.api("/JellyNotify/Me/Changes?since=" + before)["revision"], time.time())))
    thread.start()
    time.sleep(2)
    ok("a page waits while nothing happens", not answers, answers)
    sent = time.time()
    hook("generic", {"user": "alice", "title": "Live", "message": "Now", "status": "declined"}, {"X-JellyNotify-Token": token})
    thread.join(10)
    ok("a notification arrives within a second", answers and answers[0][0] != before and answers[0][1] - sent < 1, answers)
    ok("waiting needs a login", jf.raw("/JellyNotify/Me/Changes?since=1", token=False)[0] == 401)
    live = next(n for n in jf.api("/JellyNotify/Me")["notifications"] if n["title"] == "Live")
    jf.login("admin")
    jf.api("/JellyNotify/Me/Notifications/" + live["id"], "DELETE")
    jf.login("alice")
    ok("nobody can remove notifications of others", "Live" in titles_of(jf))
    jf.api("/JellyNotify/Me/Notifications/" + live["id"], "DELETE")
    ok("a single notification can be removed", "Live" not in titles_of(jf))
    ok("notifications can be marked as read", all(n["read"] for n in jf.api("/JellyNotify/Me")["notifications"]))
    jf.api("/JellyNotify/Me/Notifications", "DELETE")
    ok("and cleared, only the own ones", jf.api("/JellyNotify/Me")["notifications"] == [] and titles("admin") != [])
    jf.login("alice")
    jf.api("/JellyNotify/Me/Preferences", "POST", {"theme": None, "layout": None, "popups": True})
    jf.login("admin")

    jf.api("/JellyNotify/Admin/Broadcast", "POST", {"title": "Welcome", "message": "Say hello to JellyNotify."})
    hook("generic", {"user": "alice", "title": "Sintel", "type": "movie", "tmdbId": 45745}, {"X-JellyNotify-Token": token})

    log = docker("logs", tag + "-jf")
    bad = [line for line in log.splitlines() if "[ERR]" in line and "JellyNotify" in line]
    ok("no plugin errors in the server log", not bad, bad[:3])

    if keep:
        print("KEEP url=%s password=%s tag=%s work=%s" % (jf.base, PASSWORD, tag, work))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--abi", choices=sorted(IMAGES), required=True)
    parser.add_argument("--plugin-dir", required=True)
    parser.add_argument("--keep", action="store_true")
    args = parser.parse_args()
    work = tempfile.mkdtemp(prefix="jellynotify-e2e-")
    tag = "jellynotify-e2e-" + uuid.uuid4().hex[:8]
    passed = False
    try:
        run(args.abi, os.path.abspath(args.plugin_dir), work, tag, args.keep)
        passed = True
        print("All checks passed.")
    finally:
        if not passed:
            subprocess.run(["docker", "logs", "--tail", "60", tag + "-jf"], check=False)
        if not (args.keep and passed):
            for name in (tag + "-jf", tag + "-fake"):
                subprocess.run(["docker", "rm", "-f", name], capture_output=True, check=False)
            subprocess.run(["docker", "network", "rm", tag], capture_output=True, check=False)
            shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    main()
