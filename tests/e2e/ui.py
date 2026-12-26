#!/usr/bin/env python3
"""Browser test and screenshots against the server left running by `run.py --keep`.

    python3 tests/e2e/ui.py --url http://127.0.0.1:PORT --password PASSWORD --out shots
"""
import argparse
import os

from playwright.sync_api import sync_playwright


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--url", required=True)
    parser.add_argument("--password", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--scale", type=float, default=1)
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    errors = []

    with sync_playwright() as p:
        browser = p.chromium.launch()

        def open_as(user, width=1280, height=760, locale="en-US"):
            page = browser.new_context(viewport={"width": width, "height": height}, locale=locale, device_scale_factor=args.scale).new_page()
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.on("console", lambda m: errors.append(m.text) if m.type == "error" and "JellyNotify" in m.text else None)
            page.goto(args.url + "/web/index.html")
            manual = page.locator("button.btnManual")
            page.locator("#txtManualName, button.btnManual").first.wait_for(state="attached", timeout=60000)
            page.wait_for_timeout(1000)
            if manual.is_visible():
                manual.click()
            page.fill("#txtManualName", user)
            page.fill("#txtManualPassword", args.password)
            page.keyboard.press("Enter")
            page.locator(".jn-bell").wait_for(timeout=60000)
            return page

        def shot(page, name):
            page.wait_for_timeout(900)
            page.screenshot(path=os.path.join(args.out, name + ".png"))
            print("shot", name)

        def check(what, condition):
            print(("  ok   " if condition else "  FAIL ") + what)
            if not condition:
                errors.append(what)

        page = open_as("alice")
        page.locator(".jn-pop .jn-title").wait_for(timeout=40000)
        check("a popup appears after sign-in", page.locator(".jn-pop").count() == 1)
        check("without a choice it is an AMOLED island", page.locator('.jn-pop[data-layout="island"][data-theme="amoled"]').count() == 1)
        # Jellyfin's own styles must not move anything.
        page.wait_for_timeout(1700)
        off = page.evaluate("""() => {
          var mid = function (s) { var r = document.querySelector('.jn-pop ' + s).getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; };
          var card = mid('.jn-card'), x = mid('.jn-x'), cross = mid('.jn-x svg'), content = document.querySelector('.jn-pop .jn-content');
          return { cross: Math.max(Math.abs(cross[0] - x[0]), Math.abs(cross[1] - x[1])), button: Math.abs(x[1] - card[1]), hidden: content.scrollHeight - content.clientHeight };
        }""")
        check("the cross is centered and nothing scrolls " + str(off), off["cross"] < 0.6 and off["button"] < 1 and off["hidden"] <= 0)
        check("the bell shows unread notifications", page.locator(".jn-bell-badge").is_visible())
        check("the bell is in the header", not page.locator(".jn-bell--floating").count())
        shot(page, "popup-message")
        page.keyboard.press("Escape")
        page.wait_for_timeout(800)
        check("escape closes it and the next one follows", page.locator(".jn-pop").count() == 1)
        page.locator(".jn-pop button", has_text="Dismiss all").or_(page.locator(".jn-pop .jn-x")).first.click()
        page.wait_for_timeout(800)
        check("popups can be dismissed", page.locator(".jn-pop").count() == 0)
        check("the badge is gone", not page.locator(".jn-bell-badge").is_visible())

        page.locator(".jn-bell").click()
        page.locator(".jn-panel .jn-row").first.wait_for()
        shot(page, "panel")
        page.locator(".jn-tab", has_text="Wishlist").click()
        page.fill(".jn-panel input[type=text] >> nth=0", "The Wizard of Oz")
        page.fill(".jn-panel input[type=number]", "1939")
        page.locator(".jn-panel button[type=submit]").click()
        page.locator(".jn-panel .jn-row", has_text="Wizard of Oz").first.wait_for(timeout=10000)
        check("a wish can be added in the panel", True)
        shot(page, "wishlist")
        page.locator(".jn-tab", has_text="Appearance").click()
        shot(page, "appearance")

        for layout, theme in (("spotlight", "midnight"), ("island", "amoled"), ("toast", "neon"), ("banner", "daylight"), ("sheet", "cinema")):
            if not page.locator(".jn-panel").count():
                page.locator(".jn-bell").click()
                page.locator(".jn-tab", has_text="Appearance").click()
            page.locator('.jn-choice[data-value="%s"]' % theme).click()
            page.locator('.jn-choice[data-value="%s"]' % layout).click()
            page.locator(".jn-panel button", has_text="Preview popup").click()
            page.locator('.jn-pop[data-layout="%s"][data-theme="%s"]' % (layout, theme)).wait_for(timeout=5000)
            check("preview " + layout + " / " + theme, True)
            shot(page, "popup-" + layout)
            page.locator(".jn-pop .jn-x").click()
            page.wait_for_timeout(600)

        page.locator(".jn-bell").click()
        page.locator(".jn-tab", has_text="Appearance").click()
        page.locator('.jn-choice[data-value="midnight"]').click()
        page.locator('.jn-choice[data-value="spotlight"]').click()
        for _ in range(40):
            page.keyboard.press("Tab")
        check("the keyboard stays inside the open panel", page.evaluate("document.querySelector('.jn-panel').contains(document.activeElement)"))
        page.keyboard.press("Escape")
        page.wait_for_timeout(400)
        check("escape closes the panel", page.locator(".jn-panel").count() == 0)

        page.locator(".jn-bell").click()
        page.locator(".jn-tab", has_text="Notifications").click()
        page.locator(".jn-panel button.jn-row").first.click()
        page.wait_for_url("**details?id=**", timeout=15000)
        check("a notification opens the title", True)

        headers = {"Authorization": page.evaluate("'MediaBrowser Token=\"' + ApiClient.accessToken() + '\"'")}
        page.request.post(args.url + "/JellyNotify/Me/Wishes", headers=headers, data={"title": "Live wish", "mediaType": "movie"})
        page.locator(".jn-bell").click()
        page.locator(".jn-tab", has_text="Wishlist").click()
        page.locator(".jn-row", has_text="Live wish").wait_for(timeout=5000)
        page.request.post(args.url + "/JellyNotify/Me/Wishes", headers=headers, data={"title": "Second live wish", "mediaType": "movie"})
        page.locator(".jn-row", has_text="Second live wish").wait_for(timeout=2000)
        check("changes appear without reloading", True)

        page.fill(".jn-panel input[type=text] >> nth=0", "Live wish")
        page.locator(".jn-panel button[type=submit]").click()
        page.wait_for_timeout(1500)
        check("the answer to a wish stays visible", "already on your wishlist" in page.locator(".jn-panel form").inner_text())
        page.fill(".jn-panel input[type=text] >> nth=0", "Half typed")
        page.locator(".jn-panel button[type=submit]").focus()
        page.request.post(args.url + "/JellyNotify/Me/Wishes", headers=headers, data={"title": "Third live wish", "mediaType": "movie"})
        page.locator(".jn-row", has_text="Third live wish").wait_for(timeout=3000)
        check("an update keeps a half typed wish", page.locator(".jn-panel input[type=text] >> nth=0").input_value() == "Half typed")
        page.keyboard.press("Escape")

        page.evaluate("window.location.hash = '#/search?query=wizard'")
        page.wait_for_timeout(2500)
        check("a search for a wizard keeps the bell", page.locator(".jn-bell").is_visible())

        # The server is away for a moment.
        page.route("**/JellyNotify/Me**", lambda route: route.abort())
        page.request.post(args.url + "/JellyNotify/Me/Wishes", headers=headers, data={"title": "While away", "mediaType": "movie"})
        page.wait_for_timeout(8000)
        page.unroute("**/JellyNotify/Me**")
        with page.expect_response(lambda r: r.url.split("?")[0].endswith("/JellyNotify/Me") and r.ok, timeout=25000):
            pass
        check("an open page recovers after a restart of the server", True)

        german = open_as("alice", locale="de-DE")
        german.locator(".jn-bell").click()
        check("German browsers get German texts", german.locator(".jn-tab", has_text="Mitteilungen").count() == 1 and "verfügbar" in german.locator(".jn-panel").inner_text())
        shot(german, "panel-de")

        phone = open_as("alice", 390, 780)
        phone.locator(".jn-bell").click()
        phone.locator(".jn-panel").wait_for()
        shot(phone, "phone")

        admin = open_as("admin")
        admin.wait_for_timeout(1500)
        for _ in range(3):
            if admin.locator("body > .jn-pop .jn-x").count():
                admin.locator("body > .jn-pop button", has_text="Dismiss all").or_(admin.locator("body > .jn-pop .jn-x")).first.click()
                admin.wait_for_timeout(700)
        admin.goto(args.url + "/web/index.html#/configurationpage?name=JellyNotify")
        admin.locator("#JellyNotifyPage #jnToken").wait_for(timeout=30000)
        admin.wait_for_timeout(1500)
        check("the settings page loads its values", len(admin.locator("#jnToken").inner_text()) == 48)
        if admin.locator("body > .jn-pop button", has_text="Dismiss all").count():
            admin.locator("body > .jn-pop button", has_text="Dismiss all").click()
        elif admin.locator("body > .jn-pop .jn-x").count():
            admin.locator("body > .jn-pop .jn-x").click()
        shot(admin, "settings")
        admin.locator("#jnStage").scroll_into_view_if_needed()
        admin.select_option("#DefaultTheme", "aurora")
        check("the settings page shows a live preview", admin.locator('#jnStage .jn-pop[data-theme="aurora"] .jn-title').is_visible())
        shot(admin, "settings-preview")
        check("the bell is also on the dashboard", admin.locator(".jn-bell").count() == 1)
        browser.close()

    for error in errors:
        print("ERROR", error)
    raise SystemExit(1 if errors else 0)


if __name__ == "__main__":
    main()
