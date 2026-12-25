"""Compare NCEX technology table shapes without executing Lua or printing values.

Usage: python -B tools/compare_ncex_technology.py web.ncex cyclone.ncex [--defaults LayerParam.ini]
Only data table literals are supported. This does not certify machining settings.
"""
import argparse
import collections
from decimal import Decimal
import json
import re
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

TOKEN = re.compile(
    r"""\s+|--[^\r\n]*|\[(?P<eq>=*)\[.*?\](?P=eq)\]|"""
    r'''"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|'''
    r"""[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?|[A-Za-z_]\w*|[{}\[\]=,;]""",
    re.S,
)


class TableReader:
    def __init__(self, text, offset=0):
        self.text, self.pos = text, offset
        self.current = self.next()

    def next(self):
        while self.pos < len(self.text):
            match = TOKEN.match(self.text, self.pos)
            if not match:
                raise ValueError("unsupported table syntax")
            self.pos = match.end()
            token = match[0]
            if not token.isspace() and not token.startswith("--"):
                return token
        return ""

    def take(self, expected=None):
        token = self.current
        if expected is not None and token != expected:
            raise ValueError("unexpected table token")
        self.current = self.next()
        return token

    def value(self, depth=0):
        if depth > 32:
            raise ValueError("table too deep")
        if self.current == "{":
            self.take("{")
            result, sequence = {}, 1
            while self.current != "}":
                if self.current == "[":
                    self.take("[")
                    key = self.take()
                    self.take("]")
                    self.take("=")
                elif re.fullmatch(r"[A-Za-z_]\w*", self.current) and self.current not in ("true", "false", "nil"):
                    key = self.take()
                    self.take("=")
                else:
                    key = str(sequence)
                    sequence += 1
                if key in result:
                    raise ValueError("duplicate table key")
                result[key] = self.value(depth + 1)
                if self.current in (",", ";"):
                    self.take()
                elif self.current != "}":
                    raise ValueError("missing table separator")
            self.take("}")
            return result
        token = self.current
        if not token:
            raise ValueError("missing value")
        if token.startswith(('"', "'", "[[")) or re.match(r"\[=+\[", token):
            value = ("string", token)
        elif token in ("true", "false", "nil"):
            value = ("literal", token)
        else:
            try:
                value = Decimal(token)
            except Exception as exc:
                raise ValueError("unsupported value") from exc
        self.current = self.next()
        return value


def read_table(text, offset):
    return TableReader(text, offset).value()


def parse_table(text, offset):
    # Locate the matching brace first so nested readers never consume a script.
    start, depth, pos = offset, 0, offset
    while pos < len(text):
        match = TOKEN.match(text, pos)
        if not match:
            raise ValueError("unsupported table syntax")
        tok = match[0]
        pos = match.end()
        if tok == "{":
            depth += 1
        elif tok == "}":
            depth -= 1
            if depth == 0:
                return read_table(text[start:pos], 0)
    raise ValueError("unterminated table")


def table_after(text, pattern):
    match = re.search(pattern + r"\s*=\s*(?=\{)", text)
    if not match:
        raise ValueError("table not found")
    return parse_table(text, match.end())


def technology(path):
    with zipfile.ZipFile(path) as archive:
        def read(name):
            info = archive.getinfo(name)
            if info.file_size > 64 * 1024 * 1024:
                raise ValueError("member too large")
            return archive.read(info).decode("utf-8-sig")
        source = read("CAD/Technology.xml")
        if re.search(r"<!\s*(?:DOCTYPE|ENTITY)", source, re.I):
            raise ValueError("DTD unsupported")
        layers = {}
        for node in ET.fromstring(source).findall("./{*}Layer"):
            params = node.get("params", "")
            match = re.match(r"\s*\[(\d+)\]\s*=\s*(?=\{)", params)
            if match:
                layers[match[1]] = parse_table(params, match.end())
        gp = table_after(read("CNC/GlobalParam.zua"), r"\bGP")
        return layers, gp


def differences(a, b, prefix="", depth=0):
    result = []
    for key in sorted(a.keys() | b.keys()):
        path = prefix + key
        if key not in a or key not in b:
            result.append(path + (" (only first)" if key in a else " (only second)"))
        elif isinstance(a[key], dict) and isinstance(b[key], dict) and depth < 2:
            result.extend(differences(a[key], b[key], path + ".", depth + 1))
        elif a[key] != b[key]:
            result.append(path)
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("first")
    parser.add_argument("second")
    parser.add_argument("--defaults")
    args = parser.parse_args()
    first, gp1 = technology(args.first)
    second, gp2 = technology(args.second)
    result = {
        "layers": [sorted(first), sorted(second)],
        "layer0_fields": [sorted(first.get("0", {})), sorted(second.get("0", {}))],
        "global_layer_keys": [sorted(gp1), sorted(gp2)],
        "layer0_vs_global0": [
            differences(first.get("0", {}), gp1.get("0", {})),
            differences(second.get("0", {}), gp2.get("0", {})),
        ],
        "layer0_differences": differences(first.get("0", {}), second.get("0", {})),
    }
    if args.defaults:
        text = Path(args.defaults).read_bytes().decode("gb18030", errors="replace")
        defaults = table_after(text, r"\bOneLayerParam")
        result["layer0_vs_installed_defaults"] = [
            differences(first.get("0", {}), defaults),
            differences(second.get("0", {}), defaults),
        ]
    print(json.dumps(result, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
