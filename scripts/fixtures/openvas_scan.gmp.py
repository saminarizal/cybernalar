# Skrip gvm-script (gvm-tools): pindai satu host vulnlab-portal dengan OpenVAS dan cetak laporan XML ke stdout.
#
# Dipakai hanya oleh .github/workflows/generate-fixture-openvas.yml terhadap kontainer vulnlab-portal di jaringan
# Docker internal runner. Konfigurasi "Full and fast" (safe checks); tidak ada target lain.
# Pemakaian: gvm-script ... socket openvas_scan.gmp.py <ip-target> [wait|scan]
#   wait : tunggu sampai feed NVT dimuat (keluar 0 bila siap)
#   scan : buat target + tugas, jalankan, tunggu selesai, cetak laporan XML
# Variabel `gmp` dan `args` disediakan gvm-script.

import sys
import time

from lxml import etree

FULL_AND_FAST = "Full and fast"
PORT_LIST = "All IANA assigned TCP"
SCANNER = "OpenVAS Default"
XML_FORMAT = "XML"


def log(*parts):
    print(*parts, file=sys.stderr, flush=True)


def find_id(response, xpath, name):
    for el in response.xpath(xpath):
        if (el.findtext("name") or "").strip() == name:
            return el.get("id")
    return None


def wait_for_feed(timeout_s):
    deadline = time.time() + timeout_s
    while time.time() < deadline:
        configs = gmp.get_scan_configs(details=True)
        for cfg in configs.xpath("config"):
            if (cfg.findtext("name") or "").strip() == FULL_AND_FAST:
                nvts = int(cfg.findtext("nvt_count") or "0")
                log(f"Full and fast: {nvts} NVT")
                if nvts > 1000:
                    return True
        time.sleep(60)
    return False


def scan(host):
    port_list = find_id(gmp.get_port_lists(), "port_list", PORT_LIST)
    config = find_id(gmp.get_scan_configs(), "config", FULL_AND_FAST)
    scanner = find_id(gmp.get_scanners(), "scanner", SCANNER)
    report_format = find_id(gmp.get_report_formats(), "report_format", XML_FORMAT)
    log("ids", port_list, config, scanner, report_format)
    target = gmp.create_target(name="vulnlab-portal", hosts=[host], port_list_id=port_list).get("id")
    task = gmp.create_task(name="vulnlab-portal", config_id=config, target_id=target, scanner_id=scanner).get("id")
    report = gmp.start_task(task).findtext("report_id")
    while True:
        status = gmp.get_task(task).find("task/status").text
        progress = gmp.get_task(task).findtext("task/progress")
        log("status", status, progress)
        if status in ("Done", "Stopped", "Interrupted"):
            break
        time.sleep(60)
    if status != "Done":
        raise SystemExit(f"scan ended with status {status}")
    response = gmp.get_report(report, report_format_id=report_format, ignore_pagination=True, details=True)
    sys.stdout.write(etree.tostring(response, encoding="unicode"))


mode = args.script[2] if len(args.script) > 2 else "scan"
if mode == "wait":
    sys.exit(0 if wait_for_feed(150 * 60) else 1)
scan(args.script[1])
