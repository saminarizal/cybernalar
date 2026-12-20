"""Memasukkan sumber ke basis pengetahuan dari berkas lokal di workspace atau, bila diizinkan, dari URL resmi.

Pengambilan jaringan hanya terjadi bila permintaan menyatakan `allow_network=true` (aksi eksplisit pengguna
"Perbarui basis pengetahuan"; .NET menolaknya saat mode luring). Hanya URL resmi di bawah yang dipakai.
"""

from __future__ import annotations

import hashlib
import io
import json
import re
import zipfile
from pathlib import Path
from typing import Any

import httpx

from app.kb.sources import (
    SOURCES,
    Document,
    SourceMeta,
    cheatsheet_files,
    cheatsheet_uri,
    parse_cve_json5,
    parse_cwe_xml,
    parse_markdown_files,
    parse_osv,
    parse_pdf,
    top10_2025_files,
    top10_uri,
)

MAX_DOWNLOAD = 150 * 1024 * 1024
OFFICIAL = {
    "mitre-cwe": "https://cwe.mitre.org/data/xml/cwec_latest.xml.zip",
    "nist-sp-800-218": "https://nvlpubs.nist.gov/nistpubs/SpecialPublications/NIST.SP.800-218.pdf",
    "owasp-cheatsheets": "OWASP/CheatSheetSeries@master",
    "owasp-top10-2025": "OWASP/Top10@master",
}
_CVE = re.compile(r"^CVE-(\d{4})-(\d{4,})$")
_GHSA = re.compile(r"^GHSA(-[23456789cfghjmpqrvwx]{4}){3}$")


class IngestError(ValueError):
    pass


def _get(client: httpx.Client, url: str) -> bytes:
    with client.stream("GET", url) as resp:
        if resp.status_code != 200:
            raise IngestError(f"Unduhan gagal (HTTP {resp.status_code}) dari {url}")
        buf = bytearray()
        for part in resp.iter_bytes():
            buf.extend(part)
            if len(buf) > MAX_DOWNLOAD:
                raise IngestError("Unduhan melebihi batas ukuran.")
        return bytes(buf)


def _client(timeout: float = 120.0) -> httpx.Client:
    return httpx.Client(timeout=timeout, follow_redirects=True, headers={"User-Agent": "CyberNalar-KB/1"})


def _repo_files(data: bytes, picker: Any) -> list[tuple[str, str]]:
    """Mengekstrak berkas Markdown dari zip repo GitHub tanpa menulis ke disk (aman dari path traversal)."""
    out: list[tuple[str, str]] = []
    with zipfile.ZipFile(io.BytesIO(data)) as zf:
        names = [n for n in zf.namelist() if n.endswith(".md") and ".." not in n]
        top = names[0].split("/")[0] + "/" if names else ""
        for name in names:
            rel = name[len(top) :]
            if picker(rel):
                out.append((rel, zf.read(name).decode("utf-8", errors="replace")))
    return sorted(out)


def _git_head(root: Path) -> str | None:
    head = root / ".git" / "HEAD"
    if not head.exists():
        return None
    ref = head.read_text().strip()
    if ref.startswith("ref: "):
        target = root / ".git" / ref[5:]
        if target.exists():
            return target.read_text().strip()[:12]
        packed = root / ".git" / "packed-refs"
        if packed.exists():
            for line in packed.read_text().splitlines():
                if line.endswith(ref[5:]):
                    return line.split()[0][:12]
        return None
    return ref[:12]


def _short_sha(data: bytes) -> str:
    return "sha256-" + hashlib.sha256(data).hexdigest()[:12]


def from_local(
    source_id: str, path: Path, version: str | None = None, user_meta: dict[str, Any] | None = None
) -> tuple[SourceMeta, str, list[Document]]:
    if source_id == "user-document":
        return _user_document(path, user_meta or {})
    meta = SOURCES.get(source_id)
    if meta is None:
        raise IngestError(f"Sumber tidak dikenal: {source_id}")
    if source_id == "mitre-cwe":
        data = path.read_bytes()
        v, docs = parse_cwe_xml(data)
        return meta, version or v, docs
    if source_id in ("owasp-cheatsheets", "owasp-top10-2025"):
        if path.is_dir():
            files = cheatsheet_files(path) if source_id == "owasp-cheatsheets" else top10_2025_files(path)
            v = version or _git_head(path)  # type: ignore[assignment]
        else:
            data = path.read_bytes()
            picker = (
                (lambda r: r.startswith("cheatsheets/"))
                if source_id == "owasp-cheatsheets"
                else (lambda r: re.match(r"2025/docs/en/A\d\d_2025-", r) is not None)
            )
            files = _repo_files(data, picker)
            v = version or _short_sha(data)
        uri_for = cheatsheet_uri if source_id == "owasp-cheatsheets" else top10_uri
        if not files:
            raise IngestError("Tidak ada berkas Markdown yang cocok di sumber.")
        return meta, v or "unknown", parse_markdown_files(files, source_id, uri_for)
    if source_id == "nist-sp-800-218":
        data = path.read_bytes()
        return (
            meta,
            version or _short_sha(data),
            parse_pdf(data, source_id, meta.title, "https://doi.org/10.6028/NIST.SP.800-218"),
        )
    if source_id in ("cve", "github-advisories"):
        records = sorted(path.glob("*.json")) if path.is_dir() else [path]
        parser = parse_cve_json5 if source_id == "cve" else parse_osv
        docs = [parser(f.read_bytes()) for f in records]
        digest = hashlib.sha256(b"".join(f.read_bytes() for f in records)).hexdigest()[:12]
        return meta, version or f"set-{digest}", docs
    raise IngestError(f"Sumber {source_id} tidak dapat dimuat dari berkas lokal.")


def _user_document(path: Path, info: dict[str, Any]) -> tuple[SourceMeta, str, list[Document]]:
    """Dokumen pengguna (mis. publikasi akademik berlisensi terbuka). Lisensi wajib dinyatakan pengguna."""
    lic = str(info.get("license", "")).strip()
    title = str(info.get("title", "")).strip()
    if not lic or not title:
        raise IngestError("Dokumen pengguna wajib memiliki judul dan lisensi.")
    slug = re.sub(r"[^a-z0-9]+", "-", title.lower()).strip("-")[:40] or "dokumen"
    meta = SourceMeta(
        f"user-{slug}",
        title,
        str(info.get("publisher", "Pengguna")),
        lic,
        str(info.get("license_url", "")),
        str(info.get("uri", "")),
        "user",
    )
    data = path.read_bytes()
    # Berkas di workspace disimpan bernama hash tanpa ekstensi: jenis ditentukan dari isi, bukan nama.
    if data[:5] == b"%PDF-":
        docs = parse_pdf(data, meta.source_id, title, meta.homepage or f"file:{path.name}")
    else:
        docs = parse_markdown_files(
            [(path.name, data.decode("utf-8", errors="replace"))],
            meta.source_id,
            lambda _r: meta.homepage or f"file:{path.name}",
        )
    return meta, _short_sha(data), docs


def fetch(
    source_id: str, ids: list[str] | None = None, timeout: float = 120.0
) -> tuple[SourceMeta, str, list[Document]]:
    """Ambil dari URL resmi. `ids` wajib untuk `cve` dan `github-advisories` (hanya rekaman yang
    dibutuhkan)."""
    meta = SOURCES.get(source_id)
    if meta is None:
        raise IngestError(f"Sumber tidak dikenal: {source_id}")
    with _client(timeout) as client:
        if source_id == "mitre-cwe":
            v, docs = parse_cwe_xml(_get(client, OFFICIAL[source_id]))
            return meta, v, docs
        if source_id == "nist-sp-800-218":
            data = _get(client, OFFICIAL[source_id])
            return (
                meta,
                _short_sha(data),
                parse_pdf(data, source_id, meta.title, "https://doi.org/10.6028/NIST.SP.800-218"),
            )
        if source_id in ("owasp-cheatsheets", "owasp-top10-2025"):
            repo, branch = OFFICIAL[source_id].split("@")
            commit = json.loads(_get(client, f"https://api.github.com/repos/{repo}/commits/{branch}"))["sha"]
            data = _get(client, f"https://codeload.github.com/{repo}/zip/{commit}")
            picker = (
                (lambda r: r.startswith("cheatsheets/"))
                if source_id == "owasp-cheatsheets"
                else (lambda r: re.match(r"2025/docs/en/A\d\d_2025-", r) is not None)
            )
            uri_for = cheatsheet_uri if source_id == "owasp-cheatsheets" else top10_uri
            return meta, commit[:12], parse_markdown_files(_repo_files(data, picker), source_id, uri_for)
        if not ids:
            raise IngestError("Daftar ID wajib untuk sumber rekaman kerentanan.")
        docs, raw = [], b""
        for vid in sorted(set(ids))[:500]:
            if source_id == "cve":
                m = _CVE.match(vid)
                if not m:
                    raise IngestError(f"ID CVE tidak valid: {vid}")
                bucket = f"{int(m.group(2)) // 1000}xxx"
                data = _get(
                    client,
                    f"https://raw.githubusercontent.com/CVEProject/cvelistV5/main/cves/{m.group(1)}/{bucket}/{vid}.json",
                )
                docs.append(parse_cve_json5(data))
            else:
                if not _GHSA.match(vid):
                    raise IngestError(f"ID GHSA tidak valid: {vid}")
                data = _get(client, f"https://api.osv.dev/v1/vulns/{vid}")
                docs.append(parse_osv(data))
            raw += data
        return meta, "set-" + hashlib.sha256(raw).hexdigest()[:12], docs
