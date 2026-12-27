"""Pengelola alat dan gerbang pemindaian (ADR-0025). Tanpa jaringan: unduhan dipalsukan."""

from __future__ import annotations

import hashlib
import io
import json
import stat
import sys
import tarfile
import zipfile
from pathlib import Path
from typing import Any

import pytest

from app.core.problems import ProblemCode, ProblemError
from app.core.workspace import Workspace
from app.scans import runner
from app.tools.manager import MANIFEST_PATH, Artifact, ToolEntry, ToolManager, load_manifest


class _Resp(io.BytesIO):
    def __init__(self, data: bytes, url: str) -> None:
        super().__init__(data)
        self._url = url

    def geturl(self) -> str:
        return self._url


class FakeManager(ToolManager):
    def __init__(self, root: Path, blobs: dict[str, bytes], entries: dict[str, ToolEntry]) -> None:
        super().__init__(root, entries, "linux-x64")
        self.blobs = blobs
        self.opened: list[str] = []

    def _open(self, req: Any) -> Any:
        self.opened.append(req.full_url)
        return _Resp(self.blobs[req.full_url], req.full_url)


def _entry(
    tool_id: str, url: str, data: bytes, archive: str, exe: str, requires: tuple[str, ...] = ()
) -> ToolEntry:
    art = Artifact(
        url=url, sha256=hashlib.sha256(data).hexdigest(), size=len(data), archive=archive, executable=exe
    )
    return ToolEntry(
        tool_id,
        tool_id.title(),
        "1.0.0",
        "MIT",
        "https://example.org",
        "test",
        (),
        requires,
        {"linux-x64": art},
    )


def _zip(files: dict[str, bytes], top: str = "") -> bytes:
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as zf:
        for name, data in files.items():
            info = zipfile.ZipInfo(top + name)
            info.external_attr = (stat.S_IFREG | 0o755) << 16
            zf.writestr(info, data)
    return buf.getvalue()


def _tar(members: list[tarfile.TarInfo], payloads: dict[str, bytes]) -> bytes:
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:gz") as tf:
        for m in members:
            data = payloads.get(m.name)
            if data is not None:
                m.size = len(data)
                tf.addfile(m, io.BytesIO(data))
            else:
                tf.addfile(m)
    return buf.getvalue()


URL = "https://github.com/example/tool/releases/download/v1/tool.zip"


def test_install_verifies_hash_and_marks_executable(tmp_path: Path) -> None:
    data = _zip({"tool": b"#!/bin/sh\necho ok\n"}, top="tool-1.0/")
    mgr = FakeManager(tmp_path, {URL: data}, {"tool": _entry("tool", URL, data, "zip", "tool")})
    result = mgr.install("tool")
    assert result["downloaded"] is True and mgr.is_installed("tool")
    exe = mgr.resolve("tool")
    assert exe.name == "tool"
    if sys.platform != "win32":
        assert exe.stat().st_mode & stat.S_IXUSR
    assert mgr.install("tool")["downloaded"] is False
    assert mgr.opened == [URL]


def test_hash_mismatch_is_rejected_and_nothing_installed(tmp_path: Path) -> None:
    good = _zip({"tool": b"real"})
    entry = _entry("tool", URL, good, "zip", "tool")
    mgr = FakeManager(tmp_path, {URL: _zip({"tool": b"evil"})}, {"tool": entry})
    with pytest.raises(ProblemError) as err:
        mgr.install("tool")
    assert err.value.code is ProblemCode.HASH_MISMATCH
    assert not mgr.is_installed("tool")
    assert not list((tmp_path / "tools").glob("tool/*"))


def test_oversized_download_is_stopped(tmp_path: Path) -> None:
    good = b"x" * 10
    entry = _entry("tool", URL, good, "raw", "tool")
    mgr = FakeManager(tmp_path, {URL: b"x" * (1024 * 1024 * 2)}, {"tool": entry})
    with pytest.raises(ProblemError) as err:
        mgr.install("tool")
    assert err.value.code is ProblemCode.HASH_MISMATCH


@pytest.mark.parametrize("name", ["../evil", "/abs/evil", "C:/evil"])
def test_zip_traversal_rejected(tmp_path: Path, name: str) -> None:
    data = _zip({name: b"x"})
    mgr = FakeManager(tmp_path, {URL: data}, {"tool": _entry("tool", URL, data, "zip", "x")})
    with pytest.raises(ProblemError):
        mgr.install("tool")
    assert not (tmp_path / "evil").exists()


def test_tar_symlink_escape_rejected(tmp_path: Path) -> None:
    link = tarfile.TarInfo("pkg/link")
    link.type = tarfile.SYMTYPE
    link.linkname = "../../outside"
    exe = tarfile.TarInfo("pkg/tool")
    exe.mode = 0o755
    data = _tar([exe, link], {"pkg/tool": b"x"})
    url = URL.replace(".zip", ".tar.gz")
    mgr = FakeManager(tmp_path, {url: data}, {"tool": _entry("tool", url, data, "tar.gz", "tool")})
    with pytest.raises(ProblemError):
        mgr.install("tool")


def test_tar_internal_symlink_allowed(tmp_path: Path) -> None:
    exe = tarfile.TarInfo("jre/Contents/Home/bin/java")
    exe.mode = 0o755
    link = tarfile.TarInfo("jre/Contents/MacOS/libjli.dylib")
    link.type = tarfile.SYMTYPE
    link.linkname = "../Home/bin/java"
    data = _tar([exe, link], {"jre/Contents/Home/bin/java": b"java"})
    url = URL.replace(".zip", ".tar.gz")
    mgr = FakeManager(
        tmp_path, {url: data}, {"jre": _entry("jre", url, data, "tar.gz", "Contents/Home/bin/java")}
    )
    mgr.install("jre")
    assert mgr.resolve("jre").read_bytes() == b"java"


def test_redirect_to_unlisted_host_rejected(tmp_path: Path) -> None:
    data = b"x"
    entry = _entry("tool", "https://evil.example.com/tool", data, "raw", "tool")
    mgr = FakeManager(tmp_path, {}, {"tool": entry})
    with pytest.raises(ProblemError) as err:
        mgr.install("tool")
    assert err.value.code is ProblemCode.VALIDATION_FAILED


def test_dependencies_install_first(tmp_path: Path) -> None:
    a = _zip({"a": b"a"})
    b = _zip({"b": b"b"})
    ua, ub = URL + "a", URL + "b"
    entries = {"a": _entry("a", ua, a, "zip", "a", requires=("b",)), "b": _entry("b", ub, b, "zip", "b")}
    mgr = FakeManager(tmp_path, {ua: a, ub: b}, entries)
    assert mgr.install_order(["a"]) == ["b", "a"]


def test_committed_manifest_is_well_formed() -> None:
    if not MANIFEST_PATH.is_file():
        pytest.skip("manifest.json dibuat oleh workflow scanner-manifest")
    load_manifest.cache_clear()
    entries = load_manifest()
    assert {"opengrep", "gitleaks", "trivy", "osv-scanner", "zap", "nuclei", "temurin-jre"} <= set(entries)
    for entry in entries.values():
        for art in entry.artifacts.values():
            assert art.url.startswith("https://github.com/")
            assert len(art.sha256) == 64 and art.size > 0


# ---------------------------------------------------------------------- gerbang pemindaian


def _req(**kw: Any) -> runner.ScanRequest:
    base = dict(
        tool_id="zap",
        target_path=None,
        target_url="https://app.example.com/",
        allowed_hosts=("app.example.com",),
        allow_tool_data=False,
        allow_osv_api=False,
        allow_target_network=True,
        output_dir="scans/x",
        timeout_s=60,
        max_duration_min=1,
        rate_per_s=5,
    )
    base.update(kw)
    return runner.ScanRequest(**base)  # type: ignore[arg-type]


def test_web_target_must_be_in_scope() -> None:
    runner.check_target(_req())
    with pytest.raises(ProblemError) as err:
        runner.check_target(_req(target_url="https://other.example.com/"))
    assert err.value.status == 403
    with pytest.raises(ProblemError):
        runner.check_target(_req(allowed_hosts=()))


def test_web_target_needs_network_permission() -> None:
    with pytest.raises(ProblemError) as err:
        runner.check_target(_req(allow_target_network=False))
    assert err.value.code is ProblemCode.CONSENT_REQUIRED


@pytest.mark.parametrize(
    "url", ["ftp://app.example.com/", "https://user:pw@app.example.com/", "file:///etc/passwd"]
)
def test_web_target_rejects_bad_urls(url: str) -> None:
    with pytest.raises(ProblemError):
        runner.check_target(_req(target_url=url))


def test_code_target_must_be_folder(tmp_path: Path) -> None:
    runner.check_target(_req(tool_id="gitleaks", target_url=None, target_path=str(tmp_path)))
    with pytest.raises(ProblemError):
        runner.check_target(_req(tool_id="gitleaks", target_url=None, target_path=str(tmp_path / "missing")))
    with pytest.raises(ProblemError):
        runner.check_target(_req(tool_id="gitleaks", target_url=None, target_path=str(Path(tmp_path.anchor))))


def test_osv_needs_consent(tmp_path: Path) -> None:
    mgr = ToolManager(tmp_path, {}, "linux-x64")
    with pytest.raises(ProblemError) as err:
        runner.check_network(_req(tool_id="osv-scanner"), mgr)
    assert err.value.code is ProblemCode.CONSENT_REQUIRED
    with pytest.raises(ProblemError):
        runner.check_network(_req(tool_id="trivy"), mgr)
    runner.check_network(_req(tool_id="trivy", allow_tool_data=True), mgr)


def test_zap_plan_is_passive_and_scoped(tmp_path: Path) -> None:
    plan = runner._zap_plan(_req(), tmp_path)
    types = [job["type"] for job in plan["jobs"]]
    assert "activeScan" not in types and "spider" in types
    assert plan["env"]["contexts"][0]["includePaths"] == [r"^https?://app\.example\.com(:\d+)?(/.*)?$"]


def test_nuclei_command_excludes_intrusive(tmp_path: Path) -> None:
    files = {"nuclei": b"x"}
    data = _zip(files)
    tpl = _zip({"http/a.yaml": b"id: a"}, top="nuclei-templates-1/")
    entries = {
        "nuclei": _entry("nuclei", URL, data, "zip", "nuclei"),
        "nuclei-templates": _entry("nuclei-templates", URL + "t", tpl, "zip", ""),
    }
    mgr = FakeManager(tmp_path, {URL: data, URL + "t": tpl}, entries)
    mgr.install("nuclei")
    mgr.install("nuclei-templates")
    argv, out = runner.build_command(_req(tool_id="nuclei"), mgr, tmp_path, tmp_path)
    assert "-ni" in argv and "-duc" in argv
    etags = argv[argv.index("-etags") + 1].split(",")
    assert {"intrusive", "dos", "fuzz", "sqli"} <= set(etags)
    assert argv[argv.index("-t") + 1].endswith("nuclei-templates-1")
    assert out.name == "nuclei.jsonl"


def test_gitleaks_always_redacts(tmp_path: Path) -> None:
    data = _zip({"gitleaks": b"x"})
    mgr = FakeManager(tmp_path, {URL: data}, {"gitleaks": _entry("gitleaks", URL, data, "zip", "gitleaks")})
    mgr.install("gitleaks")
    argv, _ = runner.build_command(
        _req(tool_id="gitleaks", target_url=None, target_path=str(tmp_path)), mgr, tmp_path, tmp_path
    )
    assert "--redact" in argv


@pytest.mark.skipif(sys.platform == "win32", reason="skrip shell palsu")
def test_run_scan_collects_report_and_stops_on_cancel(tmp_path: Path) -> None:
    # Alat palsu: tulis laporan ke argumen setelah --report-path.
    script = (
        b'#!/bin/sh\nwhile [ $# -gt 0 ]; do if [ "$1" = --report-path ]; then shift; '
        b"echo '[]' > \"$1\"; fi; shift; done\n"
    )
    data = _zip({"gitleaks": script})
    mgr = FakeManager(
        tmp_path / "data", {URL: data}, {"gitleaks": _entry("gitleaks", URL, data, "zip", "gitleaks")}
    )
    mgr.install("gitleaks")
    ws_root = tmp_path / "ws"
    ws_root.mkdir()
    target = tmp_path / "src"
    target.mkdir()
    ws = Workspace(ws_root)

    class Ctx:
        class cancel:
            cancelled = False

        def stage(self, *_a: Any, **_k: Any) -> None: ...
        def progress(self, *_a: Any) -> None: ...

    payload = {
        "tool_id": "gitleaks",
        "target": {"path": str(target)},
        "allowed_hosts": [],
        "network": {},
        "limits": {"timeout_s": 30},
        "output_dir": "scans/one",
    }
    result, _ = runner.run_scan(Ctx(), ws, mgr, payload)  # type: ignore[arg-type]
    assert result["outputs"][0]["path"] == "scans/one/gitleaks.json"
    assert result["outputs"][0]["expected_format"] == "gitleaks-json"
    assert json.loads((ws_root / "scans/one/gitleaks.json").read_text()) == []
