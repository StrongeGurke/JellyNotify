"""A stand-in for Seerr and Ombi. State comes from /data/state.json."""
import json
import re
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

KEY = "e2e-key"


class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        with open("/data/state.json") as handle:
            state = json.load(handle)
        path = self.path.split("?")[0]
        if KEY not in (self.headers.get("X-Api-Key"), self.headers.get("ApiKey")):
            return self.reply(403, {})
        if path == "/api/v1/request":
            return self.reply(200, {"pageInfo": {"results": len(state["seerr"])}, "results": state["seerr"]})
        match = re.match(r"/api/v1/(movie|tv)/(\d+)$", path)
        if match:
            title = state["titles"].get(match.group(2))
            if title is None:
                return self.reply(500, {"message": "Unable to retrieve it."})
            seasons = [{"seasonNumber": number, "status": status} for number, status in state["seasons"]]
            return self.reply(200, {"title": title} if match.group(1) == "movie" else {"name": title, "mediaInfo": {"seasons": seasons}})
        if path == "/api/v1/Request/movie":
            return self.reply(200, state["ombiMovies"])
        if path == "/api/v1/Request/tv":
            return self.reply(200, state["ombiShows"])
        self.reply(404, {})

    def reply(self, code, body):
        data = json.dumps(body).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


ThreadingHTTPServer(("0.0.0.0", 8000), Handler).serve_forever()
