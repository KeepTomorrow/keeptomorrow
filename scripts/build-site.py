#!/usr/bin/env python3
"""Extracts English strings and builds localized static website pages, i18n.js, and sitemap.xml.

Usage:
  python3 scripts/build-site.py --extract   # Refresh website/i18n/en.json from English HTML + UI defaults
  python3 scripts/build-site.py             # Build /<lang>/*.html, update en hreflang/switcher, i18n.js, sitemap.xml
  python3 scripts/build-site.py --check     # Fail if translations are incomplete or generated files are stale
"""
from __future__ import annotations

import argparse
import html
import json
import re
import sys
from html.parser import HTMLParser
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "website"
I18N_DIR = SITE / "i18n"
LOCALES_FILE = I18N_DIR / "locales.json"

VOID = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"}
SVG_SELF = {"path", "circle", "rect", "line", "polyline", "polygon", "use", "stop", "ellipse"}

# Leaf blocks whose entire inner HTML is translated as a single unit.
BLOCK_TAGS = {"h1", "h2", "h3", "p", "li", "dt", "dd", "th", "td", "summary", "button", "noscript", "address"}

# Elements/classes/ids whose text is purely numeric, a hash, or non-translatable.
SKIP_IDS = {"stat-blocked", "coverage-pct"}
SKIP_CLASSES = {"print", "swatch", "live-dot"}

# JSON-LD string fields to translate (and values that stay unchanged).
LD_TRANSLATE_KEYS = {"name", "description", "text"}
LD_KEEP_VALUES = {"KeepTomorrow", "Mattias Schmidt"}
LD_URL_KEYS = {"url", "item", "downloadUrl"}

HREFLANG_RE = re.compile(r"\n?<!-- i18n:hreflang -->.*?<!-- /i18n:hreflang -->", re.S)
I18N_SCRIPT_RE = re.compile(r'\n?<script src="/i18n\.js" defer></script>')
LANG_SWITCH_RE = re.compile(r"\n?[ \t]*<!-- i18n:lang-switch -->.*?<!-- /i18n:lang-switch -->", re.S)
FOOTER_LANGS_RE = re.compile(r"\n?[ \t]*<!-- i18n:footer-langs -->.*?<!-- /i18n:footer-langs -->", re.S)

DEFAULT_UI = {
    "langLabel": "Language",
    "langSearchPlaceholder": "Search language...",
    "langSearchEmpty": "No matching language",
    "whenTemplate": "Ask on {start} and you can unlock on {end}.",
    "lossesAria": "{amount} estimated lost to gambling worldwide today",
    "updatedJustNow": "Just now",
    "updatedToday": "Today",
    "updatedYesterday": "Yesterday",
    "updatedDaysAgo_one": "{n} day ago",
    "updatedDaysAgo_few": "{n} days ago",
    "updatedDaysAgo_many": "{n} days ago",
    "updatedDaysAgo_other": "{n} days ago",
    "addedLabel": "{count} addresses added in the last 7 days",
    "windowsUnavailable": "This Windows download is unavailable right now.",
    "levelLightBadge": "Light",
    "levelLightHeading": "Filter only",
    "levelLightSummary": "A quick gambling filter you can turn off or uninstall anytime. No account removal or pairing, available via Google Play closed testing, direct APK and Windows.",
    "levelLightCta": "Join Google Play closed testing",
    "levelLightSecondary": "Or download Android APK directly",
    "levelLightNote": "Quick local VPN setup via Google Play closed test, Android APK and Windows 10/11. Apple coming soon.",
    "levelStandardBadge": "Standard",
    "levelStandardHeading": "PIN or 7-day wait",
    "levelStandardSummary": "Adds a 7-day wait or trusted-person PIN and optional email alerts while keeping quick setup and your Windows admin rights.",
    "levelStandardCta": "Join Google Play closed testing",
    "levelStandardSecondary": "Or download Android APK directly",
    "levelStandardNote": "Quick setup with 7-day wait or PIN via Google Play closed test, Android APK and Windows 10/11. Apple coming soon.",
    "levelStrictBadge": "Strict",
    "levelStrictHeading": "Full device lock",
    "levelStrictSummary": "Our full lock: Android device-owner mode or a Windows standard account so KeepTomorrow cannot be stopped or uninstalled on impulse.",
    "levelStrictCta": "Download Strict for Android",
    "levelStrictSecondary": "Read Strict setup guide",
    "levelStrictNote": "Device-owner lock on Android (APK) and Windows 10/11 installer.",
    "feedbackFab": "Feedback",
    "feedbackTitle": "Send feedback",
    "feedbackClose": "Close feedback dialog",
    "feedbackIntro": "Share a request, report a bug, or tell us how KeepTomorrow could work better.",
    "feedbackTopic": "Topic",
    "feedbackOptGeneral": "General feedback",
    "feedbackOptFeature": "Feature request",
    "feedbackOptBug": "Bug report",
    "feedbackOptSite": "Missing or wrongly blocked site",
    "feedbackMessage": "Message",
    "feedbackMessagePlaceholder": "Write your feedback or request...",
    "feedbackEmail": "Email for a reply (optional)",
    "feedbackEmailPlaceholder": "Leave blank to stay anonymous",
    "feedbackCancel": "Cancel",
    "feedbackSend": "Send",
    "feedbackTooShort": "Please write at least a short sentence.",
    "feedbackSending": "Sending...",
    "feedbackSent": "Thank you. Your message has been sent.",
    "feedbackError": "Could not send right now. Try again later.",
    "supportCoverage": "Contributions received so far: {raised} (monthly target: €{target}/mo)",
    "supportEmpty": "No contributions recorded yet. You can be the first supporter.",
    "supportAnonymous": "Anonymous",
    "supportUnavailable": "Supporter list is temporarily unavailable.",
    "trustedOffline": "Couldn’t reach KeepTomorrow. Check your connection and try again.",
    "trustedRateLimit": "Too many tries. Please wait a minute and try again.",
    "trustedServerError": "Something went wrong on our side. Please try again in a few minutes.",
}


def load_config() -> dict:
    return json.loads(LOCALES_FILE.read_text(encoding="utf-8"))


def page_route(filename: str) -> str:
    return "/" if filename == "index.html" else "/" + filename.removesuffix(".html")


def localized_url(site_url: str, prefix: str, filename: str) -> str:
    route = page_route(filename)
    if not prefix:
        return site_url + route
    return site_url + prefix + ("/" if route == "/" else route)


def localized_href(href: str, prefix: str, localized_routes: set[str]) -> str:
    if not prefix or not href.startswith("/") or href.startswith("//"):
        return href
    path, sep, frag = href.partition("#")
    norm = "/" if path in ("", "/") else path.rstrip("/")
    if norm not in localized_routes:
        return href
    target = prefix + ("/" if norm == "/" else norm)
    return f"{target}{sep}{frag}" if sep else target


def rewrite_hrefs(fragment: str, prefix: str, localized_routes: set[str]) -> str:
    if not prefix:
        return fragment

    def repl(match: re.Match) -> str:
        quote, val = match.group(1), match.group(2)
        return f'href={quote}{localized_href(val, prefix, localized_routes)}{quote}'

    return re.sub(r'href=(["\'])([^"\']+)\1', repl, fragment)


def line_offsets(text: str) -> list[int]:
    offs = [0]
    for line in text.splitlines(keepends=True):
        offs.append(offs[-1] + len(line))
    return offs


def pos_to_idx(offs: list[int], pos: tuple[int, int]) -> int:
    line, col = pos
    return offs[line - 1] + col


def strip_injected(text: str) -> str:
    text = HREFLANG_RE.sub("", text)
    text = I18N_SCRIPT_RE.sub("", text)
    text = LANG_SWITCH_RE.sub("", text)
    text = FOOTER_LANGS_RE.sub("", text)
    return text


def normalize_ws(value: str) -> str:
    return " ".join(value.split())


class SpanFinder(HTMLParser):
    """Finds exact character spans of translatable inner HTML, meta attributes, and JSON-LD blocks."""

    def __init__(self, text: str):
        super().__init__(convert_charrefs=False)
        self.text = text
        self.offs = line_offsets(text)
        self.stack: list[dict] = []
        self.block_depth = 0
        self.in_head = False
        self.in_main_or_chrome = False
        self.spans: list[dict] = []

    def _idx(self) -> int:
        return pos_to_idx(self.offs, self.getpos())

    def _tag_end(self, start: int) -> int:
        # Find closing '>' respecting quoted attribute values.
        quote = None
        i = start
        n = len(self.text)
        while i < n:
            ch = self.text[i]
            if quote:
                if ch == quote:
                    quote = None
            else:
                if ch in ('"', "'"):
                    quote = ch
                elif ch == ">":
                    return i + 1
            i += 1
        return n

    def _add_attr_span(self, tag_start: int, tag_end: int, attr_name: str, raw_val: str | None) -> None:
        if raw_val is None or not raw_val.strip():
            return
        segment = self.text[tag_start:tag_end]
        m = re.search(rf'\b{re.escape(attr_name)}\s*=\s*(["\'])(.*?)\1', segment, re.S)
        if not m:
            return
        val_start = tag_start + m.start(2)
        val_end = tag_start + m.end(2)
        decoded = html.unescape(m.group(2))
        if decoded.strip() in ("", "KeepTomorrow"):
            return
        self.spans.append({"kind": "attr", "start": val_start, "end": val_end, "source": decoded, "quote": m.group(1)})

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        start = self._idx()
        end = self._tag_end(start)
        a = dict(attrs)
        classes = set((a.get("class") or "").split())
        elem_id = a.get("id") or ""

        if tag == "head":
            self.in_head = True
        elif tag == "body":
            self.in_main_or_chrome = True

        # Head metadata translations.
        if self.in_head:
            if tag == "meta":
                if a.get("name") == "description" or a.get("property") in ("og:title", "og:description"):
                    self._add_attr_span(start, end, "content", a.get("content"))
            elif tag == "title":
                self.stack.append({"tag": tag, "start": start, "inner_start": end, "capture": "title"})
                return
            elif tag == "script" and a.get("type") == "application/ld+json":
                self.stack.append({"tag": tag, "start": start, "inner_start": end, "capture": "ldjson"})
                return
            if tag not in VOID:
                self.stack.append({"tag": tag, "start": start, "inner_start": end, "capture": None})
            return

        # Body attributes (aria-label, title) on elements outside already-captured blocks,
        # OR on elements inside blocks only if not captured as inner HTML.
        if self.block_depth == 0:
            if "aria-label" in a:
                self._add_attr_span(start, end, "aria-label", a.get("aria-label"))
            if "title" in a:
                self._add_attr_span(start, end, "title", a.get("title"))

        # Check if a parent <div> has leading inline text before a <details class="why">.
        if tag == "details" and "why" in classes and self.stack and self.stack[-1]["tag"] == "div":
            parent = self.stack[-1]
            if parent.get("div_lead_start") is not None and not parent.get("div_lead_done"):
                lead_raw = self.text[parent["div_lead_start"]:start]
                lead_stripped = lead_raw.strip()
                if lead_stripped:
                    l_off = lead_raw.index(lead_stripped)
                    self.spans.append({
                        "kind": "html",
                        "start": parent["div_lead_start"] + l_off,
                        "end": parent["div_lead_start"] + l_off + len(lead_stripped),
                        "source": lead_stripped,
                    })
                parent["div_lead_done"] = True

        if tag in VOID:
            return

        parent_tag = self.stack[-1]["tag"] if self.stack else None
        parent_classes = self.stack[-1].get("classes", set()) if self.stack else set()

        skip = elem_id in SKIP_IDS or bool(classes & SKIP_CLASSES)
        capture = None
        if self.block_depth == 0 and not skip:
            if tag in BLOCK_TAGS:
                capture = "block"
            elif tag == "a" and "name" not in classes and (
                parent_tag in ("nav", "body", "span")
                or bool(parent_classes & {"cta", "levels-action-buttons", "play-steps"})
            ):
                capture = "block"
            elif tag == "span" and (
                "ends" in parent_classes
                or "coverage-head" in parent_classes
                or "consent" in parent_classes
                or elem_id == "stat-updated"
            ):
                capture = "block"

        if capture == "block":
            self.block_depth += 1

        node = {
            "tag": tag,
            "start": start,
            "inner_start": end,
            "capture": capture,
            "classes": classes,
            "id": elem_id,
            "has_nested_block": False,
        }
        if tag == "div" and self.block_depth == 0:
            node["div_lead_start"] = end
            node["div_lead_done"] = False
        if self.stack and capture == "block":
            for ancestor in self.stack:
                if ancestor.get("capture") == "block":
                    ancestor["has_nested_block"] = True
        self.stack.append(node)

    def handle_startendtag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        if tag in VOID or tag in SVG_SELF:
            return
        self.handle_starttag(tag, attrs)
        self.handle_endtag(tag)

    def handle_endtag(self, tag: str) -> None:
        if tag in VOID:
            return
        end_start = self._idx()
        if tag == "head":
            self.in_head = False
        if not self.stack:
            return
        # Pop matching tag.
        idx = len(self.stack) - 1
        while idx >= 0 and self.stack[idx]["tag"] != tag:
            idx -= 1
        if idx < 0:
            return
        node = self.stack.pop(idx)

        cap = node.get("capture")
        if cap == "title":
            raw = self.text[node["inner_start"]:end_start]
            if raw.strip():
                self.spans.append({"kind": "title", "start": node["inner_start"], "end": end_start, "source": html.unescape(raw)})
        elif cap == "ldjson":
            raw = self.text[node["inner_start"]:end_start]
            self.spans.append({"kind": "ldjson", "start": node["inner_start"], "end": end_start, "source": raw})
        elif cap == "block":
            self.block_depth = max(0, self.block_depth - 1)
            raw = self.text[node["inner_start"]:end_start]
            stripped = raw.strip()
            if not stripped:
                return
            # Skip purely symbolic/numeric cells like "~$17,000/s" when we still want aria-label translated,
            # or wait: "~$17,000/s" is fine to translate ("~$17.000/s" or keep); let's skip purely empty or digits+symbols only if no letters.
            if not re.search(r"[A-Za-z]", re.sub(r"<[^>]+>", "", stripped)):
                return
            # Skip <th ...><button class="plan-pick">...</button></th> wrapper -> instead parse inside?
            # Actually translating the inner HTML of that <th> preserves button attrs cleanly OR let's check:
            # Better: if inner starts with <button class="plan-pick", extract its inner <span>s cleanly?
            # Even simpler: the 3 plan-pick <th> cells contain 3 short spans (plan-name, plan-price, plan-tag);
            # let's keep each span cleanly translatable by NOT capturing <th> if it contains <button>!
            l_off = raw.index(stripped)
            self.spans.append({
                "kind": "html",
                "start": node["inner_start"] + l_off,
                "end": node["inner_start"] + l_off + len(stripped),
                "source": stripped,
            })


def refine_spans(text: str, raw_spans: list[dict]) -> list[dict]:
    """Splits <th ...><button class='plan-pick'><span>...</span></button></th> into its clean <span> leaves."""
    out = []
    for sp in raw_spans:
        if sp["kind"] == "html" and 'class="plan-pick"' in sp["source"]:
            # Extract each <span class="plan-...">TEXT</span> individually so translators never see button markup.
            for m in re.finditer(r'(<span class="plan-[^"]+">)([^<]+)(</span>)', sp["source"]):
                s = sp["start"] + m.start(2)
                e = sp["start"] + m.end(2)
                out.append({"kind": "html", "start": s, "end": e, "source": m.group(2)})
            continue
        if sp["kind"] == "html" and 'class="cost-name"' in sp["source"]:
            # In support.html cost legend <li>, extract only <span class="cost-name">...</span> and <span class="cost-val">...</span>
            for m in re.finditer(r'(<span class="cost-(?:name|val)"[^>]*>)(.*?)(</span>)', sp["source"], re.S):
                s = sp["start"] + m.start(2)
                e = sp["start"] + m.end(2)
                out.append({"kind": "html", "start": s, "end": e, "source": m.group(2)})
            continue
        if sp["kind"] == "html" and 'id="stat-updated"' in sp["source"]:
            # In index.html <dd class="stat-value stat-updated"><span id="stat-updated">3 Dec 2026</span><span id="stat-added" title="..."></span></dd>
            for m in re.finditer(r'(<span id="stat-updated">)([^<]+)(</span>)', sp["source"]):
                out.append({"kind": "html", "start": sp["start"] + m.start(2), "end": sp["start"] + m.end(2), "source": m.group(2)})
            for m in re.finditer(r'title="([^"]+)"', sp["source"]):
                out.append({"kind": "attr", "start": sp["start"] + m.start(1), "end": sp["start"] + m.end(1), "source": html.unescape(m.group(1)), "quote": '"'})
            continue
        if sp["kind"] == "html" and 'id="when"' in sp["source"]:
            # Keep <span id="when">...</span> and trailing sentence cleanly intact as one unit (translators can reorder cleanly).
            out.append(sp)
            continue
        if sp["kind"] == "html" and 'class="live-dot"' in sp["source"]:
            m = re.match(r'^(<span class="live-dot"[^>]*></span>)(.+)$', sp["source"], re.S)
            if m:
                out.append({"kind": "html", "start": sp["start"] + m.start(2), "end": sp["end"], "source": m.group(2)})
                continue
        if sp["kind"] == "html" and '<span class="levels-badge"' in sp["source"]:
            # Translate the two spans inside <p class="levels-action-title"> individually.
            for m in re.finditer(r'(<span [^>]*>)([^<]+)(</span>)', sp["source"]):
                out.append({"kind": "html", "start": sp["start"] + m.start(2), "end": sp["start"] + m.end(2), "source": m.group(2)})
            continue
        out.append(sp)
    return out


def walk_ldjson(obj, collect: list[str] | None = None, translate=None, site_url: str = "", prefix: str = "", localized_routes: set[str] | None = None):
    if isinstance(obj, dict):
        out = {}
        for k, v in obj.items():
            if k in LD_TRANSLATE_KEYS and isinstance(v, str) and v not in LD_KEEP_VALUES:
                if collect is not None:
                    collect.append(v)
                out[k] = translate(v) if translate else v
            elif k in LD_URL_KEYS and isinstance(v, str) and translate and prefix and v.startswith(site_url):
                rel = v[len(site_url):] or "/"
                new_rel = localized_href(rel, prefix, localized_routes or set())
                out[k] = site_url + new_rel
            else:
                out[k] = walk_ldjson(v, collect, translate, site_url, prefix, localized_routes)
        return out
    if isinstance(obj, list):
        return [walk_ldjson(item, collect, translate, site_url, prefix, localized_routes) for item in obj]
    return obj


def extract_page(filename: str) -> tuple[str, list[dict], list[str]]:
    raw = strip_injected((SITE / filename).read_text(encoding="utf-8"))
    finder = SpanFinder(raw)
    finder.feed(raw)
    finder.close()
    spans = refine_spans(raw, finder.spans)
    strings: list[str] = []
    for sp in spans:
        if sp["kind"] == "ldjson":
            data = json.loads(sp["source"])
            walk_ldjson(data, collect=strings)
        else:
            strings.append(sp["source"])
    return raw, spans, strings


def build_hreflang_block(cfg: dict, filename: str) -> str:
    site_url = cfg["siteUrl"]
    lines = ["<!-- i18n:hreflang -->"]
    for loc in cfg["locales"]:
        href = localized_url(site_url, loc["prefix"], filename)
        lines.append(f'<link rel="alternate" hreflang="{loc["code"]}" href="{href}">')
    default_url = localized_url(site_url, "", filename)
    lines.append(f'<link rel="alternate" hreflang="x-default" href="{default_url}">')
    lines.append("<!-- /i18n:hreflang -->")
    return "\n".join(lines)


def build_lang_switcher(cfg: dict, current: dict, filename: str, ui: dict) -> str:
    route = page_route(filename)
    lang_label = ui.get("langLabel", "Language")
    search_ph = ui.get("langSearchPlaceholder", "Search language...")
    search_empty = ui.get("langSearchEmpty", "No matching language")
    items = []
    for loc in cfg["locales"]:
        href = (loc["prefix"] + ("/" if route == "/" else route)) if loc["prefix"] else route
        cur = ' aria-current="page"' if loc["code"] == current["code"] else ""
        flag = loc.get("flag", loc["code"])
        search_terms = html.escape(loc.get("search", f'{loc["name"]} {loc["code"]}'), quote=True)
        items.append(
            f'            <a href="{href}" hreflang="{loc["code"]}" lang="{loc["code"]}" data-search="{search_terms}"{cur}>'
            f'<img class="flag" src="/flags/{flag}.svg" alt="" width="20" height="14">'
            f'<span class="lang-name">{html.escape(loc["name"])}</span>'
            f'<span class="lang-code">{loc["label"]}</span></a>'
        )
    menu = "\n".join(items)
    cur_flag = current.get("flag", current["code"])
    return (
        "      <!-- i18n:lang-switch -->\n"
        f'      <details class="lang-switch">\n'
        f'        <summary aria-label="{html.escape(lang_label, quote=True)}">'
        f'<img class="flag" src="/flags/{cur_flag}.svg" alt="" width="20" height="14">'
        f'<span>{current["label"]}</span></summary>\n'
        f'        <div class="lang-menu">\n'
        f'          <input type="search" class="lang-search" placeholder="{html.escape(search_ph, quote=True)}" '
        f'aria-label="{html.escape(search_ph, quote=True)}" autocomplete="off" spellcheck="false">\n'
        f'          <div class="lang-list">\n'
        f"{menu}\n"
        f'            <p class="lang-empty" hidden>{html.escape(search_empty)}</p>\n'
        f"          </div>\n"
        f"        </div>\n"
        f"      </details>\n"
        "      <!-- /i18n:lang-switch -->"
    )


def build_footer_langs(cfg: dict, current: dict, filename: str, ui: dict) -> str:
    route = page_route(filename)
    lang_label = ui.get("langLabel", "Language")
    links = []
    for loc in cfg["locales"]:
        href = (loc["prefix"] + ("/" if route == "/" else route)) if loc["prefix"] else route
        cur = ' aria-current="page"' if loc["code"] == current["code"] else ""
        flag = loc.get("flag", loc["code"])
        links.append(
            f'      <a href="{href}" hreflang="{loc["code"]}" lang="{loc["code"]}"{cur}>'
            f'<img class="flag" src="/flags/{flag}.svg" alt="" width="20" height="14">'
            f'{html.escape(loc["name"])}</a>'
        )
    return (
        "    <!-- i18n:footer-langs -->\n"
        f'    <nav class="footer-langs" aria-label="{html.escape(lang_label, quote=True)}">\n'
        + "\n".join(links)
        + "\n    </nav>\n"
        "    <!-- /i18n:footer-langs -->"
    )


def inject_chrome(text: str, cfg: dict, loc: dict, filename: str, ui: dict, include_hreflang: bool = True) -> str:
    # 1. Inject hreflang links right after canonical link (skipped for noindex action pages).
    if include_hreflang:
        hreflang = build_hreflang_block(cfg, filename)
        text, count = re.subn(
            r'(<link rel="canonical" href="[^"]+">)',
            lambda m: m.group(1) + "\n" + hreflang,
            text,
            count=1,
        )
        if count != 1:
            raise RuntimeError(f"{filename}: missing canonical link")

    # 2. Inject /i18n.js before the first defer script (or before </head>).
    script_tag = '<script src="/i18n.js" defer></script>'
    if '<script src="/' in text:
        text = re.sub(r'(<script src="/[^"]+" defer></script>)', script_tag + "\n" + r"\1", text, count=1)
    else:
        text = text.replace("</head>", script_tag + "\n</head>", 1)

    # 3. Inject header language switcher at end of Main nav (or inside .wrap.bar on action pages without a nav).
    switcher = build_lang_switcher(cfg, loc, filename, ui)
    text, count = re.subn(
        r'(<nav aria-label="[^"]+">.*?)(\n[ \t]*</nav>\n[ \t]*</div>\n[ \t]*</header>)',
        lambda m: m.group(1) + "\n" + switcher + m.group(2),
        text,
        count=1,
        flags=re.S,
    )
    if count != 1:
        # Homepage has <div class="bar"><nav ...>...</nav></div> followed by SVG wordmark.
        text, count = re.subn(
            r'(<div class="bar">\s*<nav aria-label="[^"]+">.*?)(\n[ \t]*</nav>\n[ \t]*</div>)',
            lambda m: m.group(1) + "\n" + switcher + m.group(2),
            text,
            count=1,
            flags=re.S,
        )
    if count != 1:
        # Action pages (confirm.html, stop.html) have <div class="wrap bar"> without a header <nav>.
        text, count = re.subn(
            r'(<div class="wrap bar">.*?)(\n[ \t]*</div>\n[ \t]*</header>)',
            lambda m: m.group(1) + "\n" + switcher + m.group(2),
            text,
            count=1,
            flags=re.S,
        )
    if count != 1:
        raise RuntimeError(f"{filename}: could not place header language switcher")

    # 4. Inject footer language strip before closing </div></footer>.
    footer_langs = build_footer_langs(cfg, loc, filename, ui)
    text, count = re.subn(
        r'(<footer>\s*<div class="wrap">.*?)(\n[ \t]*</div>\n</footer>)',
        lambda m: m.group(1) + "\n" + footer_langs + m.group(2),
        text,
        count=1,
        flags=re.S,
    )
    if count != 1:
        raise RuntimeError(f"{filename}: could not place footer language links")

    return text


def render_locale_page(
    cfg: dict,
    loc: dict,
    filename: str,
    catalog: dict,
    localized_routes: set[str],
    include_hreflang: bool = True,
) -> str:
    raw, spans, _ = extract_page(filename)
    code = loc["code"]
    prefix = loc["prefix"]
    site_url = cfg["siteUrl"]
    strings_map: dict[str, str] = catalog["strings"]
    ui = catalog["ui"]

    if code == cfg["default"]:
        return inject_chrome(raw, cfg, loc, filename, ui, include_hreflang=include_hreflang)

    def tr(src: str) -> str:
        val = strings_map.get(src)
        if val is None or not val.strip():
            raise KeyError(f"[{code}] missing translation for: {src!r}")
        return val

    # Apply span replacements from end to start so indices stay valid.
    ordered = sorted(spans, key=lambda s: s["start"], reverse=True)
    out = raw
    for sp in ordered:
        kind = sp["kind"]
        if kind == "title":
            rep = html.escape(tr(sp["source"]), quote=False)
        elif kind == "attr":
            rep = html.escape(tr(sp["source"]), quote=True)
            if sp.get("quote") == "'":
                rep = rep.replace("&#x27;", "'")
        elif kind == "ldjson":
            data = json.loads(sp["source"])
            localized = walk_ldjson(data, translate=tr, site_url=site_url, prefix=prefix, localized_routes=localized_routes)
            rep = "\n" + json.dumps(localized, ensure_ascii=False, indent=2) + "\n"
        elif kind == "html":
            rep = rewrite_hrefs(tr(sp["source"]), prefix, localized_routes)
        else:
            continue
        out = out[:sp["start"]] + rep + out[sp["end"]:]

    # Update <html lang="...">, canonical URL, og:url, and any remaining non-span internal links (like header logo).
    out = re.sub(r'<html lang="[^"]+">', f'<html lang="{code}">', out, count=1)
    canon = localized_url(site_url, prefix, filename)
    out = re.sub(r'<link rel="canonical" href="[^"]+">', f'<link rel="canonical" href="{canon}">', out, count=1)
    out = re.sub(r'<meta property="og:url" content="[^"]+">', f'<meta property="og:url" content="{canon}">', out, count=1)
    out = rewrite_hrefs(out, prefix, localized_routes)
    out = inject_chrome(out, cfg, loc, filename, ui, include_hreflang=include_hreflang)
    return out


def build_i18n_js(cfg: dict, catalogs: dict[str, dict]) -> str:
    payload = {}
    for loc in cfg["locales"]:
        code = loc["code"]
        payload[code] = {
            "prefix": loc["prefix"],
            "intl": loc["intl"],
            "numIntl": loc["numIntl"],
            "ui": catalogs[code]["ui"],
        }
    data_json = json.dumps(payload, ensure_ascii=False, indent=2)
    return (
        "// Generated by scripts/build-site.py from website/i18n/*.json. Do not edit by hand.\n"
        "(() => {\n"
        f"  const LOCALES = {data_json};\n"
        "  const lang = (document.documentElement.lang || 'en').toLowerCase().split('-')[0];\n"
        "  const current = LOCALES[lang] || LOCALES.en;\n"
        "  const fallback = LOCALES.en;\n"
        "  let pluralRules;\n"
        "  try { pluralRules = new Intl.PluralRules(current.intl); } catch { pluralRules = null; }\n"
        "\n"
        "  function format(template, vars) {\n"
        "    if (!vars) return template;\n"
        "    return template.replace(/\\{(\\w+)\\}/g, (_, k) => (k in vars ? String(vars[k]) : `{${k}}`));\n"
        "  }\n"
        "\n"
        "  window.KT_I18N = {\n"
        "    lang,\n"
        "    prefix: current.prefix,\n"
        "    intl: current.intl,\n"
        "    numIntl: current.numIntl,\n"
        "    t(key, vars) {\n"
        "      const raw = (current.ui && key in current.ui) ? current.ui[key] : (fallback.ui[key] ?? key);\n"
        "      return format(raw, vars);\n"
        "    },\n"
        "    plural(baseKey, count, vars) {\n"
        "      const cat = pluralRules ? pluralRules.select(count) : (count === 1 ? 'one' : 'other');\n"
        "      const key = `${baseKey}_${cat}`;\n"
        "      const fallbackKey = `${baseKey}_other`;\n"
        "      const raw = (current.ui && key in current.ui) ? current.ui[key]\n"
        "        : (current.ui && fallbackKey in current.ui) ? current.ui[fallbackKey]\n"
        "        : (fallback.ui[key] ?? fallback.ui[fallbackKey] ?? baseKey);\n"
        "      return format(raw, { n: count, ...vars });\n"
        "    },\n"
        "    href(path) {\n"
        "      if (!current.prefix || !path.startsWith('/')) return path;\n"
        "      if (path === '/') return `${current.prefix}/`;\n"
        "      return `${current.prefix}${path}`;\n"
        "    },\n"
        "  };\n"
        "\n"
        "  // Searchable header language dropdown: filter, keyboard support, outside click.\n"
        "  function fold(s) {\n"
        "    return (s || '').toLowerCase().normalize('NFD').replace(/[\\u0300-\\u036f]/g, '');\n"
        "  }\n"
        "  for (const sw of document.querySelectorAll('details.lang-switch')) {\n"
        "    const input = sw.querySelector('.lang-search');\n"
        "    const links = Array.from(sw.querySelectorAll('.lang-list a'));\n"
        "    const empty = sw.querySelector('.lang-empty');\n"
        "    const applyFilter = () => {\n"
        "      if (!input) return;\n"
        "      const q = fold(input.value.trim());\n"
        "      let shown = 0;\n"
        "      for (const link of links) {\n"
        "        const hay = fold(`${link.dataset.search || ''} ${link.textContent || ''}`);\n"
        "        const hit = !q || hay.includes(q);\n"
        "        link.hidden = !hit;\n"
        "        if (hit) shown++;\n"
        "      }\n"
        "      if (empty) empty.hidden = shown > 0;\n"
        "    };\n"
        "    sw.addEventListener('toggle', () => {\n"
        "      if (sw.open) {\n"
        "        sw.classList.toggle('lang-align-left', sw.getBoundingClientRect().right < 284);\n"
        "        if (input) {\n"
        "          input.value = '';\n"
        "          applyFilter();\n"
        "          requestAnimationFrame(() => input.focus());\n"
        "        }\n"
        "      }\n"
        "    });\n"
        "    if (input) {\n"
        "      input.addEventListener('input', applyFilter);\n"
        "      input.addEventListener('keydown', (event) => {\n"
        "        if (event.key === 'Enter') {\n"
        "          const first = links.find((a) => !a.hidden);\n"
        "          if (first) {\n"
        "            event.preventDefault();\n"
        "            location.href = first.href;\n"
        "          }\n"
        "        } else if (event.key === 'Escape' && input.value) {\n"
        "          event.stopPropagation();\n"
        "          input.value = '';\n"
        "          applyFilter();\n"
        "        }\n"
        "      });\n"
        "    }\n"
        "  }\n"
        "  document.addEventListener('click', (event) => {\n"
        "    for (const el of document.querySelectorAll('details.lang-switch[open]')) {\n"
        "      if (!el.contains(event.target)) el.open = false;\n"
        "    }\n"
        "  });\n"
        "  document.addEventListener('keydown', (event) => {\n"
        "    if (event.key !== 'Escape') return;\n"
        "    for (const el of document.querySelectorAll('details.lang-switch[open]')) {\n"
        "      el.open = false;\n"
        "      const summary = el.querySelector('summary');\n"
        "      if (summary) summary.focus();\n"
        "    }\n"
        "  });\n"
        "})();\n"
    )


def build_sitemap(cfg: dict) -> str:
    # Preserve existing lastmod/changefreq/priority per English URL from current sitemap.xml.
    existing = (SITE / "sitemap.xml").read_text(encoding="utf-8")
    meta: dict[str, tuple[str, str, str]] = {}
    for m in re.finditer(
        r"<url>\s*<loc>([^<]+)</loc>\s*<lastmod>([^<]+)</lastmod>\s*<changefreq>([^<]+)</changefreq>\s*<priority>([^<]+)</priority>",
        existing,
    ):
        meta[m.group(1)] = (m.group(2), m.group(3), m.group(4))

    site_url = cfg["siteUrl"]
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">',
    ]
    for filename in cfg["pages"]:
        en_url = localized_url(site_url, "", filename)
        lastmod, changefreq, priority = meta.get(en_url, ("2026-12-25", "monthly", "0.8"))
        alternates = [
            f'    <xhtml:link rel="alternate" hreflang="{loc["code"]}" href="{localized_url(site_url, loc["prefix"], filename)}"/>'
            for loc in cfg["locales"]
        ]
        alternates.append(f'    <xhtml:link rel="alternate" hreflang="x-default" href="{en_url}"/>')
        for loc in cfg["locales"]:
            loc_url = localized_url(site_url, loc["prefix"], filename)
            lines.append("  <url>")
            lines.append(f"    <loc>{loc_url}</loc>")
            lines.append(f"    <lastmod>{lastmod}</lastmod>")
            lines.append(f"    <changefreq>{changefreq}</changefreq>")
            lines.append(f"    <priority>{priority}</priority>")
            lines.extend(alternates)
            lines.append("  </url>")
    lines.append("</urlset>\n")
    return "\n".join(lines)


def write_or_check(path: Path, content: str, check: bool, stale: list[str]) -> None:
    if "\r\n" in content:
        content = content.replace("\r\n", "\n")
    if check:
        if not path.exists() or path.read_text(encoding="utf-8") != content:
            stale.append(str(path.relative_to(ROOT)))
    else:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content.encode("utf-8"))


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--extract", action="store_true", help="Extract website/i18n/en.json from English HTML")
    parser.add_argument("--check", action="store_true", help="Check that catalogs and generated files are up to date")
    args = parser.parse_args()

    cfg = load_config()
    action_pages = cfg.get("actionPages", [])
    all_pages = list(cfg["pages"]) + list(action_pages)
    localized_routes = {page_route(f) for f in all_pages}

    # Extract English strings in deterministic page order.
    en_strings: dict[str, str] = {}
    for filename in all_pages:
        _, _, page_strings = extract_page(filename)
        for s in page_strings:
            en_strings.setdefault(s, s)

    en_catalog = {"ui": DEFAULT_UI, "strings": en_strings}
    en_json = json.dumps(en_catalog, ensure_ascii=False, indent=2) + "\n"

    if args.extract:
        (I18N_DIR / "en.json").write_bytes(en_json.encode("utf-8"))
        print(f"Extracted {len(DEFAULT_UI)} UI keys and {len(en_strings)} page strings to website/i18n/en.json")
        return 0

    stale: list[str] = []
    errors: list[str] = []
    write_or_check(I18N_DIR / "en.json", en_json, args.check, stale)

    catalogs: dict[str, dict] = {"en": en_catalog}
    for loc in cfg["locales"]:
        code = loc["code"]
        if code == "en":
            continue
        cat_path = I18N_DIR / f"{code}.json"
        if not cat_path.exists():
            errors.append(f"Missing catalog: {cat_path.relative_to(ROOT)}")
            continue
        cat = json.loads(cat_path.read_text(encoding="utf-8"))
        missing_ui = [k for k in DEFAULT_UI if not str(cat.get("ui", {}).get(k, "")).strip()]
        missing_str = [k for k in en_strings if not str(cat.get("strings", {}).get(k, "")).strip()]
        extra_str = [k for k in cat.get("strings", {}) if k not in en_strings]
        if missing_ui:
            errors.append(f"[{code}] {len(missing_ui)} missing UI keys (first: {missing_ui[:3]})")
        if missing_str:
            errors.append(f"[{code}] {len(missing_str)} missing page strings (first: {missing_str[:3]})")
        if extra_str:
            errors.append(f"[{code}] {len(extra_str)} stale page strings (first: {extra_str[:3]})")
        catalogs[code] = cat

    if errors:
        print("\n".join(errors), file=sys.stderr)
        return 1

    # Generate i18n.js
    write_or_check(SITE / "i18n.js", build_i18n_js(cfg, catalogs), args.check, stale)

    # Generate/update HTML pages for every locale.
    for loc in cfg["locales"]:
        code = loc["code"]
        out_dir = SITE if code == cfg["default"] else SITE / code
        for filename in cfg["pages"]:
            rendered = render_locale_page(cfg, loc, filename, catalogs[code], localized_routes, include_hreflang=True)
            write_or_check(out_dir / filename, rendered, args.check, stale)
        for filename in action_pages:
            rendered = render_locale_page(cfg, loc, filename, catalogs[code], localized_routes, include_hreflang=False)
            write_or_check(out_dir / filename, rendered, args.check, stale)

    # Generate multilingual sitemap.xml (public SEO pages only, never noindex action pages).
    write_or_check(SITE / "sitemap.xml", build_sitemap(cfg), args.check, stale)

    if args.check:
        if stale:
            print("Out-of-date generated website i18n files (run python3 scripts/build-site.py):", file=sys.stderr)
            for item in stale:
                print(f"  - {item}", file=sys.stderr)
            return 1
        print(f"i18n build check passed ({len(cfg['locales'])} locales x {len(all_pages)} pages)")
        return 0

    print(f"Built {len(cfg['locales'])} locales x {len(all_pages)} pages + website/i18n.js + website/sitemap.xml")
    return 0


if __name__ == "__main__":
    sys.exit(main())
