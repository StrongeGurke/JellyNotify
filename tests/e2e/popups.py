#!/usr/bin/env python3
"""Checks how the popups are laid out, in a real browser but without a Jellyfin server.

    python3 tests/e2e/popups.py [--out shots]

Every popup style is drawn with short and long content on screens from a small phone to a large monitor.
"""
import argparse
import json
import os
import re

from playwright.sync_api import sync_playwright

HERE = os.path.dirname(os.path.abspath(__file__))
WEB = os.path.join(HERE, "..", "..", "src", "Jellyfin.Plugin.JellyNotify", "Web")
CONTROLLER = os.path.join(HERE, "..", "..", "src", "Jellyfin.Plugin.JellyNotify", "Api", "UserController.cs")
ORIGIN = "http://jellynotify.test"

PAGE = """<!DOCTYPE html><html lang="%s"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<style>html, body { margin: 0; height: 100%%; background: #101010; color: #ddd; font-family: sans-serif; }
.skinHeader { display: flex; height: 48px; background: #181818; } .headerRight { margin-left: auto; }</style></head>
<body><div class="skinHeader"><div class="headerRight"><button class="headerUserButton">U</button></div></div>
<script>
window.sent = [];
window.fetch = function () { return new Promise(function () {}); };  // The server only answers when something changes.
window.answer = %s;
window.ApiClient = {
  accessToken: function () { return 'x'; }, getCurrentUserId: function () { return 'u'; }, serverId: function () { return 's'; },
  getUrl: function (path) { return '/' + path; },
  ajax: function (o) { if (o.type !== 'GET') { window.sent.push([o.type, o.url, o.data ? JSON.parse(o.data) : null]); } return Promise.resolve(o.type === 'GET' ? JSON.parse(JSON.stringify(window.answer)) : null); }
};
</script><script src="/JellyNotify/client.js"></script></body></html>"""

ART = '<svg xmlns="http://www.w3.org/2000/svg" width="%d" height="%d"><defs><linearGradient id="g" x2="1" y2="1"><stop stop-color="#1b2a4a"/><stop offset="1" stop-color="#e0823d"/></linearGradient></defs><rect width="100%%" height="100%%" fill="url(#g)"/></svg>'

LONG = "The Assassination of Jesse James by the Coward Robert Ford and Other Unreasonably Long Stories"
TEXT = "The server is down for maintenance on Sunday between 8 and 10 in the morning. " * 3
READY = "The movie you requested is ready to watch."


def note(title, text=READY, kind="available", item="abc", number=1):
    return {"id": "n%d" % number, "kind": kind, "title": title, "text": text, "mediaType": "movie", "itemId": item,
            "created": "2026-01-01T12:00:00Z", "read": False}


CONTENT = {
    "wish": [note("Sintel")],
    "long title": [note(LONG)],
    "several": [note(LONG, number=n) for n in range(1, 13)],
    "message": [note("Maintenance", "Back soon.", "message", None)],
    "long message": [note("B", number=2), note("Maintenance", TEXT, "message", None)],
    "declined": [note("Sintel", "Your request for this movie was declined.", "declined", None)],
}
SCREENS = [(320, 568), (390, 844), (600, 900), (601, 900), (768, 1024), (844, 390), (1280, 760), (1920, 1080)]
LAYOUTS = ["spotlight", "island", "toast", "banner", "sheet"]

# Records every scrollbar that appears at any moment, also in the middle of an animation.
WATCH = """() => { window.bars = {}; (function look() {
  document.querySelectorAll('.jn-pop, .jn-pop *').forEach(function (n) {
    var s = getComputedStyle(n);
    if (/auto|scroll/.test(s.overflowY) && n.scrollHeight > n.clientHeight) { window.bars[n.className + ' y'] = n.scrollHeight - n.clientHeight; }
    if (/auto|scroll/.test(s.overflowX) && n.scrollWidth > n.clientWidth) { window.bars[n.className + ' x'] = n.scrollWidth - n.clientWidth; }
  });
  requestAnimationFrame(look); })(); }"""

MEASURE = """() => {
  function box(n) { if (!n || !n.getClientRects().length) { return null; } var r = n.getBoundingClientRect(); return { l: r.left, t: r.top, r: r.right, b: r.bottom, w: r.width, h: r.height }; }
  function text(n) { var r = document.createRange(); r.selectNodeContents(n); return box(r); }
  // A title that is cut after some lines still has the hidden lines in its range.
  function shown(n) { var a = text(n), b = box(n); return a && b && { l: a.l, t: Math.max(a.t, b.t), r: a.r, b: Math.min(a.b, b.b) }; }
  var pop = document.querySelector('.jn-pop');
  var q = function (s) { return pop.querySelector(s); };
  return { card: box(q('.jn-card')), x: box(q('.jn-x')), icon: box(q('.jn-x svg')), words: box(q('.jn-words')),
    texts: Array.from(pop.querySelectorAll('.jn-kicker, .jn-title, .jn-text')).map(shown).filter(Boolean), title: q('.jn-title').textContent,
    message: !!box(q('.jn-text')), buttons: Array.from(pop.querySelectorAll('.jn-btn')).map(box).filter(Boolean),
    wide: document.documentElement.scrollWidth - window.innerWidth, bars: window.bars };
}"""


CONTRAST = """(part) => {
  var c = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
  function rgba(v) { c.clearRect(0, 0, 1, 1); c.fillStyle = v; c.fillRect(0, 0, 1, 1); var d = c.getImageData(0, 0, 1, 1).data; return [d[0], d[1], d[2], d[3] / 255]; }
  function over(a, b) { return [0, 1, 2].map(function (i) { return a[i] * a[3] + b[i] * (1 - a[3]); }).concat(1); }
  function light(v) { var l = v.slice(0, 3).map(function (x) { x /= 255; return x <= .03928 ? x / 12.92 : Math.pow((x + .055) / 1.055, 2.4); }); return .2126 * l[0] + .7152 * l[1] + .0722 * l[2]; }
  var node = document.querySelector('.jn-pop ' + part), style = getComputedStyle(node);
  var back = rgba(getComputedStyle(document.querySelector('.jn-card')).backgroundColor);
  var fills = (style.backgroundImage.match(/rgba?\\([^)]*\\)/g) || [style.backgroundColor]).map(function (v) { return over(rgba(v), back); });
  return Math.min.apply(null, fills.map(function (fill) { var a = light(over(rgba(style.color), fill)), b = light(fill); return (Math.max(a, b) + .05) / (Math.min(a, b) + .05); }));
}"""


def overlap(a, b):
    return min(a["r"], b["r"]) - max(a["l"], b["l"]) > 0.5 and min(a["b"], b["b"]) - max(a["t"], b["t"]) > 0.5


def inside(a, b, slack=0.6):
    return a["l"] >= b["l"] - slack and a["t"] >= b["t"] - slack and a["r"] <= b["r"] + slack and a["b"] <= b["b"] + slack


def center(a):
    return (a["l"] + a["r"]) / 2, (a["t"] + a["b"]) / 2


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", help="also save screenshots to this folder")
    parser.add_argument("--web", default=WEB, help="folder with client.js and client.css")
    parser.add_argument("--theme", default="amoled")
    parser.add_argument("--layouts", nargs="*", default=LAYOUTS, help="only these popup styles")
    args = parser.parse_args()
    if args.out:
        os.makedirs(args.out, exist_ok=True)
    failures = []
    checks = [0]
    themes = re.search(r"Themes = \[(.*?)\]", open(CONTROLLER).read()).group(1).replace('"', "").split(", ")

    def check(where, what, condition, detail=""):
        checks[0] += 1
        if not condition:
            failures.append("%s: %s %s" % (where, what, detail))

    with sync_playwright() as p:
        browser = p.chromium.launch()

        def open_page(screen, notes, layout, language="en", theme=args.theme, touch=False, chosen=None, **options):
            context = browser.new_context(viewport={"width": screen[0], "height": screen[1]}, has_touch=touch, is_mobile=touch, **options)
            page = context.new_page()
            page.on("pageerror", lambda e: failures.append("script error: " + str(e)))
            answer = {"revision": "1", "notifications": notes, "wishes": [], "appearance": dict({
                "theme": theme, "layout": layout, "accent": None, "popups": True, "customizable": True, "themes": themes, "layouts": LAYOUTS,
                "ownTheme": None, "ownLayout": None}, **(chosen or {}))}

            def serve(route):
                path = route.request.url[len(ORIGIN):].split("?")[0]
                if path in ("/JellyNotify/client.js", "/JellyNotify/client.css"):
                    route.fulfill(body=open(os.path.join(args.web, path.split("/")[-1])).read(), content_type="text/css" if path.endswith("css") else "text/javascript")
                elif "/Images/" in path:
                    route.fulfill(body=ART % ((400, 600) if "Primary" in path else (1280, 720)), content_type="image/svg+xml")
                elif path == "/":
                    route.fulfill(body=PAGE % (language, json.dumps(answer)), content_type="text/html")
                else:
                    route.fulfill(status=404)

            page.route("**/*", serve)
            page.add_init_script("document.addEventListener('DOMContentLoaded', %s)" % WATCH)
            page.goto(ORIGIN + "/")
            return page

        def shot(page, name):
            if args.out:
                page.screenshot(path=os.path.join(args.out, re.sub(r"\W+", "-", name) + ".png"))

        def examine(page, where, layout, screen):
            m = page.evaluate(MEASURE)
            card = m["card"]
            fits = card["h"] < screen[1] - 40
            check(where, "no scrollbar", not m["bars"] or not fits, m["bars"])
            check(where, "the page does not grow sideways", m["wide"] <= 0, m["wide"])
            check(where, "the popup is on the screen", inside(card, {"l": 0, "t": 0, "r": screen[0], "b": screen[1]}), card)
            check(where, "close is inside the popup", inside(m["x"], card), (m["x"], card))
            check(where, "close is large enough", min(m["x"]["w"], m["x"]["h"]) >= 32, m["x"])
            check(where, "close is round", abs(m["x"]["w"] - m["x"]["h"]) < 0.6, m["x"])
            check(where, "the cross is in the middle of its button", m["icon"] and max(abs(a - b) for a, b in zip(center(m["icon"]), center(m["x"]))) < 0.6, (m["icon"], m["x"]))
            if fits:
                for item in m["texts"] + m["buttons"]:
                    check(where, "close covers nothing", not overlap(m["x"], item), (m["x"], item))
                    check(where, "everything is inside the popup", inside(item, card), (item, card))
            check(where, "the words have room", m["words"]["w"] >= 130, m["words"])
            check(where, "the text is shown", m["message"])
            if layout == "island":
                check(where, "the island is centered", abs(center(card)[0] - screen[0] / 2) < 1, card)
                right, top = card["r"] - m["x"]["r"], m["x"]["t"] - card["t"]
                if screen[0] > 600:
                    check(where, "close is centered vertically", abs(center(m["x"])[1] - center(card)[1]) < 1, (m["x"], card))
                else:
                    check(where, "close sits evenly in the corner", abs(right - top) < 1.5, (right, top))
            shot(page, where)

        for layout in args.layouts:
            for screen in SCREENS:
                pages = {}
                for name, notes in CONTENT.items():
                    for language in ("en", "de") if name in ("wish", "several") else ("en",):
                        where = "%s %dx%d %s %s" % (layout, screen[0], screen[1], name, language)
                        pages[where] = open_page(screen, notes, layout, language, touch=screen[0] < 600)
                for page in pages.values():
                    page.locator(".jn-pop .jn-card").wait_for(timeout=5000)
                page.wait_for_timeout(1700)  # until the confetti is gone
                for where, page in pages.items():
                    examine(page, where, layout, screen)
                    page.context.close()
            print(layout, "done", flush=True)

        # Themes: nothing but colors may change, and the words must be readable.
        pages = {}
        for theme in themes:
            pages["theme " + theme] = open_page((1280, 760), CONTENT["several"], "island", theme=theme)
        for page in pages.values():
            page.locator(".jn-pop .jn-card").wait_for(timeout=5000)
        page.wait_for_timeout(1700)
        for where, page in pages.items():
            examine(page, where, "island", (1280, 760))
            theme = where.split()[1]  # Jellyfin itself has white words on its blue.
            for part, minimum in ((".jn-title", 4.5), (".jn-text", 4.5), (".jn-kicker", 3), (".jn-btn--primary", 2.8 if theme == "jellyfin" else 4.5), (".jn-x", 3)):
                ratio = page.evaluate(CONTRAST, part)
                check(where, part + " is readable", ratio >= minimum, ratio)
            page.context.close()

        # A popup that is taller than the screen: the content scrolls, the cross stays.
        page = open_page((390, 300), CONTENT["long message"], "toast")
        page.locator(".jn-pop .jn-card").wait_for(timeout=5000)
        page.wait_for_timeout(1000)
        before = page.evaluate(MEASURE)["x"]
        check("tall popup", "the content can be scrolled", page.evaluate("(function () { var c = document.querySelector('.jn-content'); c.scrollTop = 999; return c.scrollTop; })()") > 0)
        check("tall popup", "the cross stays in its place", page.evaluate(MEASURE)["x"] == before)
        page.locator(".jn-pop .jn-x").click()
        page.wait_for_timeout(300)
        check("tall popup", "the cross closes it", page.evaluate("window.sent.length && window.sent[0][1]") == "/JellyNotify/Me/Read")
        page.context.close()

        # Swiped away on a phone: it leaves in that direction and counts as read.
        page = open_page((390, 844), CONTENT["wish"], "island", touch=True)
        page.locator(".jn-pop .jn-card").wait_for(timeout=5000)
        page.wait_for_timeout(1000)
        exit = page.evaluate("""() => {
          var card = document.querySelector('.jn-card');
          var touch = function (type, x) { var t = new Touch({ identifier: 1, target: card, clientX: x, clientY: 60 }); card.dispatchEvent(new TouchEvent(type, { touches: type === 'touchend' ? [] : [t], changedTouches: [t], bubbles: true })); };
          touch('touchstart', 300); touch('touchmove', 200); touch('touchend', 150);
          return card.style.getPropertyValue('--jn-exit');
        }""")
        page.wait_for_timeout(400)
        check("swipe", "it leaves to the left", exit == "translateX(-110%)", exit)
        check("swipe", "it is gone and read", page.locator(".jn-pop").count() == 0 and page.evaluate("window.sent[0][1]") == "/JellyNotify/Me/Read")
        page.context.close()

        # What the user picked is used and kept, and a default never turns into a choice.
        def panel(screen, chosen, name, language="en"):
            page = open_page(screen, CONTENT["several"], "island", language, chosen=dict(chosen or {}, popups=False), touch=screen[0] < 600)
            page.locator(".jn-bell").wait_for(timeout=5000)
            page.locator(".jn-bell").click()
            page.wait_for_timeout(900)
            for tab in range(3):
                page.locator(".jn-tab").nth(tab).click()
                page.wait_for_timeout(100)
                where = "%s panel %d %d" % (name, screen[0], tab)
                wide = page.evaluate("Array.from(document.querySelectorAll('.jn-panel, .jn-panel *')).filter(function (n) { return n.scrollWidth > n.clientWidth + 1 && /auto|scroll/.test(getComputedStyle(n).overflowX) || n.getBoundingClientRect().right > innerWidth + 1; }).map(function (n) { return n.className; })")
                check(where, "nothing sticks out sideways", not wide, wide)
                shot(page, where)
            return page

        def saved(page):
            return page.evaluate("window.sent.filter(function (s) { return /Preferences/.test(s[1]); }).pop()[2]")

        page = panel((1280, 760), None, "default")
        page.locator(".jn-panel input[type=checkbox]").click()
        check("defaults", "the switch for popups saves no look", saved(page) == {"theme": None, "layout": None, "accent": None, "popups": True}, saved(page))
        page.locator('.jn-choice[data-value="aurora"]').click()
        check("defaults", "only the picked theme is saved", saved(page) == {"theme": "aurora", "layout": None, "accent": None, "popups": True}, saved(page))
        page.context.close()

        mine = {"theme": "midnight", "layout": "spotlight", "ownTheme": "midnight", "ownLayout": "spotlight", "accent": "#ff0000"}
        page = panel((390, 844), mine, "own")
        check("own look", "it is marked as chosen", page.locator('.jn-choice[aria-pressed="true"]').evaluate_all("l => l.map(n => n.dataset.value)") == ["midnight", "spotlight"])
        page.locator(".jn-panel input[type=checkbox]").click()
        check("own look", "it is kept", saved(page) == {"theme": "midnight", "layout": "spotlight", "accent": "#ff0000", "popups": True}, saved(page))
        page.context.close()
        for language in ("en", "de"):
            panel((320, 568), None, "small " + language, language).context.close()

        browser.close()

    for failure in failures:
        print("FAIL", failure[:400])
    print("%d checks, %d failed" % (checks[0], len(failures)))
    raise SystemExit(1 if failures else 0)


if __name__ == "__main__":
    main()
