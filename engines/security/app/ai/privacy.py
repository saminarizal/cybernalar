"""Redaksi sebelum data dikirim ke penyedia jarak jauh (ADR-0013).

Profil `standard`: samarkan rahasia, email, host, dan path absolut. Profil `strict`: juga hapus potongan kode.
Untuk penyedia lokal (Ollama loopback) redaksi rahasia tetap diterapkan karena model tidak perlu nilai rahasia
untuk menilai temuan.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Literal

RedactionProfile = Literal["local", "standard", "strict"]

_SECRET_ASSIGN = re.compile(
    r"(?i)\b(pass(word|wd)?|pwd|secret|token|api[_-]?key|access[_-]?key|private[_-]?key|auth|credential)s?\b"
    r"(\s*[:=]\s*|\s*\(\s*)(['\"])([^'\"\n]{3,})\4"
)
_KEY_LIKE = re.compile(
    r"\b(AKIA[0-9A-Z]{16}|ghp_[A-Za-z0-9]{36}|sk-[A-Za-z0-9_-]{20,}|xox[abp]-[A-Za-z0-9-]{10,})\b"
)
_PEM = re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----", re.S)
_EMAIL = re.compile(r"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b")
_ABS_PATH = re.compile(r"(?<![\w.])(/(?:home|Users|root|var|opt|etc|srv)/[^\s'\"]+|[A-Za-z]:\\\\?[^\s'\"]+)")
_HOST = re.compile(r"\b(?:[a-z0-9-]+\.)+(?:internal|corp|local|lan|intra)\b", re.I)


@dataclass(slots=True)
class Redaction:
    text: str
    applied: set[str] = field(default_factory=set)


def redact(text: str, profile: RedactionProfile, *, is_code: bool = False) -> Redaction:
    out = Redaction(text)
    if profile == "strict" and is_code:
        return Redaction("[potongan kode dihapus oleh profil redaksi strict]", {"snippet_removed"})

    def sub(pattern: re.Pattern[str], repl: str, tag: str) -> None:
        new, n = pattern.subn(repl, out.text)
        if n:
            out.text = new
            out.applied.add(tag)

    sub(_PEM, "[KUNCI PRIVAT DISAMARKAN]", "secrets")
    # Nama variabel dan tanda kutip dipertahankan agar konteks tetap terbaca; hanya nilainya disamarkan.
    new, n = _SECRET_ASSIGN.subn(
        lambda m: f"{m.group(0)[: m.start(5) - m.start(0)]}***{m.group(4)}", out.text
    )
    if n:
        out.text = new
        out.applied.add("secrets")
    sub(_KEY_LIKE, "***", "secrets")
    if profile in ("standard", "strict"):
        sub(_EMAIL, "[email]", "emails")
        sub(_ABS_PATH, "[path]", "absolute_paths")
        sub(_HOST, "[host]", "hostnames")
    return out
