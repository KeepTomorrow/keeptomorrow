#!/usr/bin/env python3
"""Validates Apple String Catalog (Localizable.xcstrings) and project.yml locales.

Checks:
1. Every localized string referenced in apple/App/*.swift exists in Localizable.xcstrings.
2. Every entry has complete translations for en, de, da, and ru.
3. Format specifiers (%@, %lld) match the source key in every translation and plural form.
4. Plural entries include required CLDR categories (one/other; Russian one/few/many/other).
5. Zero em dashes (U+2014) and zero forbidden medical-claim terms in any locale.
6. apple/project.yml declares every supported locale in CFBundleLocalizations.
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
APPLE_APP = ROOT / "apple" / "App"
CATALOG_PATH = APPLE_APP / "Localizable.xcstrings"
PROJECT_YML = ROOT / "apple" / "project.yml"

LOCALES = ("en", "de", "da", "es", "fr", "it", "pt", "nl", "sv", "nb", "fi", "pl", "cs", "tr", "ru", "uk")
FOUR_FORM_PLURALS = {"ru", "uk", "pl", "cs"}
SPECIFIER_RE = re.compile(r"%(?:lld|@)")

FORBIDDEN_BY_LOCALE = {
    "en": [re.compile(r"\b(?:treatment|therap(?:y|eutic)|cure|cures|relapse\s+prevention|medical\s+device)\b", re.I)],
    "de": [re.compile(r"\b(?:therapie(?:n|ren)?|therapeutisch\w*|behandlung(?:en)?|heilung|heilt|rückfallprävention|medizinprodukt\w*)\b", re.I)],
    "da": [re.compile(r"\b(?:terapi\w*|behandling(?:er|en)?|helbred\w*|tilbagefaldsforebyggelse|medicinsk\s+udstyr)\b", re.I)],
    "es": [re.compile(r"\b(?:tratamiento|terapia|terapéutic\w*|prevención\s+de\s+recaídas|cura\b|curación|garantiza\w*|dispositivo\s+médico)\b", re.I)],
    "fr": [re.compile(r"\b(?:traitement|thérapie|thérapeutique\w*|prévention\s+des\s+rechutes|guérison|guérit|garantit|garantissent|dispositif\s+médical)\b", re.I)],
    "it": [re.compile(r"\b(?:trattamento|terapia|terapeutic\w*|prevenzione\s+delle\s+ricadute|guarigione|guarisce|garantisce|garantiscono|dispositivo\s+medico)\b", re.I)],
    "pt": [re.compile(r"\b(?:tratamento|terapia|terapêutic\w*|prevenção\s+de\s+recaídas|cura\b|curar|garante\w*|dispositivo\s+médico)\b", re.I)],
    "nl": [re.compile(r"\b(?:behandeling|therapie|therapeutisch\w*|terugvalpreventie|genezing|geneest|garandeert|garanderen|medisch\s+hulpmiddel)\b", re.I)],
    "sv": [re.compile(r"\b(?:behandling|terapi|terapeutisk\w*|återfallsprevention|botemedel|botar|garanterar|medicinteknisk)\b", re.I)],
    "nb": [re.compile(r"\b(?:behandling|terapi|terapeutisk\w*|tilbakefallsforebygging|helbredelse|helbreder|garanterer|medisinsk\s+utstyr)\b", re.I)],
    "fi": [re.compile(r"\b(?:hoito|hoitoa|hoitoon|terapia|terapiaa|terapian|terapeuttin\w*|parantaa|parannuskeino|takaa|lääkinnällinen\s+laite)\b", re.I)],
    "pl": [re.compile(r"\b(?:leczeni\w*|terapi\w*|terapeutyczn\w*|wylecz\w*|uzdrowi\w*|gwarantuj\w*|wyrób\s+medyczny)\b", re.I)],
    "cs": [re.compile(r"\b(?:léčb\w*|léčen\w*|terapi\w*|terapeutick\w*|vyléč\w*|zaručuj\w*|garantuj\w*|zdravotnický\s+prostředek)\b", re.I)],
    "tr": [re.compile(r"\b(?:tedavi\w*|terapi\w*|iyileştir\w*|garanti\s+ed\w*|tıbbi\s+cihaz)\b", re.I)],
    "ru": [re.compile(r"(?<!\w)(?:лечени\w*|терапи\w*|терапевтич\w*|излечени\w*|исцелени\w*|медицинск\w*\s+издели\w*|профилактик\w*\s+рецидив\w*)", re.I)],
    "uk": [re.compile(r"(?<!\w)(?:лікуванн\w*|терапі\w*|терапевтич\w*|виліку\w*|зцілен\w*|гаранту\w*|медичн\w*\s+вироб\w*)", re.I)],
}

SWIFT_PATTERNS = [
    re.compile(r'String\(localized:\s*"((?:[^"\\]|\\.)*)"\)', re.S),
    re.compile(r'\b(?:Text|Button|Toggle|Picker|SecureField|TextField|Label|pinField|emailField)\(\s*"((?:[^"\\]|\\.)*)"', re.S),
    re.compile(r'\bsection\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"', re.S),
    re.compile(r'FeatureRow\(\s*label:\s*"((?:[^"\\]|\\.)*)"', re.S),
]


def swift_literal_to_key(raw: str) -> str:
    out: list[str] = []
    i = 0
    while i < len(raw):
        if raw[i : i + 2] == r"\(":
            depth = 1
            j = i + 2
            while j < len(raw) and depth > 0:
                if raw[j] == "(":
                    depth += 1
                elif raw[j] == ")":
                    depth -= 1
                j += 1
            expr = raw[i + 2 : j - 1].strip()
            out.append("%lld" if expr in ("waitSeconds", "waitDays", "protectedDays") else "%@")
            i = j
        elif raw[i] == "\\" and i + 1 < len(raw):
            nxt = raw[i + 1]
            out.append({'"': '"', "'": "'", "\\": "\\", "n": "\n", "t": "\t"}.get(nxt, nxt))
            i += 2
        else:
            out.append(raw[i])
            i += 1
    return "".join(out)


def extract_swift_keys() -> set[str]:
    keys: set[str] = set()
    for path in sorted(APPLE_APP.glob("*.swift")):
        src = path.read_text(encoding="utf-8")
        for pat in SWIFT_PATTERNS:
            for match in pat.finditer(src):
                for group in match.groups():
                    if group is not None:
                        keys.add(swift_literal_to_key(group))
    return keys


def main() -> int:
    errors: list[str] = []

    if not CATALOG_PATH.exists():
        print(f"ERROR: missing {CATALOG_PATH}", file=sys.stderr)
        return 1

    catalog = json.loads(CATALOG_PATH.read_text(encoding="utf-8"))
    if catalog.get("sourceLanguage") != "en" or catalog.get("version") != "1.0":
        errors.append("Localizable.xcstrings must have sourceLanguage='en' and version='1.0'")

    entries: dict = catalog.get("strings", {})
    swift_keys = extract_swift_keys()
    catalog_keys = set(entries.keys())

    missing_in_catalog = sorted(swift_keys - catalog_keys)
    unused_in_catalog = sorted(catalog_keys - swift_keys)
    if missing_in_catalog:
        errors.append(f"Keys referenced in Swift but missing in Localizable.xcstrings: {missing_in_catalog}")
    if unused_in_catalog:
        errors.append(f"Unused keys in Localizable.xcstrings: {unused_in_catalog}")

    for key, entry in sorted(entries.items()):
        expected_specs = SPECIFIER_RE.findall(key)
        locs = entry.get("localizations", {})
        is_plural = "%lld" in expected_specs

        for lang in LOCALES:
            if lang not in locs:
                errors.append(f"[{lang}] missing translation for {key!r}")
                continue
            loc = locs[lang]
            if is_plural:
                plural = loc.get("variations", {}).get("plural", {})
                required = ("one", "few", "many", "other") if lang in FOUR_FORM_PLURALS else ("one", "other")
                for cat in required:
                    if cat not in plural:
                        errors.append(f"[{lang}] missing plural form {cat!r} for {key!r}")
                        continue
                    unit = plural[cat].get("stringUnit", {})
                    val = unit.get("value", "")
                    check_value(errors, lang, f"{key} [{cat}]", val, expected_specs)
            else:
                unit = loc.get("stringUnit", {})
                val = unit.get("value", "")
                check_value(errors, lang, key, val, expected_specs)

    yml_text = PROJECT_YML.read_text(encoding="utf-8")
    if "CFBundleLocalizations:" not in yml_text:
        errors.append("apple/project.yml is missing CFBundleLocalizations")
    else:
        for lang in LOCALES:
            if f"- {lang}" not in yml_text:
                errors.append(f"apple/project.yml CFBundleLocalizations is missing {lang!r}")

    if errors:
        for err in errors:
            print(f"ERROR: {err}", file=sys.stderr)
        return 1

    print(f"apple i18n OK: {len(entries)} keys across {', '.join(LOCALES)}")
    return 0


def check_value(errors: list[str], lang: str, label: str, value: str, expected_specs: list[str]) -> None:
    if not value or not value.strip():
        errors.append(f"[{lang}] empty value for {label!r}")
        return
    if "\u2014" in value:
        errors.append(f"[{lang}] em dash found in {label!r}: {value!r}")
    actual_specs = SPECIFIER_RE.findall(value)
    if sorted(actual_specs) != sorted(expected_specs):
        errors.append(f"[{lang}] specifier mismatch in {label!r}: expected {expected_specs}, got {actual_specs}")
    for pat in FORBIDDEN_BY_LOCALE[lang]:
        if pat.search(value):
            errors.append(f"[{lang}] forbidden medical term in {label!r}: {value!r}")


if __name__ == "__main__":
    raise SystemExit(main())
