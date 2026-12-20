"""Fungsi laporan kecil yang sengaja rentan (target fixture SAST)."""

import os
import random
import tempfile


def render_report(template: str, values: dict) -> str:
    # Eksekusi kode dinamis.
    return eval(template, {}, values)


def scratch_file() -> str:
    # Berkas sementara dengan nama yang bisa ditebak.
    return tempfile.mktemp(suffix=".txt")


def make_token() -> str:
    # Pembangkit bilangan acak yang tidak aman untuk token.
    return "%08x" % random.getrandbits(32)


def open_shared(path: str) -> None:
    # Izin berkas terlalu longgar.
    os.chmod(path, 0o777)
