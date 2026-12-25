"""Read-only NCEX technology marker audit. Never executes embedded text.

Usage: python -B tools/audit_ncex_technology.py file.ncex [...]
Exit 2 means missing markers, 1 means unreadable, 0 means markers found.
Markers alone never establish machine readiness or parameter suitability.
"""
import json
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

LIMIT = 64 * 1024 * 1024


def audit(path):
    with zipfile.ZipFile(path) as archive:
        def read(name):
            info = archive.getinfo(name)
            if info.file_size > LIMIT or info.flag_bits & 1:
                raise ValueError("oversized or encrypted member")
            return archive.read(info).decode("utf-8-sig")

        def xml(name):
            source = read(name)
            if re.search(r"<!\s*(?:DOCTYPE|ENTITY)", source, re.I):
                raise ValueError("DTD is unsupported")
            return ET.fromstring(source)

        layers = {}
        for node in xml("CAD/Technology.xml").findall("./{*}Layer"):
            params = node.get("params", "")
            index = re.match(r"\s*\[(\d+)\]\s*=", params)
            if index:
                layers[int(index[1])] = {
                    "punch_marker": bool(re.search(r"\bPunch\s*=", params)),
                    "cut_marker": bool(re.search(r"\bCut\s*=", params)),
                }
        zones = {}
        for name in archive.namelist():
            if not re.fullmatch(r"CNC/(?:Base|Plate\d+)\.xml", name):
                continue
            indices = set()
            for item in xml(name).findall("./{*}cnc/{*}item"):
                source = read(item.attrib["href"])
                indices.update(map(int, re.findall(r"\bLayerIndex\s*=\s*(\d+)", source)))
            zones[name] = sorted(indices)
        if not zones:
            raise ValueError("no CNC zones")
        global_text = read("CNC/GlobalParam.zua")
        global_punch = bool(re.search(r"\bPunch\s*=", global_text))
        used = sorted({index for indices in zones.values() for index in indices})
        if not used:
            raise ValueError("no layer indices found")
        missing = [i for i in used if not layers.get(i, {}).get("punch_marker")]
        missing_cut = [i for i in used if not layers.get(i, {}).get("cut_marker")]
        return {
            "status": "MISSING_PROCESS_MARKERS" if missing or missing_cut or not global_punch else "UNVERIFIED",
            "zones": zones, "used_layers": used, "cad_layers_missing_punch": missing,
            "cad_layers_missing_cut": missing_cut,
            "global_punch_marker": global_punch,
        }


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit(__doc__)
    code = 0
    for path in sys.argv[1:]:
        try:
            result = audit(path)
            if result["status"] == "MISSING_PROCESS_MARKERS":
                code = max(code, 2)
        except (OSError, KeyError, ValueError, ET.ParseError, zipfile.BadZipFile) as exc:
            result = {"status": "INCOMPLETE", "error": type(exc).__name__}
            code = max(code, 1)
        print(json.dumps({"file": path, **result}, ensure_ascii=False, indent=2))
    sys.exit(code)
