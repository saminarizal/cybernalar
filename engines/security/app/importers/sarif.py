"""Importer SARIF 2.1.0 (OASIS) dengan profil per alat.

Tingkat dukungan:
- L2 untuk alat berprofil yang pemetaannya diuji dengan fixture nyata (Semgrep, Bandit, Trivy,
  OSV-Scanner, ZAP);
- L1 untuk SARIF dari alat lain: hasil, lokasi, `level`, `security-severity`, dan CWE dari
  taxa/relationships/tags dibaca; tidak ada pemetaan khusus alat.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from typing import Any

from app.importers.bandit_json import SECRET_TESTS, mask_string_literals
from app.importers.base import (
    Confidence,
    FindingType,
    ImportErrorCode,
    ImportFailure,
    PackageRef,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    WebRef,
    as_dict,
    as_list,
    as_pos_int,
    as_str,
    cwe_from_tag,
    cwe_list,
    iter_with_index,
    mask_config_in_json,
    mask_config_secrets,
    mask_secret,
    normalize_path,
    parse_score,
    pointer,
    severity_from_score,
    vuln_ids,
)

LEVEL_SEVERITY: dict[str, Severity] = {"error": "high", "warning": "medium", "note": "low", "none": "info"}
NON_FINDING_KINDS = frozenset({"pass", "notApplicable"})
CONFIDENCE_WORDS: dict[str, Confidence] = {"high": "high", "medium": "medium", "low": "low"}


@dataclass(frozen=True, slots=True)
class ToolProfile:
    tool: str
    label: str
    default_type: FindingType


PROFILES: dict[str, ToolProfile] = {
    "semgrep": ToolProfile("semgrep", "Semgrep", "code"),
    "opengrep": ToolProfile("opengrep", "Opengrep", "code"),
    "bandit": ToolProfile("bandit", "Bandit", "code"),
    "trivy": ToolProfile("trivy", "Trivy", "dependency"),
    "osv-scanner": ToolProfile("osv-scanner", "OSV-Scanner", "dependency"),
    "zap": ToolProfile("zap", "ZAP", "web"),
    # IaC dan kontainer (0.2.0): snippet berisi blok konfigurasi, jadi nilai rahasia disamarkan.
    "checkov": ToolProfile("checkov", "Checkov", "configuration"),
    "kics": ToolProfile("kics", "KICS", "configuration"),
    "hadolint": ToolProfile("hadolint", "Hadolint", "configuration"),
    "gitleaks": ToolProfile("gitleaks", "Gitleaks", "code"),
}


def _profile_for(driver_name: str | None) -> ToolProfile | None:
    if driver_name is None:
        return None
    key = driver_name.strip().lower()
    if key in PROFILES:
        return PROFILES[key]
    if key in {"semgrep oss", "semgrep ce"}:
        return PROFILES["semgrep"]
    if key in {"osv scanner", "osv-scanner"} or key.startswith("osv-scanner"):
        return PROFILES["osv-scanner"]
    if key in {"owasp zap", "zap by checkmarx"} or key.startswith("zap"):
        return PROFILES["zap"]
    return None


class SarifImporter:
    format_id = "sarif-2.1.0"
    parser_version = "sarif-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if not isinstance(doc.get("runs"), list):
            return 0.0
        version = as_str(doc.get("version"))
        schema = as_str(doc.get("$schema")) or ""
        if version == "2.1.0":
            return 1.0
        if "sarif" in schema.lower():
            return 0.6
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        if as_str(doc.get("version")) != "2.1.0":
            raise ImportFailure(
                ImportErrorCode.UNSUPPORTED_FORMAT,
                "Only SARIF version 2.1.0 is supported.",
                "/version",
            )
        runs = as_list(doc.get("runs"))
        total = sum(len(as_list(as_dict(r).get("results"))) for r in runs)
        results: list[RawResult] = []
        names: list[str] = []
        versions: list[str] = []
        profiled = True
        for run_index, run in iter_with_index(runs):
            driver = as_dict(as_dict(run.get("tool")).get("driver"))
            name = as_str(driver.get("name"))
            version = as_str(driver.get("semanticVersion")) or as_str(driver.get("version"))
            profile = _profile_for(name)
            profiled = profiled and profile is not None
            if name and name not in names:
                names.append(name)
            if version and version not in versions:
                versions.append(version)
            results.extend(_parse_run(run, run_index, name or "SARIF", profile, ctx, total))
        if not runs:
            ctx.warnings.append("The SARIF file contains no runs.")
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L2" if profiled and runs else "L1",
            tool_name=", ".join(names) or None,
            tool_version=", ".join(versions) or None,
            results=results,
            warnings=ctx.warnings,
        )


def _parse_run(
    run: dict[str, Any],
    run_index: int,
    tool_name: str,
    profile: ToolProfile | None,
    ctx: ParseContext,
    total: int,
) -> list[RawResult]:
    driver = as_dict(as_dict(run.get("tool")).get("driver"))
    rules = as_list(driver.get("rules"))
    rule_by_id = {as_str(r.get("id")): r for r in rules if isinstance(r, dict) and as_str(r.get("id"))}
    base_prefixes = [
        *ctx.path_bases,
        *(
            uri
            for base in as_dict(run.get("originalUriBaseIds")).values()
            if (uri := as_str(as_dict(base).get("uri"))) is not None
        ),
    ]
    artifacts = as_list(run.get("artifacts"))
    out: list[RawResult] = []
    absolute_paths = 0
    for index, result in iter_with_index(as_list(run.get("results"))):
        ctx.tick(total)
        ptr = pointer("runs", run_index, "results", index)
        rule = _resolve_rule(result, rules, rule_by_id)
        raw = _parse_result(result, rule, ptr, tool_name, profile, base_prefixes, artifacts)
        if raw is None:
            continue
        if raw.location.uri and raw.finding_type != "web" and raw.location.uri.startswith("/"):
            absolute_paths += 1
        out.append(raw)
    if absolute_paths:
        ctx.warnings.append(
            f"{absolute_paths} results use absolute paths; "
            "run the tool from the project root so paths are relative."
        )
    return out


def _resolve_rule(
    result: dict[str, Any], rules: list[Any], rule_by_id: dict[str | None, Any]
) -> dict[str, Any]:
    rule_ref = as_dict(result.get("rule"))
    index = result.get("ruleIndex", rule_ref.get("index"))
    if isinstance(index, int) and not isinstance(index, bool) and 0 <= index < len(rules):
        return as_dict(rules[index])
    rule_id = as_str(result.get("ruleId")) or as_str(rule_ref.get("id"))
    return as_dict(rule_by_id.get(rule_id))


def _message(result: dict[str, Any], rule: dict[str, Any]) -> str | None:
    msg = as_dict(result.get("message"))
    text = as_str(msg.get("text")) or as_str(msg.get("markdown"))
    if text is None and (msg_id := as_str(msg.get("id"))):
        template = as_str(as_dict(as_dict(rule.get("messageStrings")).get(msg_id)).get("text"))
        if template:
            args = [str(a) for a in as_list(msg.get("arguments"))]
            text = re.sub(
                r"\{(\d+)\}", lambda m: args[int(m.group(1))] if int(m.group(1)) < len(args) else "", template
            )
    return text


def _severity(
    result: dict[str, Any], rule: dict[str, Any], profile: ToolProfile | None
) -> tuple[str | None, Severity]:
    level = as_str(result.get("level")) or as_str(as_dict(rule.get("defaultConfiguration")).get("level"))
    props = as_dict(result.get("properties"))
    rule_props = as_dict(rule.get("properties"))
    if profile is not None and profile.tool == "bandit":
        sev = (as_str(props.get("issue_severity")) or "").lower()
        if sev in {"high", "medium", "low"}:
            return level or sev.upper(), sev  # type: ignore[return-value]
    score = parse_score(props.get("security-severity")) or parse_score(rule_props.get("security-severity"))
    if score is not None:
        return level, severity_from_score(score)
    return level, LEVEL_SEVERITY.get(level or "warning", "medium")


def _confidence(result: dict[str, Any], rule: dict[str, Any]) -> Confidence | None:
    props = as_dict(result.get("properties"))
    rule_props = as_dict(rule.get("properties"))
    direct = (
        as_str(props.get("issue_confidence"))
        or as_str(props.get("confidence"))
        or as_str(rule_props.get("confidence"))
        or ""
    ).lower()
    if direct in CONFIDENCE_WORDS:
        return CONFIDENCE_WORDS[direct]
    for tag in as_list(rule_props.get("tags")):
        text = (as_str(tag) or "").lower()
        if text.endswith(" confidence") and text.split()[0] in CONFIDENCE_WORDS:
            return CONFIDENCE_WORDS[text.split()[0]]
    return None


def _cwes(result: dict[str, Any], rule: dict[str, Any], run_taxa: list[Any] | None = None) -> tuple[int, ...]:
    found: list[Any] = []
    for taxon in as_list(result.get("taxa")):
        component = as_str(as_dict(as_dict(taxon).get("toolComponent")).get("name")) or ""
        ident = as_str(as_dict(taxon).get("id"))
        if ident and ("cwe" in component.lower() or ident.upper().startswith("CWE")):
            found.append(ident if ident.upper().startswith("CWE") else f"CWE-{ident}")
    for rel in as_list(rule.get("relationships")):
        target = as_dict(as_dict(rel).get("target"))
        component = as_str(as_dict(target.get("toolComponent")).get("name")) or ""
        ident = as_str(target.get("id"))
        if ident and "cwe" in component.lower():
            found.append(ident if ident.upper().startswith("CWE") else f"CWE-{ident}")
    for source in (as_dict(rule.get("properties")), as_dict(result.get("properties"))):
        for tag in as_list(source.get("tags")):
            text = as_str(tag)
            if text and cwe_from_tag(text) is not None:
                found.append(text)
        for key in ("cwe", "cwe_ids", "cweid"):
            value = source.get(key)
            found.extend(as_list(value) if isinstance(value, list) else [value] if value is not None else [])
    return cwe_list(v for v in found if not (isinstance(v, str) and v.strip() in {"-1", "0"}))


def _location(
    result: dict[str, Any], base_prefixes: list[str], artifacts: list[Any]
) -> tuple[SourceLocation, str | None, str | None]:
    """(lokasi, uri asli, snippet)."""
    for loc in as_list(result.get("locations")):
        phys = as_dict(as_dict(loc).get("physicalLocation"))
        art = as_dict(phys.get("artifactLocation"))
        uri = as_str(art.get("uri"))
        art_index = art.get("index")
        if uri is None and isinstance(art_index, int) and 0 <= art_index < len(artifacts):
            uri = as_str(as_dict(as_dict(artifacts[art_index]).get("location")).get("uri"))
        region = as_dict(phys.get("region"))
        snippet = as_str(as_dict(region.get("snippet")).get("text"))
        path, _ = (
            normalize_path(uri, base_prefixes)
            if uri and "://" not in uri.replace("file://", "")
            else (uri, False)
        )
        location = SourceLocation(
            uri=path,
            start_line=as_pos_int(region.get("startLine")),
            start_column=as_pos_int(region.get("startColumn")),
            end_line=as_pos_int(region.get("endLine")),
            end_column=as_pos_int(region.get("endColumn")),
        )
        return location, uri, snippet
    return SourceLocation(), None, None


_PKG_LINE = re.compile(r"^(Package|Installed Version|Fixed Version|Severity)\s*:\s*(.+)$", re.MULTILINE)


def _trivy_details(message: str | None, rule: dict[str, Any]) -> tuple[FindingType, PackageRef | None]:
    tags = {(as_str(t) or "").lower() for t in as_list(as_dict(rule.get("properties")).get("tags"))}
    if "misconfiguration" in tags:
        return "configuration", None
    if "secret" in tags:
        return "code", None
    fields = {m.group(1).lower(): m.group(2).strip() for m in _PKG_LINE.finditer(message or "")}
    name = fields.get("package")
    if name:
        return "dependency", PackageRef(
            ecosystem=None,
            name=name,
            version=fields.get("installed version"),
            fixed_version=fields.get("fixed version"),
        )
    return "dependency", None


_OSV_MESSAGE = re.compile(
    r"Package '(?P<pkg>.+)@(?P<ver>[^'@]+)' is vulnerable to '(?P<id>[^']+)'"
    r"(?: \(also known as (?P<aka>.+)\))?"
)


def _osv_details(message: str | None, manifest: str | None) -> tuple[PackageRef | None, list[str]]:
    """OSV-Scanner SARIF tidak memuat paket terstruktur; nama/versi dibaca dari pesan bakunya."""
    match = _OSV_MESSAGE.search(message or "")
    if match is None:
        return None, []
    aliases = re.findall(r"'([^']+)'", match.group("aka") or "")
    return PackageRef(None, match.group("pkg"), match.group("ver"), None, manifest), aliases


def _sanitize_zap(result: dict[str, Any]) -> tuple[dict[str, Any], bool]:
    """Badan HTTP dibuang; nilai Cookie/Set-Cookie/Authorization disamarkan."""
    copy = json.loads(json.dumps(result))
    masked = False
    for key in ("webRequest", "webResponse"):
        part = as_dict(copy.get(key))
        part.pop("body", None)
        headers = as_dict(part.get("headers"))
        for name in list(headers):
            if name.lower() in {"cookie", "set-cookie", "authorization", "proxy-authorization"}:
                value = as_str(headers[name]) or ""
                headers[name] = mask_secret(value)
                masked = True
    return copy, masked


def _parse_result(
    result: dict[str, Any],
    rule: dict[str, Any],
    ptr: str,
    tool_name: str,
    profile: ToolProfile | None,
    base_prefixes: list[str],
    artifacts: list[Any],
) -> RawResult | None:
    kind = as_str(result.get("kind")) or "fail"
    rule_id = as_str(result.get("ruleId")) or as_str(rule.get("id"))
    message = _message(result, rule)
    level, severity = _severity(result, rule, profile)
    location, original_uri, snippet = _location(result, base_prefixes, artifacts)
    finding_type: FindingType = profile.default_type if profile else "code"
    package: PackageRef | None = None
    web: WebRef | None = None
    vulns: tuple[str, ...] = ()
    tool = profile.label if profile else tool_name

    if profile is not None and profile.tool == "trivy":
        finding_type, package = _trivy_details(message, rule)
        if finding_type == "dependency" and package is not None:
            package = PackageRef(None, package.name, package.version, package.fixed_version, location.uri)
            vulns = vuln_ids([rule_id])
    elif profile is not None and profile.tool == "osv-scanner":
        package, aliases = _osv_details(message, location.uri)
        vulns = vuln_ids([rule_id, *aliases, *as_list(rule.get("deprecatedIds"))])
    elif profile is not None and profile.tool == "zap":
        url = original_uri
        request = as_dict(result.get("webRequest"))
        web = WebRef(
            method=as_str(request.get("method")),
            url=as_str(request.get("target")) or url or "",
            param=as_str(as_dict(result.get("properties")).get("param")),
        )
        location = SourceLocation(uri=web.url or None)
    elif finding_type == "code" and location.uri and "://" in location.uri:
        finding_type, web = "web", WebRef(None, location.uri)

    fingerprints = {**as_dict(result.get("fingerprints")), **as_dict(result.get("partialFingerprints"))}
    tool_fp = next(
        (v for v in (as_str(x) for x in fingerprints.values()) if v and v != "requires login"),
        None,
    )
    raw_json = dict(result)
    secret_masked = False
    if profile is not None and profile.tool == "zap":
        raw_json, secret_masked = _sanitize_zap(raw_json)
    if profile is not None and profile.tool == "bandit" and rule_id in SECRET_TESTS:
        raw_json, secret_masked = _mask_sarif_snippets(raw_json)
        if snippet:
            snippet = mask_string_literals(snippet)[0]
        if message:
            message = mask_string_literals(message)[0]
    if finding_type == "configuration":
        raw_json, config_masked = mask_config_in_json(raw_json)
        snippet, snippet_masked = mask_config_secrets(snippet)
        message, message_masked = mask_config_secrets(message)
        secret_masked = secret_masked or config_masked or snippet_masked or message_masked
    suppressed = bool(as_list(result.get("suppressions")))
    tool_status = "suppressed" if suppressed else kind if kind in NON_FINDING_KINDS else None
    title = as_str(as_dict(rule.get("shortDescription")).get("text")) or as_str(rule.get("name"))
    if title and title.startswith("Semgrep Finding: "):
        title = None
    return RawResult(
        json_pointer=ptr,
        tool_name=tool,
        rule_id=rule_id,
        reported_level=level,
        reported_severity=severity,
        message=message,
        finding_type=finding_type,
        location=location,
        cwe_ids=_cwes(result, rule),
        vuln_ids=vulns,
        reported_confidence=_confidence(result, rule),
        title=title,
        snippet=snippet,
        help_uri=as_str(rule.get("helpUri")),
        package=package,
        web=web,
        tool_fingerprint=tool_fp,
        tool_status=tool_status,
        secret_masked=secret_masked,
        raw_json=raw_json,
    )


def _mask_sarif_snippets(result: dict[str, Any]) -> tuple[dict[str, Any], bool]:
    """Salinan hasil dengan literal string pada snippet lokasi disamarkan."""
    masked_any = False
    copy = json.loads(json.dumps(result))
    msg = as_dict(copy.get("message"))
    if (text := as_str(msg.get("text"))) is not None:
        msg["text"], changed = mask_string_literals(text)
        masked_any = masked_any or changed
    for loc in as_list(copy.get("locations")):
        phys = as_dict(as_dict(loc).get("physicalLocation"))
        for region_key in ("region", "contextRegion"):
            snippet = as_dict(as_dict(phys.get(region_key)).get("snippet"))
            text = as_str(snippet.get("text"))
            if text:
                snippet["text"], changed = mask_string_literals(text)
                masked_any = masked_any or changed
    return copy, masked_any
