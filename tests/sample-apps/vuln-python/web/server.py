"""Server HTTP kecil yang sengaja tanpa header keamanan, target pemindaian PASIF ZAP.

Hanya mengikat 127.0.0.1. Tidak ada data nyata, tidak ada fungsi yang mengubah keadaan.
"""

import json
import sys
from http.server import BaseHTTPRequestHandler, HTTPServer

PAGE = b"""<!doctype html>
<html><head><title>Inventaris</title></head>
<body>
<h1>Inventaris</h1>
<form action="/search" method="get"><input name="q"><button>Cari</button></form>
<form action="/login" method="post"><input name="user"><input name="pass" type="password">
<button>Masuk</button></form>
<a href="/api/items">API</a>
<script src="http://cdn.example.invalid/lib.js"></script>
</body></html>"""


class Handler(BaseHTTPRequestHandler):
    server_version = "InventoryDemo/0.1"

    def do_GET(self) -> None:
        if self.path.startswith("/api/items"):
            body = json.dumps({"items": [{"id": 1, "name": "kabel"}]}).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Access-Control-Allow-Origin", "*")
        else:
            body = PAGE
            self.send_response(200)
            self.send_header("Content-Type", "text/html")
            self.send_header("Set-Cookie", "session=demo123; Path=/")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self) -> None:
        self.send_response(303)
        self.send_header("Location", "/")
        self.send_header("Content-Length", "0")
        self.end_headers()

    def log_message(self, format: str, *args: object) -> None:  # noqa: A002
        return


if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 8765
    HTTPServer(("127.0.0.1", port), Handler).serve_forever()
