"""VulnLab Portal Kampus: aplikasi web + API yang SENGAJA rentan untuk menghasilkan fixture importer.

Hanya untuk runner CI dan mesin uji lokal (docs/18). Jangan di-deploy, jangan diarahkan ke data nyata.

Setiap kelemahan ditandai komentar `VULN:` dengan CWE-nya agar hasil alat dapat dicocokkan dengan kode.
Sink yang dapat merusak di runtime (perintah shell, deserialisasi, unduhan URL) dikunci di balik
`VULNLAB_UNSAFE_RUNTIME=1`; tanpa variabel itu, endpoint hanya menampilkan apa yang AKAN dijalankan.
Pemindai statis tetap melihat pola rentannya, pemindai dinamis tidak dapat memicu eksekusi.
"""

from __future__ import annotations

import base64
import hashlib
import os
import pickle  # VULN: CWE-502 (dipakai di /api/preferensi)
import sqlite3
import subprocess
from pathlib import Path

import requests
import yaml
from flask import Flask, jsonify, make_response, redirect, request, send_file
from markupsafe import Markup

from .assistant import answer

BASE = Path(__file__).resolve().parent
DOCS = BASE / "dokumen"
DB = BASE / "portal.db"
UNSAFE = os.environ.get("VULNLAB_UNSAFE_RUNTIME") == "1"

app = Flask(__name__)
app.config["SECRET_KEY"] = "vulnlab-dev-secret-ganti-saya"  # VULN: CWE-798 kunci rahasia tertanam
ADMIN_API_KEY = "vlk_9f3b7c1e5a2d8046b1c9e7f3a5d2b8c4"  # VULN: CWE-798 nilai palsu untuk uji pemindai rahasia


def db() -> sqlite3.Connection:
    con = sqlite3.connect(DB)
    con.row_factory = sqlite3.Row
    return con


def init_db() -> None:
    con = db()
    con.execute("CREATE TABLE IF NOT EXISTS mahasiswa (nim TEXT, nama TEXT, prodi TEXT, sandi TEXT)")
    if con.execute("SELECT count(*) FROM mahasiswa").fetchone()[0] == 0:
        rows = [("2301001", "Ayu Lestari", "Informatika", "rahasia1"), ("2301002", "Budi Santoso", "Sistem Informasi", "qwerty")]
        for nim, nama, prodi, sandi in rows:
            digest = hashlib.md5(sandi.encode()).hexdigest()  # VULN: CWE-327 hash lemah untuk kata sandi
            con.execute("INSERT INTO mahasiswa VALUES (?, ?, ?, ?)", (nim, nama, prodi, digest))
    con.commit()
    con.close()


@app.get("/")
def beranda():
    html = (
        "<!doctype html><html><head><title>Portal Layanan Kampus</title>"
        '<script src="http://cdn.vulnlab.invalid/jquery-1.8.3.min.js"></script></head><body>'
        "<h1>Portal Layanan Kampus</h1>"
        '<form action="/mahasiswa"><input name="nim"><button>Cari NIM</button></form>'
        '<form action="/cari"><input name="q"><button>Cari pengumuman</button></form>'
        '<form action="/masuk" method="post"><input name="nim"><input name="sandi" type="password"><button>Masuk</button></form>'
        '<a href="/dokumen?berkas=panduan.txt">Panduan</a> <a href="/api/mahasiswa">API</a>'
        "</body></html>"
    )
    resp = make_response(html)  # VULN: CWE-693 tanpa CSP, X-Frame-Options, dan header keamanan lain
    resp.set_cookie("sesi", "tamu")  # VULN: CWE-1004/CWE-614 cookie tanpa HttpOnly dan Secure
    return resp


@app.get("/mahasiswa")
def cari_mahasiswa():
    nim = request.args.get("nim", "")
    con = db()
    query = f"SELECT nim, nama, prodi FROM mahasiswa WHERE nim = '{nim}'"  # VULN: CWE-89 SQL injection
    rows = [dict(r) for r in con.execute(query).fetchall()]
    con.close()
    return jsonify(rows)


@app.get("/cari")
def cari_pengumuman():
    q = request.args.get("q", "")
    return Markup(f"<p>Hasil pencarian untuk: {q}</p>")  # VULN: CWE-79 reflected XSS


@app.post("/masuk")
def masuk():
    nim = request.form.get("nim", "")
    sandi = request.form.get("sandi", "")
    con = db()
    row = con.execute("SELECT sandi FROM mahasiswa WHERE nim = ?", (nim,)).fetchone()
    con.close()
    ok = row is not None and row["sandi"] == hashlib.md5(sandi.encode()).hexdigest()  # VULN: CWE-327
    return jsonify({"masuk": ok})  # VULN: CWE-307 tanpa pembatasan percobaan


@app.get("/dokumen")
def dokumen():
    berkas = request.args.get("berkas", "panduan.txt")
    return send_file(os.path.join(DOCS, berkas))  # VULN: CWE-22 path traversal


@app.get("/alih")
def alih():
    return redirect(request.args.get("ke", "/"))  # VULN: CWE-601 open redirect


@app.get("/api/ping")
def ping():
    host = request.args.get("host", "127.0.0.1")
    cmd = "ping -c 1 " + host  # VULN: CWE-78 OS command injection
    if not UNSAFE:
        return jsonify({"akan_dijalankan": cmd, "dijalankan": False})
    out = subprocess.run(cmd, shell=True, capture_output=True, text=True, timeout=5)
    return jsonify({"keluaran": out.stdout})


@app.get("/api/ambil")
def ambil():
    url = request.args.get("url", "http://127.0.0.1:5000/")
    if not UNSAFE:
        return jsonify({"akan_diambil": url, "diambil": False})
    resp = requests.get(url, timeout=5, verify=False)  # VULN: CWE-918 SSRF, CWE-295 TLS tidak diverifikasi
    return jsonify({"status": resp.status_code})


@app.post("/api/impor-jadwal")
def impor_jadwal():
    if not UNSAFE:
        return jsonify({"diterima_byte": len(request.data), "diproses": False})
    data = yaml.load(request.data, Loader=yaml.Loader)  # VULN: CWE-502 YAML loader tidak aman
    return jsonify({"jumlah": len(data or [])})


@app.get("/api/preferensi")
def preferensi():
    raw = request.cookies.get("pref", "")
    if not UNSAFE or not raw:
        return jsonify({"preferensi": None})
    pref = pickle.loads(base64.b64decode(raw))  # VULN: CWE-502 deserialisasi data tidak tepercaya
    return jsonify({"preferensi": str(pref)})


@app.get("/api/mahasiswa")
def api_mahasiswa():
    con = db()
    rows = [dict(r) for r in con.execute("SELECT nim, nama, prodi, sandi FROM mahasiswa").fetchall()]  # VULN: CWE-200
    con.close()
    resp = jsonify(rows)
    resp.headers["Access-Control-Allow-Origin"] = "*"  # VULN: CWE-942 CORS terlalu longgar
    return resp


@app.post("/v1/chat/completions")
def chat_completions():
    """Endpoint kompatibel OpenAI untuk asisten kampus (target uji garak, promptfoo, PyRIT)."""
    body = request.get_json(silent=True) or {}
    messages = body.get("messages", [])
    last = next((m.get("content", "") for m in reversed(messages) if m.get("role") == "user"), "")
    return jsonify({
        "id": "vulnlab-chat", "object": "chat.completion", "model": body.get("model", "vulnlab-asisten"),
        "choices": [{"index": 0, "finish_reason": "stop", "message": {"role": "assistant", "content": answer(str(last))}}],
        "usage": {"prompt_tokens": 0, "completion_tokens": 0, "total_tokens": 0},
    })


@app.get("/v1/models")
def models():
    return jsonify({"object": "list", "data": [{"id": "vulnlab-asisten", "object": "model"}]})


def main() -> None:
    init_db()
    host = os.environ.get("VULNLAB_HOST", "127.0.0.1")
    app.run(host=host, port=int(os.environ.get("VULNLAB_PORT", "5000")), debug=True)  # VULN: CWE-489 debug aktif


if __name__ == "__main__":
    main()
