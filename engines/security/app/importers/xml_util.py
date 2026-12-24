"""Bantuan kecil untuk importer XML (Burp, Nessus, OpenVAS).

Dokumen selalu sudah diparse aman oleh `load_xml`.
"""

from __future__ import annotations

import re
import xml.etree.ElementTree as StdET

_TAGS = re.compile(r"<[^>]+>")
_SPACE = re.compile(r"\s+")


def text(el: StdET.Element | None, path: str | None = None) -> str | None:
    """Teks elemen (atau anak `path`) tanpa spasi tepi; None bila kosong."""
    node = el.find(path) if el is not None and path else el
    if node is None or node.text is None:
        return None
    value = node.text.strip()
    return value or None


def plain(html: str | None) -> str | None:
    """Teks HTML (deskripsi Burp) tanpa tag."""
    if not html:
        return None
    cleaned = _SPACE.sub(" ", _TAGS.sub(" ", html)).strip()
    return cleaned or None


def host_url(host: str | None, port: str | None, proto: str | None = "tcp") -> str | None:
    """`tcp://host:port` untuk temuan layanan; port 0 atau kosong berarti tingkat host."""
    if not host:
        return None
    if port and port not in {"0", "general"}:
        return f"{proto or 'tcp'}://{host}:{port}"
    return f"{proto or 'tcp'}://{host}"
