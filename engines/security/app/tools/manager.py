"""Pengelola alat pemindai (ADR-0025): unduh rilis resmi, periksa SHA-256, ekstrak aman, pasang.

Alat tidak dibundel. Versi, alamat, ukuran, dan hash dipatok di `manifest.json`; berkas yang
tidak cocok dibuang dan tidak pernah dijalankan. Unduhan hanya mengikuti pengalihan ke host
GitHub yang tercantum di `ALLOWED_DOWNLOAD_HOSTS`.
"""

from __future__ import annotations

import hashlib
import json
import os
import platform
import shutil
import stat
import tarfile
import tempfile
import urllib.parse
import urllib.request
import zipfile
from collections.abc import Callable
from dataclasses import dataclass
from functools import lru_cache
from pathlib import Path, PurePosixPath
from typing import Any

from app.core.problems import ProblemCode, ProblemError

MANIFEST_PATH = Path(__file__).with_name("manifest.json")
ALLOWED_DOWNLOAD_HOSTS = frozenset(
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "codeload.github.com",
    }
)
MAX_EXTRACTED_BYTES = 3 * 1024 * 1024 * 1024
MAX_MEMBERS = 200_000
CHUNK = 1024 * 1024
MARKER = ".cybernalar-tool.json"

Progress = Callable[[int, int | None], None]
Cancelled = Callable[[], bool]


@dataclass(frozen=True, slots=True)
class Artifact:
    url: str
    sha256: str
    size: int
    archive: str  # zip | tar.gz | raw
    executable: str


@dataclass(frozen=True, slots=True)
class ToolEntry:
    tool_id: str
    name: str
    version: str
    license: str
    homepage: str
    hash_source: str
    data_hosts: tuple[str, ...]
    requires: tuple[str, ...]
    artifacts: dict[str, Artifact]


@lru_cache(maxsize=1)
def load_manifest(path: Path = MANIFEST_PATH) -> dict[str, ToolEntry]:
    if not path.is_file():
        return {}
    raw = json.loads(path.read_text(encoding="utf-8"))
    entries: dict[str, ToolEntry] = {}
    for item in raw["tools"]:
        arts = {plat: Artifact(**a) for plat, a in item["artifacts"].items()}
        entries[item["id"]] = ToolEntry(
            tool_id=item["id"],
            name=item["name"],
            version=item["version"],
            license=item["license"],
            homepage=item["homepage"],
            hash_source=item["hash_source"],
            data_hosts=tuple(item.get("data_hosts", ())),
            requires=tuple(item.get("requires", ())),
            artifacts=arts,
        )
    return entries


def platform_key() -> str | None:
    machine = platform.machine().lower()
    arm = machine in {"arm64", "aarch64"}
    x64 = machine in {"x86_64", "amd64"}
    if os.name == "nt":
        return "windows-x64" if x64 else None
    if platform.system() == "Darwin":
        return "macos-arm64" if arm else "macos-x64" if x64 else None
    if platform.system() == "Linux" and x64:
        return "linux-x64"
    return None


class _SafeRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):  # type: ignore[no-untyped-def]
        _check_url(newurl)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def _check_url(url: str) -> None:
    parsed = urllib.parse.urlsplit(url)
    if parsed.scheme != "https" or (parsed.hostname or "") not in ALLOWED_DOWNLOAD_HOSTS or parsed.username:
        raise ProblemError(
            ProblemCode.VALIDATION_FAILED, 400, f"Download host not allowed: {parsed.hostname}."
        )


class ToolManager:
    def __init__(
        self, data_dir: Path, manifest: dict[str, ToolEntry] | None = None, plat: str | None = None
    ) -> None:
        self.root = Path(data_dir) / "tools"
        self.manifest = manifest if manifest is not None else load_manifest()
        self.platform = plat if plat is not None else platform_key()

    # ------------------------------------------------------------------ status

    def entry(self, tool_id: str) -> ToolEntry:
        entry = self.manifest.get(tool_id)
        if entry is None:
            raise ProblemError(ProblemCode.VALIDATION_FAILED, 400, f"Unknown tool: {tool_id}.")
        return entry

    def artifact(self, tool_id: str) -> Artifact:
        entry = self.entry(tool_id)
        art = entry.artifacts.get(self.platform or "")
        if art is None:
            raise ProblemError(
                ProblemCode.NOT_IMPLEMENTED, 501, f"{entry.name} has no official build for this platform."
            )
        return art

    def install_dir(self, tool_id: str) -> Path:
        return self.root / tool_id / self.entry(tool_id).version

    def is_installed(self, tool_id: str) -> bool:
        try:
            marker = json.loads((self.install_dir(tool_id) / MARKER).read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return False
        art = self.artifact(tool_id)
        return bool(
            marker.get("sha256") == art.sha256 and marker.get("version") == self.entry(tool_id).version
        )

    def status(self) -> list[dict[str, Any]]:
        out = []
        for entry in self.manifest.values():
            art = entry.artifacts.get(self.platform or "")
            out.append(
                {
                    "id": entry.tool_id,
                    "name": entry.name,
                    "version": entry.version,
                    "license": entry.license,
                    "homepage": entry.homepage,
                    "hash_source": entry.hash_source,
                    "available": art is not None,
                    "installed": art is not None and self.is_installed(entry.tool_id),
                    "download_bytes": art.size if art else None,
                    "sha256": art.sha256 if art else None,
                    "data_hosts": list(entry.data_hosts),
                    "requires": list(entry.requires),
                }
            )
        return out

    def install_order(self, tool_ids: list[str]) -> list[str]:
        order: list[str] = []

        def visit(tid: str, depth: int = 0) -> None:
            if depth > 4:
                raise ProblemError(ProblemCode.INTERNAL, 500, "Tool dependency cycle in the manifest.")
            for dep in self.entry(tid).requires:
                visit(dep, depth + 1)
            if tid not in order:
                order.append(tid)

        for tid in tool_ids:
            visit(tid)
        return order

    def resolve(self, tool_id: str) -> Path:
        """Path berkas utama alat terpasang (executable, atau folder untuk data seperti aturan)."""
        if not self.is_installed(tool_id):
            raise ProblemError(
                ProblemCode.VALIDATION_FAILED, 409, f"{self.entry(tool_id).name} is not installed yet."
            )
        base = self.install_dir(tool_id) / "content"
        art = self.artifact(tool_id)
        if not art.executable:
            return _single_top(base)
        return _find_executable(base, art.executable)

    # ------------------------------------------------------------------ install

    def install(
        self, tool_id: str, progress: Progress | None = None, cancelled: Cancelled | None = None
    ) -> dict[str, Any]:
        entry = self.entry(tool_id)
        art = self.artifact(tool_id)
        if self.is_installed(tool_id):
            return {"id": tool_id, "version": entry.version, "sha256": art.sha256, "downloaded": False}
        _check_url(art.url)
        self.root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=self.root, prefix=".dl-") as tmp:
            tmpdir = Path(tmp)
            blob = tmpdir / "download"
            self._download(art, blob, progress, cancelled)
            content = tmpdir / "content"
            content.mkdir()
            if art.archive == "zip":
                _extract_zip(blob, content)
            elif art.archive == "tar.gz":
                _extract_tar(blob, content)
            elif art.archive == "raw":
                target = content / PurePosixPath(art.executable).name
                shutil.move(str(blob), target)
            else:
                raise ProblemError(ProblemCode.INTERNAL, 500, f"Unknown archive type {art.archive}.")
            if art.executable:
                exe = _find_executable(content, art.executable)
                exe.chmod(exe.stat().st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
            (tmpdir / MARKER).write_text(
                json.dumps({"id": tool_id, "version": entry.version, "sha256": art.sha256, "url": art.url}),
                encoding="utf-8",
            )
            final = self.install_dir(tool_id)
            if final.exists():
                shutil.rmtree(final)
            final.parent.mkdir(parents=True, exist_ok=True)
            staged = tmpdir / "staged"
            staged.mkdir()
            shutil.move(str(content), staged / "content")
            shutil.move(str(tmpdir / MARKER), staged / MARKER)
            os.replace(staged, final)
        return {"id": tool_id, "version": entry.version, "sha256": art.sha256, "downloaded": True}

    def _open(self, req: urllib.request.Request) -> Any:
        return urllib.request.build_opener(_SafeRedirect).open(req, timeout=60)

    def _download(
        self, art: Artifact, dest: Path, progress: Progress | None, cancelled: Cancelled | None
    ) -> None:
        req = urllib.request.Request(  # noqa: S310 - _check_url hanya mengizinkan https ke host GitHub
            art.url, headers={"User-Agent": "CyberNalar-tool-manager"}
        )
        digest = hashlib.sha256()
        done = 0
        try:
            with self._open(req) as resp, dest.open("wb") as fh:
                _check_url(resp.geturl())
                while True:
                    if cancelled is not None and cancelled():
                        raise ProblemError(ProblemCode.CANCELLED, 499, "Download stopped.")
                    chunk = resp.read(CHUNK)
                    if not chunk:
                        break
                    done += len(chunk)
                    if done > art.size:
                        raise ProblemError(
                            ProblemCode.HASH_MISMATCH, 409, "Download is larger than the pinned size."
                        )
                    digest.update(chunk)
                    fh.write(chunk)
                    if progress is not None:
                        progress(done, art.size)
        except OSError as exc:
            raise ProblemError(
                ProblemCode.INTERNAL, 502, f"Download failed: {exc.__class__.__name__}.", retriable=True
            ) from exc
        if done != art.size or digest.hexdigest() != art.sha256:
            dest.unlink(missing_ok=True)
            raise ProblemError(
                ProblemCode.HASH_MISMATCH,
                409,
                "The downloaded file does not match the pinned SHA-256; it was deleted and not run.",
            )


# ---------------------------------------------------------------------- extraction


def _safe_relative(name: str) -> PurePosixPath:
    path = PurePosixPath(name.replace("\\", "/"))
    if path.is_absolute() or ".." in path.parts or (path.parts and ":" in path.parts[0]):
        raise ProblemError(
            ProblemCode.SCHEMA_INVALID, 422, f"Archive entry outside the target folder: {name}."
        )
    return path


def _extract_zip(blob: Path, dest: Path) -> None:
    total = 0
    with zipfile.ZipFile(blob) as zf:
        infos = zf.infolist()
        if len(infos) > MAX_MEMBERS:
            raise ProblemError(ProblemCode.TOO_LARGE, 413, "Archive has too many entries.")
        for info in infos:
            rel = _safe_relative(info.filename)
            mode = (info.external_attr >> 16) & 0o177777
            if stat.S_ISLNK(mode):
                raise ProblemError(
                    ProblemCode.SCHEMA_INVALID, 422, "Links inside zip archives are not accepted."
                )
            total += info.file_size
            if total > MAX_EXTRACTED_BYTES:
                raise ProblemError(ProblemCode.TOO_LARGE, 413, "Archive expands beyond the size limit.")
            target = dest.joinpath(*rel.parts)
            if info.is_dir():
                target.mkdir(parents=True, exist_ok=True)
                continue
            target.parent.mkdir(parents=True, exist_ok=True)
            with zf.open(info) as src, target.open("wb") as out:
                shutil.copyfileobj(src, out, CHUNK)
            if mode & 0o111:
                target.chmod(0o755)


def _extract_tar(blob: Path, dest: Path) -> None:
    total = 0
    count = 0
    with tarfile.open(blob, "r:gz") as tf:
        for member in tf:
            count += 1
            if count > MAX_MEMBERS:
                raise ProblemError(ProblemCode.TOO_LARGE, 413, "Archive has too many entries.")
            rel = _safe_relative(member.name)
            if member.isdev() or member.islnk():
                raise ProblemError(
                    ProblemCode.SCHEMA_INVALID, 422, "Device or hard-link entries are not accepted."
                )
            if member.issym():
                link = PurePosixPath(member.linkname)
                resolved = (PurePosixPath(*rel.parts[:-1]) / link) if not link.is_absolute() else None
                if resolved is None or _escapes(resolved):
                    raise ProblemError(
                        ProblemCode.SCHEMA_INVALID, 422, "Symbolic link points outside the archive."
                    )
            total += member.size
            if total > MAX_EXTRACTED_BYTES:
                raise ProblemError(ProblemCode.TOO_LARGE, 413, "Archive expands beyond the size limit.")
            tf.extract(member, dest, filter="data")


def _escapes(path: PurePosixPath) -> bool:
    depth = 0
    for part in path.parts:
        if part == "..":
            depth -= 1
        elif part not in ("", "."):
            depth += 1
        if depth < 0:
            return True
    return False


def _single_top(base: Path) -> Path:
    children = [c for c in base.iterdir() if not c.name.startswith(".")]
    return children[0] if len(children) == 1 and children[0].is_dir() else base


def _find_executable(base: Path, relative: str) -> Path:
    rel = PurePosixPath(relative)
    for root in (base, _single_top(base)):
        candidate = root.joinpath(*rel.parts)
        if candidate.is_file():
            return candidate
    name = rel.name
    for depth_root, _dirs, files in os.walk(base):
        if len(Path(depth_root).relative_to(base).parts) > 5:
            continue
        if name in files:
            return Path(depth_root) / name
    raise ProblemError(ProblemCode.INTERNAL, 500, f"Executable {relative} not found after extraction.")
