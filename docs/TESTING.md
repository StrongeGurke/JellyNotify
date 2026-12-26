# Testing

```sh
dotnet test tests/Unit
dotnet publish src/Jellyfin.Plugin.JellyNotify -c Release -o publish
python3 tests/e2e/run.py --abi 12 --plugin-dir publish
```

For Jellyfin 10.11 add `-p:JellyfinAbi=10.11` to the publish command and use `--abi 10.11`.

`run.py` needs Docker. It starts a real Jellyfin and a small stand-in for Seerr and Ombi, and removes both afterwards.

Popup layout test (needs [Playwright](https://playwright.dev/python/) with Chromium, but neither Docker nor Jellyfin): `python3 tests/e2e/popups.py`. It draws every popup style on eight screen sizes and checks for scrollbars, the position of the close button, overlaps, contrast, and that choices of users are kept. Add `--out shots` for screenshots.

Browser test (needs [Playwright](https://playwright.dev/python/) with Chromium): run `run.py` with `--keep`, then `tests/e2e/ui.py --url ... --password ... --out shots` with the printed values. Remove the two `jellynotify-e2e-*` containers when done.
