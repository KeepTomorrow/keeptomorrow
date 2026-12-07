"""Serves website/ locally and checks every page: links, assets, well-formed HTML, wording and the consent text.

Usage: python scripts/check-site.py
"""
import json
import re
import sys
import threading
import urllib.error
import urllib.request
from functools import partial
from html.parser import HTMLParser
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urljoin, urlparse

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "website"
SERVER = ROOT / "server" / "src" / "trusted.ts"


class Quiet(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


httpd = ThreadingHTTPServer(("127.0.0.1", 0), partial(Quiet, directory=str(SITE)))
threading.Thread(target=httpd.serve_forever, daemon=True).start()
BASE = f"http://127.0.0.1:{httpd.server_port}/"
VOID = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"}
SVG_SELF_CLOSING_OK = {"path", "circle", "rect", "line", "polyline", "polygon", "use", "stop", "ellipse"}
EXPECTED_MISSING = {"/download", "/download/windows", "/download/phone-setup"}  # Served by the Worker.
FORBIDDEN = re.compile(r"\b(treatment|therapy|therapeutic|relapse prevention|cure|guarantee[sd]? (it|that))\b", re.I)

problems = []


class Page(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.stack, self.ids, self.links, self.h1 = [], [], [], 0
        self.title = self.lang = None
        self.in_title = False
        self.inline = []
        self.ldjson = None
        self.cur_label = self.consent = None

    def handle_starttag(self, tag, attrs):
        names = [a for a, _ in attrs]
        if len(names) != len(set(names)):
            problems.append(f"{self.url}: duplicate attribute on <{tag}>")
        a = dict(attrs)
        if tag == "html":
            self.lang = a.get("lang")
        if tag == "h1":
            self.h1 += 1
        if tag == "title":
            self.in_title = True
        if "id" in a:
            self.ids.append(a["id"])
        if "style" in a or tag == "style":
            self.inline.append(f"style on <{tag}>")
        if any(n.startswith("on") for n in names):
            self.inline.append(f"handler on <{tag}>")
        if tag == "script" and "src" not in a:
            if a.get("type") == "application/ld+json":
                self.ldjson = []
            else:
                self.inline.append("inline script")
        for attr in ("href", "src"):
            if a.get(attr):
                self.links.append(a[attr])
        if tag == "label" and "consent" in (a.get("class") or ""):
            self.cur_label = []
        if tag not in VOID:
            self.stack.append((tag, self.getpos()))

    def handle_startendtag(self, tag, attrs):
        if tag not in VOID and tag not in SVG_SELF_CLOSING_OK:
            problems.append(f"{self.url}: self-closing <{tag}/> at {self.getpos()}")
        self.handle_starttag(tag, attrs)
        if tag not in VOID:
            self.handle_endtag(tag)

    def handle_endtag(self, tag):
        if tag == "title":
            self.in_title = False
        if tag == "script" and self.ldjson is not None:
            try:
                json.loads("".join(self.ldjson))
            except json.JSONDecodeError as e:
                problems.append(f"{self.url}: invalid JSON-LD ({e})")
            self.ldjson = None
        if tag == "label" and self.cur_label is not None:
            self.consent = " ".join("".join(self.cur_label).split())
            self.cur_label = None
        if tag in VOID:
            problems.append(f"{self.url}: end tag for void <{tag}>")
            return
        if not self.stack or self.stack[-1][0] != tag:
            problems.append(f"{self.url}: unbalanced </{tag}> at {self.getpos()}, open: {self.stack[-1:]}")
            for i in range(len(self.stack) - 1, -1, -1):
                if self.stack[i][0] == tag:
                    del self.stack[i:]
                    break
            return
        self.stack.pop()

    def handle_data(self, data):
        if self.in_title:
            self.title = (self.title or "") + data
        if self.ldjson is not None:
            self.ldjson.append(data)
        if self.cur_label is not None:
            self.cur_label.append(data)


def fetch(url):
    try:
        with urllib.request.urlopen(url) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, b""


def local(path):
    """Like Cloudflare's html_handling: /confirm serves confirm.html."""
    if path.endswith("/"):
        return path + "index.html"
    if "." not in path.rsplit("/", 1)[-1]:
        return path + ".html"
    return path


pages = sorted(p.name for p in SITE.glob("*.html"))
parsed, fragments, assets = {}, [], set()
for name in pages:
    raw = (SITE / name).read_bytes()
    if b"\r\n" in raw:
        problems.append(f"{name}: CRLF line endings")
    status, body = fetch(urljoin(BASE, name))
    if status != 200:
        problems.append(f"{name}: HTTP {status}")
        continue
    text = body.decode("utf-8")
    if not text.lower().startswith("<!doctype html>"):
        problems.append(f"{name}: no doctype")
    p = Page()
    p.url = name
    p.feed(text)
    p.close()
    if p.stack:
        problems.append(f"{name}: unclosed {p.stack}")
    if not p.lang or not (p.title or "").strip() or p.h1 != 1:
        problems.append(f"{name}: lang={p.lang} title={p.title!r} h1={p.h1}")
    if len(p.ids) != len(set(p.ids)):
        problems.append(f"{name}: duplicate ids")
    if p.inline:
        problems.append(f"{name}: {p.inline}")
    visible = re.sub(r"<[^>]+>", " ", text)
    if forbidden := FORBIDDEN.search(visible):
        problems.append(f"{name}: forbidden word {forbidden.group(0)!r}")
    if "\u2014" in text:
        problems.append(f"{name}: contains em dash")
    parsed[name] = p
    for link in p.links:
        u = urlparse(urljoin(BASE + name, link))
        if u.scheme in ("mailto", "tel"):
            continue
        if u.netloc != urlparse(BASE).netloc:
            if u.scheme != "https":
                problems.append(f"{name}: non-https external {link}")
            continue
        path = local(u.path)
        assets.add(u.path)
        if u.fragment:
            fragments.append((name, path.lstrip("/"), u.fragment))
        if u.path in EXPECTED_MISSING:
            continue
        st, _ = fetch(urljoin(BASE, path))
        if st != 200:
            problems.append(f"{name}: {link} -> HTTP {st}")

for src, target, frag in fragments:
    if target in parsed and frag not in parsed[target].ids:
        problems.append(f"{src}: #{frag} missing in {target}")

# The consent the trusted person ticks must be the text the server stores.
consent = re.search(r"CONSENT\s*=\s*((?:\s*\"[^\"]*\"\s*\+?)+);", SERVER.read_text(encoding="utf-8"))
stored = "".join(re.findall(r"\"([^\"]*)\"", consent.group(1)))
shown = parsed["confirm.html"].consent
if shown != stored:
    problems.append(f"confirm.html consent differs from server CONSENT:\n  shown:  {shown}\n  stored: {stored}")

print(f"pages: {len(parsed)}, internal paths: {len(assets)}, fragments: {len(fragments)}")
print("\n".join(problems) or "all checks passed")
sys.exit(1 if problems else 0)
