"""Bangun `engines/security/app/tools/manifest.json` dari rilis resmi alat pemindai (ADR-0025).

Hash diambil dari berkas checksum resmi pemilik alat. Untuk alat tanpa berkas checksum
(Opengrep) dan untuk arsip yang dibuat GitHub (template Nuclei, aturan Opengrep) berkas
diunduh, tanda tangan cosign diverifikasi bila ada, lalu SHA-256 dihitung di sini.

Pemakaian:  python tools/scanners/build_manifest.py --cosign /path/ke/cosign [--out manifest.json]
Skrip hanya membaca jaringan; tidak menjalankan alat yang diunduh.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
import sys
import tempfile
import urllib.request
import xml.etree.ElementTree as ET
from pathlib import Path

GH = "https://github.com"
PLATFORMS = ("windows-x64", "macos-arm64", "macos-x64", "linux-x64")

# Versi dipatok 2026-12-27 (tag stabil terbaru lewat `git ls-remote --tags`).
TRIVY = "0.77.0"
GITLEAKS = "8.30.1"
NUCLEI = "3.11.1"
OSV = "2.8.1"
OPENGREP = "2.2.0"
ZAP = "2.17.1"
TEMURIN_TAG = "jdk-21.0.13+9"
TEMURIN_FILE = "21.0.13_9"
NUCLEI_TEMPLATES = "v10.5.5"
OPENGREP_RULES_COMMIT = "f1d2b562b414783763fd02a6ed2736eaed622efa"


def fetch(url: str) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": "cybernalar-manifest"})
    with urllib.request.urlopen(req, timeout=600) as resp:  # noqa: S310 - hanya https tetap di skrip ini
        return resp.read()


def head_size(url: str) -> int:
    req = urllib.request.Request(url, method="HEAD", headers={"User-Agent": "cybernalar-manifest"})
    with urllib.request.urlopen(req, timeout=120) as resp:  # noqa: S310
        return int(resp.headers["Content-Length"])


def checksums(url: str) -> dict[str, str]:
    out: dict[str, str] = {}
    for line in fetch(url).decode().splitlines():
        parts = line.split()
        if len(parts) == 2:
            out[parts[1].lstrip("*")] = parts[0].lower()
    return out


def artifact(
    url: str, sha256: str, archive: str, executable: str, size: int | None = None
) -> dict[str, object]:
    return {
        "url": url,
        "sha256": sha256,
        "size": size if size is not None else head_size(url),
        "archive": archive,
        "executable": executable,
    }


def from_checksums(base: str, sums_name: str, files: dict[str, tuple[str, str, str]]) -> dict[str, object]:
    sums = checksums(f"{base}/{sums_name}")
    arts = {}
    for plat, (name, archive, exe) in files.items():
        arts[plat] = artifact(f"{base}/{name}", sums[name], archive, exe)
    return arts


def download_hash(url: str, workdir: Path) -> tuple[Path, str, int]:
    data = fetch(url)
    path = workdir / hashlib.sha256(url.encode()).hexdigest()[:16]
    path.write_bytes(data)
    return path, hashlib.sha256(data).hexdigest(), len(data)


def cosign_verify(cosign: str, blob: Path, cert_url: str, sig_url: str, workdir: Path, identity: str) -> None:
    cert = workdir / (blob.name + ".cert")
    sig = workdir / (blob.name + ".sig")
    cert.write_bytes(fetch(cert_url))
    sig.write_bytes(fetch(sig_url))
    subprocess.run(
        [
            cosign,
            "verify-blob",
            "--cert",
            str(cert),
            "--signature",
            str(sig),
            "--certificate-identity-regexp",
            identity,
            "--certificate-oidc-issuer",
            "https://token.actions.githubusercontent.com",
            str(blob),
        ],
        check=True,
        capture_output=True,
    )


def build(cosign: str) -> dict[str, object]:
    tools: list[dict[str, object]] = []
    base = f"{GH}/aquasecurity/trivy/releases/download/v{TRIVY}"
    tools.append(
        {
            "id": "trivy",
            "name": "Trivy",
            "version": TRIVY,
            "license": "Apache-2.0",
            "homepage": "https://trivy.dev",
            "hash_source": f"{base}/trivy_{TRIVY}_checksums.txt",
            "data_hosts": ["mirror.gcr.io", "ghcr.io", "pkg-containers.githubusercontent.com"],
            "artifacts": from_checksums(
                base,
                f"trivy_{TRIVY}_checksums.txt",
                {
                    "windows-x64": (f"trivy_{TRIVY}_windows-64bit.zip", "zip", "trivy.exe"),
                    "macos-arm64": (f"trivy_{TRIVY}_macOS-ARM64.tar.gz", "tar.gz", "trivy"),
                    "macos-x64": (f"trivy_{TRIVY}_macOS-64bit.tar.gz", "tar.gz", "trivy"),
                    "linux-x64": (f"trivy_{TRIVY}_Linux-64bit.tar.gz", "tar.gz", "trivy"),
                },
            ),
        }
    )
    base = f"{GH}/gitleaks/gitleaks/releases/download/v{GITLEAKS}"
    tools.append(
        {
            "id": "gitleaks",
            "name": "Gitleaks",
            "version": GITLEAKS,
            "license": "MIT",
            "homepage": "https://github.com/gitleaks/gitleaks",
            "hash_source": f"{base}/gitleaks_{GITLEAKS}_checksums.txt",
            "data_hosts": [],
            "artifacts": from_checksums(
                base,
                f"gitleaks_{GITLEAKS}_checksums.txt",
                {
                    "windows-x64": (f"gitleaks_{GITLEAKS}_windows_x64.zip", "zip", "gitleaks.exe"),
                    "macos-arm64": (f"gitleaks_{GITLEAKS}_darwin_arm64.tar.gz", "tar.gz", "gitleaks"),
                    "macos-x64": (f"gitleaks_{GITLEAKS}_darwin_x64.tar.gz", "tar.gz", "gitleaks"),
                    "linux-x64": (f"gitleaks_{GITLEAKS}_linux_x64.tar.gz", "tar.gz", "gitleaks"),
                },
            ),
        }
    )
    base = f"{GH}/google/osv-scanner/releases/download/v{OSV}"
    tools.append(
        {
            "id": "osv-scanner",
            "name": "OSV-Scanner",
            "version": OSV,
            "license": "Apache-2.0",
            "homepage": "https://google.github.io/osv-scanner/",
            "hash_source": f"{base}/osv-scanner_SHA256SUMS",
            "data_hosts": ["api.osv.dev"],
            "artifacts": from_checksums(
                base,
                "osv-scanner_SHA256SUMS",
                {
                    "windows-x64": ("osv-scanner_windows_amd64.exe", "raw", "osv-scanner.exe"),
                    "macos-arm64": ("osv-scanner_darwin_arm64", "raw", "osv-scanner"),
                    "macos-x64": ("osv-scanner_darwin_amd64", "raw", "osv-scanner"),
                    "linux-x64": ("osv-scanner_linux_amd64", "raw", "osv-scanner"),
                },
            ),
        }
    )
    base = f"{GH}/projectdiscovery/nuclei/releases/download/v{NUCLEI}"
    tools.append(
        {
            "id": "nuclei",
            "name": "Nuclei",
            "version": NUCLEI,
            "license": "MIT",
            "homepage": "https://github.com/projectdiscovery/nuclei",
            "hash_source": f"{base}/nuclei_{NUCLEI}_checksums.txt",
            "data_hosts": [],
            "artifacts": from_checksums(
                base,
                f"nuclei_{NUCLEI}_checksums.txt",
                {
                    "windows-x64": (f"nuclei_{NUCLEI}_windows_amd64.zip", "zip", "nuclei.exe"),
                    "macos-arm64": (f"nuclei_{NUCLEI}_macOS_arm64.zip", "zip", "nuclei"),
                    "macos-x64": (f"nuclei_{NUCLEI}_macOS_amd64.zip", "zip", "nuclei"),
                    "linux-x64": (f"nuclei_{NUCLEI}_linux_amd64.zip", "zip", "nuclei"),
                },
            ),
        }
    )

    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        base = f"{GH}/opengrep/opengrep/releases/download/v{OPENGREP}"
        og = {}
        for plat, name, exe in (
            ("windows-x64", "opengrep_windows_x86.zip", "opengrep.exe"),
            ("macos-arm64", "opengrep_osx_arm64", "opengrep"),
            ("macos-x64", "opengrep_osx_x86", "opengrep"),
            ("linux-x64", "opengrep_manylinux_x86", "opengrep"),
        ):
            path, sha, size = download_hash(f"{base}/{name}", work)
            cosign_verify(
                cosign,
                path,
                f"{base}/{name}.cert",
                f"{base}/{name}.sig",
                work,
                "https://github.com/opengrep/opengrep.+",
            )
            og[plat] = artifact(f"{base}/{name}", sha, "zip" if name.endswith(".zip") else "raw", exe, size)
        tools.append(
            {
                "id": "opengrep",
                "name": "Opengrep",
                "version": OPENGREP,
                "license": "LGPL-2.1",
                "homepage": "https://opengrep.dev",
                "hash_source": "cosign verify-blob (sertifikat GitHub Actions opengrep/opengrep), SHA-256 dihitung",
                "data_hosts": [],
                "artifacts": og,
            }
        )

        url = f"{GH}/opengrep/opengrep-rules/archive/{OPENGREP_RULES_COMMIT}.zip"
        _, sha, size = download_hash(url, work)
        rules = artifact(url, sha, "zip", "", size)
        tools.append(
            {
                "id": "opengrep-rules",
                "name": "Opengrep Rules",
                "version": OPENGREP_RULES_COMMIT[:12],
                "license": "LGPL-2.1 dengan Commons Clause (tidak boleh dijual)",
                "homepage": "https://github.com/opengrep/opengrep-rules",
                "hash_source": "SHA-256 arsip commit dihitung",
                "data_hosts": [],
                "artifacts": {p: rules for p in PLATFORMS},
            }
        )

        url = f"{GH}/projectdiscovery/nuclei-templates/archive/refs/tags/{NUCLEI_TEMPLATES}.zip"
        _, sha, size = download_hash(url, work)
        tpl = artifact(url, sha, "zip", "", size)
        tools.append(
            {
                "id": "nuclei-templates",
                "name": "Nuclei Templates",
                "version": NUCLEI_TEMPLATES,
                "license": "MIT",
                "homepage": "https://github.com/projectdiscovery/nuclei-templates",
                "hash_source": "SHA-256 arsip tag dihitung",
                "data_hosts": [],
                "artifacts": {p: tpl for p in PLATFORMS},
            }
        )

    core = ET.fromstring(
        fetch("https://raw.githubusercontent.com/zaproxy/zap-admin/master/ZapVersions.xml")
    ).find("core")
    assert core is not None and core.findtext("version") == ZAP, (
        "ZapVersions.xml tidak lagi menunjuk versi yang dipatok"
    )
    linux = core.find("linux")
    assert linux is not None
    zap_hash = str(linux.findtext("hash")).removeprefix("SHA-256:").lower()
    zap_url = str(linux.findtext("url"))
    zap_art = artifact(
        zap_url, zap_hash, "tar.gz", f"ZAP_{ZAP}/zap-{ZAP}.jar", int(str(linux.findtext("size")))
    )
    tools.append(
        {
            "id": "zap",
            "name": "ZAP",
            "version": ZAP,
            "license": "Apache-2.0",
            "homepage": "https://www.zaproxy.org",
            "hash_source": "https://raw.githubusercontent.com/zaproxy/zap-admin/master/ZapVersions.xml (paket Java lintas platform)",
            "data_hosts": [],
            "requires": ["temurin-jre"],
            "artifacts": {p: zap_art for p in PLATFORMS},
        }
    )

    base = f"{GH}/adoptium/temurin21-binaries/releases/download/{TEMURIN_TAG.replace('+', '%2B')}"
    jre = {}
    for plat, name, exe in (
        ("windows-x64", f"OpenJDK21U-jre_x64_windows_hotspot_{TEMURIN_FILE}.zip", "bin/java.exe"),
        (
            "macos-arm64",
            f"OpenJDK21U-jre_aarch64_mac_hotspot_{TEMURIN_FILE}.tar.gz",
            "Contents/Home/bin/java",
        ),
        ("macos-x64", f"OpenJDK21U-jre_x64_mac_hotspot_{TEMURIN_FILE}.tar.gz", "Contents/Home/bin/java"),
        ("linux-x64", f"OpenJDK21U-jre_x64_linux_hotspot_{TEMURIN_FILE}.tar.gz", "bin/java"),
    ):
        sha = fetch(f"{base}/{name}.sha256.txt").decode().split()[0].lower()
        jre[plat] = artifact(f"{base}/{name}", sha, "zip" if name.endswith(".zip") else "tar.gz", exe)
    tools.append(
        {
            "id": "temurin-jre",
            "name": "Eclipse Temurin JRE",
            "version": TEMURIN_TAG,
            "license": "GPL-2.0 with Classpath Exception",
            "homepage": "https://adoptium.net",
            "hash_source": f"{base}/<berkas>.sha256.txt",
            "data_hosts": [],
            "artifacts": jre,
        }
    )
    return {"schema": 1, "generated": "2026-12-27", "platforms": list(PLATFORMS), "tools": tools}


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--cosign", required=True)
    ap.add_argument("--out", default="engines/security/app/tools/manifest.json")
    args = ap.parse_args()
    manifest = build(args.cosign)
    Path(args.out).write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{len(manifest['tools'])} alat ditulis ke {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
