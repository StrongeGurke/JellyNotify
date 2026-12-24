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
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    errors = []

    with sync_playwright() as p:
        browser = p.chromium.launch()

        def open_as(user, width=1280, height=760):
            page = browser.new_context(viewport={"width": width, "height": height}, locale="en-US").new_page()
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

        for layout, theme in (("spotlight", "midnight"), ("toast", "neon"), ("banner", "daylight"), ("sheet", "forest")):
            if not page.locator(".jn-panel").count():
                page.locator(".jn-bell").click()
                page.locator(".jn-tab", has_text="Appearance").click()
            page.locator(".jn-choice", has_text=theme).click()
            page.locator(".jn-choice", has_text=layout).click()
            page.locator(".jn-panel button", has_text="Preview popup").click()
            page.locator('.jn-pop[data-layout="%s"][data-theme="%s"]' % (layout, theme)).wait_for(timeout=5000)
            check("preview " + layout + " / " + theme, True)
            shot(page, "popup-" + layout)
            page.locator(".jn-pop .jn-x").click()
            page.wait_for_timeout(600)

        page.locator(".jn-bell").click()
        page.locator(".jn-tab", has_text="Appearance").click()
        page.locator(".jn-choice", has_text="midnight").click()
        page.locator(".jn-choice", has_text="spotlight").click()
        page.keyboard.press("Escape")
        check("escape closes the panel", page.locator(".jn-panel").count() == 0)

        page.locator(".jn-bell").click()
        page.locator(".jn-tab", has_text="Notifications").click()
        page.locator(".jn-panel button.jn-row").first.click()
        page.wait_for_url("**details?id=**", timeout=15000)
        check("a notification opens the title", True)

        phone = open_as("alice", 390, 780)
        phone.locator(".jn-bell").click()
        phone.locator(".jn-panel").wait_for()
        shot(phone, "phone")

        admin = open_as("admin")
        admin.wait_for_timeout(1500)
        for _ in range(3):
            if admin.locator(".jn-pop .jn-x").count():
                admin.locator(".jn-pop button", has_text="Dismiss all").or_(admin.locator(".jn-pop .jn-x")).first.click()
                admin.wait_for_timeout(700)
        admin.goto(args.url + "/web/index.html#/configurationpage?name=JellyNotify")
        admin.locator("#JellyNotifyPage #jnToken").wait_for(timeout=30000)
        admin.wait_for_timeout(1500)
        check("the settings page loads its values", len(admin.locator("#jnToken").inner_text()) == 48)
        if admin.locator(".jn-pop button", has_text="Dismiss all").count():
            admin.locator(".jn-pop button", has_text="Dismiss all").click()
        elif admin.locator(".jn-pop .jn-x").count():
            admin.locator(".jn-pop .jn-x").click()
        shot(admin, "settings")
        check("the bell is also on the dashboard", admin.locator(".jn-bell").count() == 1)
        browser.close()

    for error in errors:
        print("ERROR", error)
    raise SystemExit(1 if errors else 0)


if __name__ == "__main__":
    main()
