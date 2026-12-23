"""Dasar importer: pemuatan JSON yang aman, model hasil mentah, dan alat bantu normalisasi.

Berkas hasil pemindaian adalah masukan tidak tepercaya (ADR-0009). Aturan yang ditegakkan di sini:
- ukuran berkas, jumlah hasil, dan kedalaman JSON dibatasi;
- NaN/Infinity dan kunci objek ganda ditolak (makna ambigu);
- CWE hanya diambil dari field terstruktur alat, tidak pernah ditebak dari pesan (docs/04 §3);
- severity asli alat selalu disimpan apa adanya di samping hasil pemetaan;
- nilai rahasia disamarkan sebelum meninggalkan importer (hanya 4 karakter terakhir).
"""

from __future__ import annotations

import hashlib
import json
import re
import threading
import xml.etree.ElementTree as StdET  # hanya tipe Element; parsing selalu lewat defusedxml
from collections.abc import Callable, Iterable, Iterator
from dataclasses import dataclass, field
from enum import StrEnum
from pathlib import PurePosixPath
from typing import Any, Literal, Protocol

from defusedxml import DefusedXmlException, DTDForbidden
from defusedxml import ElementTree as SafeET

Severity = Literal["critical", "high", "medium", "low", "info", "none"]
Confidence = Literal["high", "medium", "low"]
FindingType = Literal["code", "web", "dependency", "desktop_artifact", "configuration"]
SupportLevel = Literal["L0", "L1", "L2", "L3"]

SEVERITY_ORDER: dict[str, int] = {"none": 0, "info": 1, "low": 2, "medium": 3, "high": 4, "critical": 5}
CONFIDENCE_ORDER: dict[str, int] = {"low": 1, "medium": 2, "high": 3}

MAX_MESSAGE = 20_000
MAX_SNIPPET = 8_000


class ImportErrorCode(StrEnum):
    """Subset kode `problem` kontrak IPC yang dapat dihasilkan importer."""

    TOO_LARGE = "too_large"
    UNSUPPORTED_FORMAT = "unsupported_format"
    SCHEMA_INVALID = "schema_invalid"
    CANCELLED = "cancelled"
    TIMEOUT = "timeout"


class ImportFailure(Exception):
    """Kegagalan impor yang aman ditampilkan: tanpa isi berkas, rahasia, atau path absolut."""

    def __init__(self, code: ImportErrorCode, detail: str, json_pointer: str | None = None) -> None:
        super().__init__(detail)
        self.code = code
        self.detail = detail[:2000]
        self.json_pointer = json_pointer


@dataclass(frozen=True, slots=True)
class Limits:
    max_bytes: int = 200 * 1024 * 1024
    max_results: int = 500_000
    max_json_depth: int = 64
    # JSON Lines (Nuclei, garak): batas per baris agar satu baris raksasa tidak menghabiskan memori.
    max_line_bytes: int = 16 * 1024 * 1024
    # XML (Burp, Nessus, OpenVAS): batas jumlah elemen; entitas dan referensi eksternal selalu ditolak.
    max_xml_elements: int = 5_000_000


class CancelToken:
    """Pembatalan kooperatif: importer memeriksa token di antara hasil."""

    def __init__(self) -> None:
        self._event = threading.Event()
        self._reason: ImportErrorCode = ImportErrorCode.CANCELLED

    def cancel(self, reason: ImportErrorCode = ImportErrorCode.CANCELLED) -> None:
        self._reason = reason
        self._event.set()

    @property
    def cancelled(self) -> bool:
        return self._event.is_set()

    def raise_if_cancelled(self) -> None:
        if self._event.is_set():
            raise ImportFailure(self._reason, "The import was stopped before it finished.")


@dataclass(frozen=True, slots=True)
class SourceLocation:
    uri: str | None = None
    start_line: int | None = None
    start_column: int | None = None
    end_line: int | None = None
    end_column: int | None = None

    def to_json(self) -> dict[str, Any]:
        return {
            "uri": self.uri,
            "start_line": self.start_line,
            "start_column": self.start_column,
            "end_line": self.end_line,
            "end_column": self.end_column,
        }


@dataclass(frozen=True, slots=True)
class PackageRef:
    ecosystem: str | None
    name: str
    version: str | None
    fixed_version: str | None = None
    manifest: str | None = None

    def to_json(self) -> dict[str, Any]:
        return {
            "ecosystem": self.ecosystem,
            "name": self.name,
            "version": self.version,
            "fixed_version": self.fixed_version,
            "manifest": self.manifest,
        }


@dataclass(frozen=True, slots=True)
class WebRef:
    method: str | None
    url: str
    param: str | None = None

    def to_json(self) -> dict[str, Any]:
        return {"method": self.method, "url": self.url, "param": self.param}


@dataclass(slots=True)
class RawResult:
    """Satu hasil alat apa adanya, dengan field ternormalisasi untuk korelasi (kontrak IPC `rawResult`)."""

    json_pointer: str
    tool_name: str
    rule_id: str | None
    reported_level: str | None
    reported_severity: Severity
    message: str | None
    finding_type: FindingType
    location: SourceLocation = field(default_factory=SourceLocation)
    cwe_ids: tuple[int, ...] = ()
    vuln_ids: tuple[str, ...] = ()
    reported_confidence: Confidence | None = None
    title: str | None = None
    snippet: str | None = None
    help_uri: str | None = None
    package: PackageRef | None = None
    web: WebRef | None = None
    secret_masked: bool = False
    tool_fingerprint: str | None = None
    # Status menurut alat yang membuat hasil bukan temuan: "suppressed", "pass", "notApplicable".
    tool_status: str | None = None
    raw_json: dict[str, Any] = field(default_factory=dict)

    @property
    def raw_sha256(self) -> str:
        return sha256_hex(canonical_json(self.raw_json))

    def to_json(self) -> dict[str, Any]:
        return {
            "json_pointer": self.json_pointer,
            "tool_name": self.tool_name,
            "rule_id": self.rule_id,
            "reported_level": self.reported_level,
            "reported_severity": self.reported_severity,
            "reported_confidence": self.reported_confidence,
            "finding_type": self.finding_type,
            "title": self.title,
            "message": clip(self.message, MAX_MESSAGE),
            "snippet": clip(self.snippet, MAX_SNIPPET),
            "help_uri": self.help_uri,
            "location": self.location.to_json(),
            "package": self.package.to_json() if self.package else None,
            "web": self.web.to_json() if self.web else None,
            "cwe_ids": list(self.cwe_ids),
            "vuln_ids": list(self.vuln_ids),
            "secret_masked": self.secret_masked,
            "tool_fingerprint": self.tool_fingerprint,
            "tool_status": self.tool_status,
            "raw_sha256": self.raw_sha256,
            "raw_json": self.raw_json,
        }


@dataclass(slots=True)
class ParsedReport:
    detected_format: str
    support_level: SupportLevel
    tool_name: str | None
    tool_version: str | None
    results: list[RawResult]
    warnings: list[str] = field(default_factory=list)


class Importer(Protocol):
    """Adaptor satu format laporan (PLUGIN_API 1, docs/02 §4)."""

    format_id: str
    parser_version: str

    def detect(self, document: Any, filename: str) -> float:
        """Keyakinan 0..1 bahwa dokumen ini milik format importer ini (struktur, bukan nama berkas)."""
        ...

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport: ...


@dataclass(slots=True)
class ParseContext:
    limits: Limits
    cancel: CancelToken
    progress: Callable[[int, int | None], None] = lambda done, total: None
    warnings: list[str] = field(default_factory=list)
    # Prefiks path absolut yang dibuang agar lokasi relatif terhadap akar aset (mis. akar repositori).
    path_bases: tuple[str, ...] = ()
    _count: int = 0

    def tick(self, total: int | None = None) -> None:
        """Dipanggil sekali per hasil: menegakkan batas jumlah dan pembatalan."""
        self._count += 1
        if self._count > self.limits.max_results:
            raise ImportFailure(
                ImportErrorCode.TOO_LARGE,
                f"The file contains more than {self.limits.max_results} results (import limit).",
            )
        if self._count % 200 == 0:
            self.cancel.raise_if_cancelled()
            self.progress(self._count, total)


# ---------------------------------------------------------------- JSON aman


def _reject_constant(name: str) -> Any:
    raise ImportFailure(ImportErrorCode.SCHEMA_INVALID, f"Non-standard JSON value rejected: {name}.")


def _pairs_no_duplicates(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    out: dict[str, Any] = {}
    for key, value in pairs:
        if key in out:
            raise ImportFailure(ImportErrorCode.SCHEMA_INVALID, "A JSON object contains duplicate keys.")
        out[key] = value
    return out


def load_json(data: bytes, limits: Limits) -> Any:
    """Mem-parsing JSON tidak tepercaya dengan batas ukuran dan kedalaman."""
    text = _decode(data, limits)
    if not text.lstrip().startswith(("{", "[")):
        raise ImportFailure(ImportErrorCode.UNSUPPORTED_FORMAT, "The file is not JSON.")
    try:
        return _parse_json_text(text, limits)
    except json.JSONDecodeError as exc:
        raise ImportFailure(
            ImportErrorCode.SCHEMA_INVALID, f"Invalid JSON at line {exc.lineno}, column {exc.colno}."
        ) from exc


def json_depth(value: Any) -> int:
    """Kedalaman maksimum, dihitung iteratif (tanpa rekursi)."""
    best = 0
    stack: list[tuple[Any, int]] = [(value, 1)]
    while stack:
        node, depth = stack.pop()
        if isinstance(node, dict):
            best = max(best, depth)
            stack.extend((v, depth + 1) for v in node.values())
        elif isinstance(node, list):
            best = max(best, depth)
            stack.extend((v, depth + 1) for v in node)
    return best


@dataclass(frozen=True, slots=True)
class JsonLine:
    line: int  # nomor baris berbasis 1 di berkas asli
    value: dict[str, Any]


@dataclass(frozen=True, slots=True)
class JsonLines:
    """Dokumen JSON Lines: satu objek JSON per baris (Nuclei `-jsonl-export`, garak report/hitlog)."""

    lines: tuple[JsonLine, ...]


@dataclass(frozen=True, slots=True)
class XmlDocument:
    """Dokumen XML yang sudah diparse tanpa entitas, DTD eksternal, atau referensi eksternal."""

    root: StdET.Element


def _decode(data: bytes, limits: Limits) -> str:
    if len(data) > limits.max_bytes:
        raise ImportFailure(
            ImportErrorCode.TOO_LARGE, f"File size exceeds the limit of {limits.max_bytes} bytes."
        )
    text_bytes = data[3:] if data.startswith(b"\xef\xbb\xbf") else data
    try:
        return text_bytes.decode("utf-8")
    except UnicodeDecodeError as exc:
        raise ImportFailure(ImportErrorCode.UNSUPPORTED_FORMAT, "The file is not UTF-8 text.") from exc


def _parse_json_text(text: str, limits: Limits, line: int | None = None) -> Any:
    where = f" on line {line}" if line is not None else ""
    try:
        document = json.loads(text, object_pairs_hook=_pairs_no_duplicates, parse_constant=_reject_constant)
    except RecursionError as exc:
        detail = f"The JSON structure{where} is too deep."
        raise ImportFailure(ImportErrorCode.SCHEMA_INVALID, detail) from exc
    depth = json_depth(document)
    if depth > limits.max_json_depth:
        raise ImportFailure(
            ImportErrorCode.SCHEMA_INVALID,
            f"JSON depth {depth}{where} exceeds the limit {limits.max_json_depth}.",
        )
    return document


def load_json_lines(text: str, limits: Limits) -> JsonLines:
    """JSON Lines dibaca baris demi baris; setiap baris yang tidak kosong harus berupa objek JSON."""
    out: list[JsonLine] = []
    for number, raw in enumerate(text.splitlines(), start=1):
        if not raw.strip():
            continue
        if len(raw.encode("utf-8")) > limits.max_line_bytes:
            raise ImportFailure(
                ImportErrorCode.TOO_LARGE,
                f"Line {number} exceeds the per-line limit of {limits.max_line_bytes} bytes.",
            )
        try:
            value = _parse_json_text(raw, limits, number)
        except json.JSONDecodeError as exc:
            raise ImportFailure(
                ImportErrorCode.SCHEMA_INVALID, f"Invalid JSON on line {number}, column {exc.colno}."
            ) from exc
        if not isinstance(value, dict):
            raise ImportFailure(ImportErrorCode.SCHEMA_INVALID, f"Line {number} is not a JSON object.")
        out.append(JsonLine(number, value))
        if len(out) > limits.max_results:
            raise ImportFailure(
                ImportErrorCode.TOO_LARGE,
                f"The file contains more than {limits.max_results} results (import limit).",
            )
    return JsonLines(tuple(out))


def load_xml(text: str, limits: Limits) -> XmlDocument:
    """XML tidak tepercaya: deklarasi entitas dan referensi eksternal ditolak (XXE, billion laughs).

    DTD internal yang hanya berisi deklarasi elemen (ekspor Burp) tetap diterima.
    """
    parser = SafeET.DefusedXMLParser(forbid_dtd=False, forbid_entities=True, forbid_external=True)

    def doctype(name: str, sysid: str | None, pubid: str | None, has_internal_subset: bool) -> None:
        # DTD eksternal (SYSTEM/PUBLIC) tidak pernah diambil oleh expat, tetapi tetap ditolak:
        # format yang didukung tidak memakainya.
        if sysid or pubid:
            raise DTDForbidden(name, sysid, pubid)

    parser.parser.StartDoctypeDeclHandler = doctype
    try:
        parser.feed(text)
        root = parser.close()
    except DefusedXmlException as exc:
        raise ImportFailure(
            ImportErrorCode.SCHEMA_INVALID,
            "The XML file declares entities or external references, which are not allowed.",
        ) from exc
    except StdET.ParseError as exc:
        line, column = getattr(exc, "position", (0, 0))
        raise ImportFailure(
            ImportErrorCode.SCHEMA_INVALID, f"Invalid XML at line {line}, column {column}."
        ) from exc
    count = 0
    for _ in root.iter():
        count += 1
        if count > limits.max_xml_elements:
            raise ImportFailure(
                ImportErrorCode.TOO_LARGE,
                f"The XML file contains more than {limits.max_xml_elements} elements (import limit).",
            )
    return XmlDocument(root)


def load_document(data: bytes, limits: Limits) -> Any:
    """Memuat laporan tidak tepercaya sebagai JSON, JSON Lines, atau XML menurut isinya."""
    text = _decode(data, limits)
    head = text.lstrip()
    if not head:
        raise ImportFailure(ImportErrorCode.UNSUPPORTED_FORMAT, "The file is empty.")
    if head.startswith("<"):
        return load_xml(text, limits)
    if not head.startswith(("{", "[")):
        raise ImportFailure(
            ImportErrorCode.UNSUPPORTED_FORMAT,
            "The file is not JSON, JSON Lines, or XML.",
        )
    try:
        return _parse_json_text(text, limits)
    except json.JSONDecodeError as exc:
        # "Extra data" setelah objek pertama: kemungkinan JSON Lines.
        if head.startswith("{") and exc.msg == "Extra data":
            return load_json_lines(text, limits)
        raise ImportFailure(
            ImportErrorCode.SCHEMA_INVALID, f"Invalid JSON at line {exc.lineno}, column {exc.colno}."
        ) from exc


# ---------------------------------------------------------------- utilitas


def canonical_json(value: Any) -> bytes:
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8")


def sha256_hex(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def pointer(*parts: str | int) -> str:
    """JSON Pointer (RFC 6901)."""
    return "".join("/" + str(p).replace("~", "~0").replace("/", "~1") for p in parts)


def clip(text: str | None, limit: int) -> str | None:
    if text is None:
        return None
    return text if len(text) <= limit else text[: limit - 1] + "…"


def as_dict(value: Any) -> dict[str, Any]:
    return value if isinstance(value, dict) else {}


def as_list(value: Any) -> list[Any]:
    return value if isinstance(value, list) else []


def as_str(value: Any) -> str | None:
    if isinstance(value, str):
        stripped = value.strip()
        return stripped or None
    if isinstance(value, int | float) and not isinstance(value, bool):
        return str(value)
    return None


def as_pos_int(value: Any) -> int | None:
    if isinstance(value, bool):
        return None
    if isinstance(value, int) and value >= 1:
        return value
    if isinstance(value, str) and value.isdigit() and int(value) >= 1:
        return int(value)
    return None


_CWE_RE = re.compile(r"(?i)\bcwe[-_ /:]*(\d{1,5})\b")


def cwe_from_tag(text: str) -> int | None:
    """CWE dari label terstruktur, mis. "CWE-89: ...", "external/cwe/cwe-78", "cwe_79"."""
    match = _CWE_RE.search(text)
    if match is None:
        return None
    value = int(match.group(1))
    return value if value >= 1 else None


def cwe_list(values: Iterable[Any]) -> tuple[int, ...]:
    found: list[int] = []
    for value in values:
        cwe: int | None
        if isinstance(value, bool):
            continue
        if isinstance(value, int):
            cwe = value if value >= 1 else None
        elif isinstance(value, str):
            cwe = int(value) if value.isdigit() else cwe_from_tag(value)
        else:
            cwe = None
        if cwe is not None and cwe not in found:
            found.append(cwe)
    return tuple(found)


_VULN_RE = re.compile(r"^[A-Z][A-Z0-9]*-[A-Za-z0-9._:-]+$")


def vuln_ids(values: Iterable[Any]) -> tuple[str, ...]:
    """Pengenal kerentanan (CVE-, GHSA-, PYSEC-, GO-, RUSTSEC-, ...), urutan dipertahankan, tanpa duplikat."""
    out: list[str] = []
    for value in values:
        text = as_str(value)
        if text is None:
            continue
        ident = text.upper() if text.upper().startswith(("CVE-", "GHSA-")) else text
        if ident.startswith("GHSA-"):
            ident = "GHSA-" + ident[5:].lower()
        if _VULN_RE.match(ident) and ident not in out:
            out.append(ident)
    return tuple(out)


def canonical_vuln_id(ids: Iterable[str]) -> str | None:
    """Pengenal kanonik untuk korelasi lintas alat: CVE lebih dulu, lalu GHSA, lalu yang pertama."""
    seq = list(ids)
    for prefix in ("CVE-", "GHSA-"):
        for ident in seq:
            if ident.startswith(prefix):
                return ident
    return seq[0] if seq else None


def normalize_path(uri: str | None, base_prefixes: Iterable[str] = ()) -> tuple[str | None, bool]:
    """Path relatif bergaya POSIX. Mengembalikan (path, masih_absolut)."""
    if uri is None:
        return None, False
    text = uri.strip()
    if not text:
        return None, False
    if text.lower().startswith("file://"):
        text = text[7:]
        if text.startswith("localhost/"):
            text = text[9:]
    text = text.replace("\\", "/")
    for prefix in base_prefixes:
        p = prefix.replace("\\", "/")
        if p.lower().startswith("file://"):
            p = p[7:]
        if p and text.startswith(p):
            text = text[len(p) :]
            break
    absolute = text.startswith("/") or bool(re.match(r"^[A-Za-z]:/", text))
    if not absolute:
        while text.startswith("./"):
            text = text[2:]
        parts = [part for part in PurePosixPath(text).parts if part not in (".", "")]
        text = "/".join(parts)
    return (text or None), absolute


def max_severity(values: Iterable[str]) -> Severity:
    best: Severity = "none"
    for value in values:
        if SEVERITY_ORDER.get(value, 0) > SEVERITY_ORDER[best]:
            best = value  # type: ignore[assignment]
    return best


def severity_from_score(score: float) -> Severity:
    """Skor CVSS-seperti (0-10), dipakai SARIF `security-severity` dan OSV `max_severity`."""
    if score >= 9.0:
        return "critical"
    if score >= 7.0:
        return "high"
    if score >= 4.0:
        return "medium"
    if score > 0.0:
        return "low"
    return "none"


def parse_score(value: Any) -> float | None:
    text = as_str(value)
    if text is None:
        return None
    try:
        score = float(text)
    except ValueError:
        return None
    return score if 0.0 <= score <= 10.0 else None


def mask_secret(value: str) -> str:
    """Hanya 4 karakter terakhir yang dipertahankan (docs/04 §2)."""
    tail = value[-4:] if len(value) > 8 else ""
    return f"[disamarkan:{len(value)}]…{tail}"


_SENSITIVE_KEY = (
    r"[\w.-]*(?:pass(?:word|wd)?|secret|token|api[_-]?key|private[_-]?key|access[_-]?key|credential)[\w.-]*"
)
# `password = "x"`, `api_key: x`, `DB_PASSWORD=x`, `"token": "x"` (HCL, YAML, env, JSON).
_CONFIG_KV = re.compile(
    rf"""(?P<k>["']?\b{_SENSITIVE_KEY}\b["']?\s*[:=]\s*)(?P<q>["']?)(?P<v>[^\s"'#,}}\]]+[^"'\n#,}}\]]*?)(?P=q)(?=\s*(?:[,}}\]#]|$))""",
    re.IGNORECASE | re.MULTILINE,
)
# Variabel lingkungan Kubernetes: `- name: ADMIN_API_KEY` lalu `value: x` di baris berikutnya.
_K8S_ENV = re.compile(
    rf"""(?P<k>name:\s*["']?{_SENSITIVE_KEY}["']?\s*\n\s*value:\s*)(?P<q>["']?)(?P<v>[^"'\n]+?)(?P=q)\s*$""",
    re.IGNORECASE | re.MULTILINE,
)


def mask_config_secrets(text: str | None) -> tuple[str | None, bool]:
    """Menyamarkan nilai kunci sensitif (password, token, api_key, secret, ...) di potongan konfigurasi.

    Dipakai untuk temuan IaC dan kontainer: alat seperti Checkov dan KICS menyertakan seluruh blok
    sumber daya sebagai snippet, termasuk nilai rahasia. Nilai yang sudah tersamarkan atau berupa
    rujukan (`var.x`, `${...}`, `{{ ... }}`) tidak diubah.
    """
    if not text:
        return text, False
    masked = False

    def repl(match: re.Match[str]) -> str:
        nonlocal masked
        value = match.group("v").strip()
        if (
            not value
            or "*" in value
            or "…" in value
            or value.startswith(("var.", "${", "{{", "$(", "secretKeyRef"))
        ):
            return match.group(0)
        masked = True
        return match.group("k") + match.group("q") + mask_secret(value) + match.group("q")

    out = _K8S_ENV.sub(repl, text)
    out = _CONFIG_KV.sub(repl, out)
    return out, masked


def mask_config_in_json(value: Any) -> tuple[Any, bool]:
    """`mask_config_secrets` pada setiap string di struktur JSON (salinan baru)."""
    if isinstance(value, str):
        return mask_config_secrets(value)
    if isinstance(value, list):
        pairs = [mask_config_in_json(v) for v in value]
        return [p[0] for p in pairs], any(p[1] for p in pairs)
    if isinstance(value, dict):
        out: dict[str, Any] = {}
        changed = False
        for key, item in value.items():
            out[key], c = mask_config_in_json(item)
            changed = changed or c
        return out, changed
    return value, False


def mask_in_text(text: str | None, secret: str | None) -> str | None:
    if text is None or not secret:
        return text
    return text.replace(secret, mask_secret(secret))


def iter_with_index(items: list[Any]) -> Iterator[tuple[int, dict[str, Any]]]:
    for index, item in enumerate(items):
        if isinstance(item, dict):
            yield index, item
