"""Membundel engine Python CyberNalar bersama runtime CPython mandiri untuk distribusi.

Hasil (folder --out):
    python/            runtime CPython relocatable (python-build-standalone lewat `uv python install`)
                       dengan dependensi runtime engine terpasang di site-packages-nya
    engine-manifest.json  versi Python, sha256 wheel engine dan berkas requirements, daftar paket

Integritas dependensi: requirements diekspor dari uv.lock dengan hash dan dipasang dengan
--require-hashes; wheel engine dibangun dari sumber di repo dengan SOURCE_DATE_EPOCH. Bytecode
dikompilasi sebelumnya (unchecked-hash) agar engine tidak menulis ke folder instalasi saat berjalan.

Pemakaian:
    python tools/release/bundle_engine.py --out build/engine --python 3.12.13 [--verify]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ENGINE = ROOT / "engines" / "security"
# Bagian stdlib yang tidak dipakai engine dan menambah ukuran tanpa guna.
STRIP_DIRS = {"test", "tests", "idlelib", "tkinter", "turtledemo", "__pycache__", "ensurepip", "lib2to3"}
STRIP_SUFFIX = (".pdb", ".a")
# Dihapus setelah dependensi terpasang: alat pemasangan, header C, Tcl/Tk, dan dokumentasi runtime.
POST_STRIP_GLOBS = (
    # Pola berversi saja: sistem berkas Windows tidak peka huruf, "lib/thread*" akan mengenai Lib/threading.py.
    "include", "share", "tcl", "lib/tcl[0-9]*", "lib/tk[0-9]*", "lib/itcl[0-9]*", "lib/thread[0-9]*", "lib/libtcl*", "lib/libtk*",
    "DLLs/_tkinter*", "DLLs/tcl*", "DLLs/tk*", "lib/python3*/pydoc_data", "Lib/pydoc_data",
    "lib/python3*/config-3*", "**/site-packages/pip", "**/site-packages/pip-*.dist-info", "**/site-packages/bin",
    "bin/pip*", "bin/idle*", "bin/pydoc*", "bin/2to3*", "bin/*-config", "Scripts",
    # Skrip konsol paket memuat shebang absolut ke folder build; engine dijalankan dengan `-m app.main`.
    "bin/cybernalar-engine", "bin/dotenv", "bin/f2py", "bin/fastapi", "bin/httpx", "bin/idna", "bin/numpy-config",
    "bin/uvicorn",
)


def run(cmd: list[str], check: bool = True, **kw: object) -> str:
    print("+", " ".join(cmd), flush=True)
    out = subprocess.run(cmd, check=False, capture_output=True, text=True, **kw)  # type: ignore[call-overload]
    if out.stderr.strip():
        print(out.stderr.strip(), file=sys.stderr)
    if out.returncode != 0:
        print(out.stdout[-4000:], file=sys.stderr)
        if check:
            raise subprocess.CalledProcessError(out.returncode, cmd)
    return out.stdout


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def runtime_root(python_exe: Path) -> Path:
    # Windows: <root>/python.exe · macOS/Linux: <root>/bin/python3.x
    return python_exe.parent if os.name == "nt" else python_exe.parent.parent


def bundled_python(out: Path) -> Path:
    if os.name == "nt":
        return out / "python" / "python.exe"
    return out / "python" / "bin" / "python3"


def copy_runtime(src: Path, dst: Path) -> None:
    def ignore(_dir: str, names: list[str]) -> set[str]:
        return {n for n in names if n in STRIP_DIRS or n.endswith(STRIP_SUFFIX) or n == "EXTERNALLY-MANAGED"}

    if dst.exists():
        shutil.rmtree(dst)
    shutil.copytree(src, dst, symlinks=True, ignore=ignore)
    # Symlink yang menunjuk ke luar bundel (mis. ke instalasi uv) diganti salinan berkasnya.
    for link in [p for p in dst.rglob("*") if p.is_symlink()]:
        target = link.resolve()
        if not target.is_relative_to(dst.resolve()):
            link.unlink()
            (shutil.copytree if target.is_dir() else shutil.copy2)(target, link)


def normalize_dist_info(runtime: Path) -> None:
    """Buang metadata yang bergantung pada mesin build (path wheel sementara, cache uv) dan entri RECORD
    untuk berkas yang sudah dihapus, agar dua build dari sumber yang sama identik."""
    for info in runtime.glob("**/site-packages/*.dist-info"):
        for name in ("direct_url.json", "uv_cache.json"):
            (info / name).unlink(missing_ok=True)
        record = info / "RECORD"
        if record.exists():
            base = info.parent
            keep = [ln for ln in record.read_text(encoding="utf-8").splitlines()
                    if ln and (base / ln.split(",")[0]).resolve().exists()
                    and not ln.split(",")[0].endswith(("direct_url.json", "uv_cache.json"))]
            record.write_text("\n".join(keep) + "\n", encoding="utf-8")


def main(argv: list[str] | None = None) -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--python", required=True, help="versi CPython persis, mis. 3.12.13")
    p.add_argument("--verify", action="store_true", help="impor modul dan jalankan handshake engine")
    a = p.parse_args(argv)
    out: Path = a.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    env = {**os.environ, "SOURCE_DATE_EPOCH": os.environ.get("SOURCE_DATE_EPOCH", "1766448000")}

    run(["uv", "python", "install", a.python])
    # resolve(): uv dapat mengembalikan path lewat folder symlink versi minor; salin instalasi aslinya.
    src_exe = Path(run(["uv", "python", "find", "--managed-python", a.python]).strip()).resolve()
    copy_runtime(runtime_root(src_exe), out / "python")
    py = bundled_python(out)
    if not py.exists():
        raise SystemExit(f"interpreter tidak ditemukan di bundel: {py}")
    prefix = run([str(py), "-I", "-c", "import sys; print(sys.prefix)"]).strip()
    if Path(prefix).resolve() != (out / "python").resolve():
        raise SystemExit(f"interpreter bundel memakai prefix di luar bundel: {prefix}")

    with tempfile.TemporaryDirectory() as tmp_s:
        tmp = Path(tmp_s)
        req = tmp / "requirements.txt"
        run(["uv", "export", "--frozen", "--no-dev", "--no-emit-project", "--format", "requirements-txt",
             "--no-header", "-o", str(req)], cwd=ENGINE, env=env)
        run(["uv", "build", "--wheel", "--out-dir", str(tmp / "dist")], cwd=ENGINE, env=env)
        wheel = next((tmp / "dist").glob("cybernalar_engine-*.whl"))
        # --target ke site-packages interpreter bundel: tidak bergantung pada deteksi lingkungan uv
        # (di macOS, uv melaporkan paket "sudah terpasang" tanpa memasangnya ke bundel).
        purelib = Path(run([str(py), "-I", "-c", "import sysconfig; print(sysconfig.get_paths()['purelib'])"]).strip())
        if not purelib.resolve().is_relative_to((out / "python").resolve()):
            raise SystemExit(f"site-packages di luar bundel: {purelib}")
        common = ["uv", "pip", "install", "--python", str(py), "--target", str(purelib), "--no-deps", "--no-cache"]
        run([*common, "--require-hashes", "-r", str(req)], env=env)
        run([*common, str(wheel)], env=env)
        req_sha, wheel_sha, wheel_name = sha256(req), sha256(wheel), wheel.name
        shutil.copy2(req, out / "engine-requirements.txt")

    for pattern in POST_STRIP_GLOBS:
        for victim in (out / "python").glob(pattern):
            shutil.rmtree(victim) if victim.is_dir() and not victim.is_symlink() else victim.unlink()

    # Bytecode stdlib + site-packages tanpa stempel waktu agar reprodusibel dan tidak ditulis ulang saat jalan.
    normalize_dist_info(out / "python")

    # -s: path build tidak tertanam di .pyc (importlib memperbaiki co_filename saat memuat).
    # Stdlib dikompilasi best-effort (beberapa modul contoh di runtime Windows bukan Python 3 yang valid);
    # site-packages (engine dan dependensinya) wajib lulus.
    compile_cmd = [str(py), "-I", "-m", "compileall", "-q", "-f", "-j", "0", "--invalidation-mode", "unchecked-hash",
                   "-s", str(out / "python")]
    site = next((out / "python").glob("**/site-packages"))
    run([*compile_cmd, "-x", r"[/\\]site-packages[/\\]", str(out / "python")], check=False, env=env)
    run([*compile_cmd, str(site)], env=env)

    freeze = json.loads(run(["uv", "pip", "list", "--python", str(py), "--format", "json"]))
    version = run([str(py), "-I", "-c", "import app; print(app.__version__)"]).strip()
    manifest = {
        "python": a.python,
        "engine_version": version,
        "engine_wheel": {"name": wheel_name, "sha256": wheel_sha},
        "requirements_sha256": req_sha,
        "packages": sorted(({"name": d["name"], "version": d["version"]} for d in freeze), key=lambda d: d["name"].lower()),
    }
    (out / "engine-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"engine {version} dibundel dengan Python {a.python} ({len(freeze)} paket)")

    if a.verify:
        verify(py, out)
    return 0


def verify(py: Path, out: Path) -> None:
    run([str(py), "-I", "-c", "import app.main, fastapi, uvicorn, numpy, pypdf, defusedxml, psutil"])
    with tempfile.TemporaryDirectory() as data:
        proc = subprocess.Popen([str(py), "-I", "-m", "app.main", "--data-dir", data, "--log-level", "warning"],
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, cwd=out)
        try:
            line = proc.stdout.readline() if proc.stdout else ""
            hs = json.loads(line)
            if hs.get("cybernalar_engine") != "ready" or not isinstance(hs.get("port"), int):
                raise SystemExit(f"handshake tidak valid: {line!r}")
            print(f"handshake ok: engine {hs['version']} api {hs['api']} di 127.0.0.1:{hs['port']}")
        finally:
            proc.kill()
            proc.wait(timeout=30)


if __name__ == "__main__":
    raise SystemExit(main())
