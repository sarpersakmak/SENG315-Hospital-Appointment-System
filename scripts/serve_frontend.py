#!/usr/bin/env python3
"""
Serves frontend/ for local development WITHOUT browser caching, so every change to index.html,
app.js or styles.css is visible on a normal page refresh.

    python scripts/serve_frontend.py            # http://localhost:5500
    python scripts/serve_frontend.py 8000       # another port

(`python -m http.server` sends no cache headers, so browsers may keep showing an old version.)
"""
import functools
import http.server
import pathlib
import sys

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 5500
ROOT = pathlib.Path(__file__).resolve().parent.parent / "frontend"


class NoCacheHandler(http.server.SimpleHTTPRequestHandler):
    def end_headers(self):
        self.send_header("Cache-Control", "no-store, no-cache, must-revalidate, max-age=0")
        self.send_header("Pragma", "no-cache")
        self.send_header("Expires", "0")
        super().end_headers()

    def send_head(self):
        # Never answer "304 Not Modified" from an old browser copy: always send the current file.
        del self.headers["If-Modified-Since"]
        del self.headers["If-None-Match"]
        return super().send_head()


if __name__ == "__main__":
    handler = functools.partial(NoCacheHandler, directory=str(ROOT))
    with http.server.ThreadingHTTPServer(("", PORT), handler) as server:
        print(f"Serving {ROOT} on http://localhost:{PORT} (no browser cache) - Ctrl+C to stop")
        server.serve_forever()
