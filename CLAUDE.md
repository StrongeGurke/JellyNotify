# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

JellyNotify is a Jellyfin plugin (C# with a plain JavaScript web client) that tells users inside Jellyfin when their media requests are ready. The repository is public, and `main` serves the plugin manifest that installed servers read.

## Commands

The .NET 10 SDK builds both Jellyfin generations.

```
# Plugin: must build for both generations without warnings
dotnet build src/Jellyfin.Plugin.JellyNotify -c Release
dotnet build src/Jellyfin.Plugin.JellyNotify -c Release -p:JellyfinAbi=10.11

# Unit tests (Jellyfin 12 only), all or one class
dotnet test tests/Unit
dotnet test tests/Unit --filter "FullyQualifiedName~ServiceTests"

# End to end with a real Jellyfin in Docker; a stand-in plays Seerr and Ombi
dotnet publish src/Jellyfin.Plugin.JellyNotify -c Release -o publish
python3 tests/e2e/run.py --abi 12 --plugin-dir publish
```

For Jellyfin 10.11 add `-p:JellyfinAbi=10.11` to the publish command and use `--abi 10.11`. There is no separate linter; `.editorconfig` holds the formatting rules.

After a change to `Web/client.js` or `Web/client.css` run `python3 tests/e2e/popups.py` (needs Playwright, no Docker): it checks the layout of all popups. `docs/TESTING.md` describes the additional browser test against a real Jellyfin.

## Architecture

1. Requests come in two ways: `RequestSources` polls Seerr and Ombi, and `WebhookController` receives webhooks. `Parsers` turns both into `RequestEvent`.
2. `Notifier.Ingest` is the single way in. It finds the Jellyfin user (`UserDirectory`), drops duplicates, and waits for the title to appear in the library (`MediaFinder`) before it delivers.
3. `Worker` is the background loop for polling, waiting titles and wishes.
4. `Store` is the database: one JSON file, replaced atomically. All access goes through its `Read` and `Write`.
5. `LiveUpdates` lets an open page wait for changes; `Web/client.js` draws the bell, panel and popups. `ScriptInjection` adds that script to the web page while it is served, without changing a file on disk.

## Things to know

- Nobody may be notified twice, or about requests that were finished before a source was connected. Keep the remembered keys and baselines in `Notifier` and `State` compatible with existing state files.
- Webhooks are open to anonymous callers and protected only by the webhook token. Unknown events answer 200 so that senders do not report errors.
- `Wording` stores the standard sentences in English. The web client translates them for the reader, so a changed sentence must also change in the `DE` object of `Web/client.js`.
- The settings page `Configuration/configPage.html` is in English and German. The English text is the key in its `DE` object.
- `Web/client.js` uses no external code and no build step.
- In a popup only `.jn-content` may scroll. The close button and the confetti are next to it, inside `.jn-card`.
- The defaults for the look are in `PluginConfiguration`. `ownTheme` and `ownLayout` of `Me` are what the user picked; the client sends only these back, so that a default never becomes a choice.
- Differences between Jellyfin generations are handled with `JELLYFIN_1011`. The last part of the plugin version is 0 for Jellyfin 10.11 and 1 for Jellyfin 12.
- Features that search for or download content are out of scope.

## Releases

A new `PluginBaseVersion` in `Jellyfin.Plugin.JellyNotify.csproj` is released as soon as it reaches `main`: the workflow tests, builds, creates the tag and release, and commits the new `manifest.json`, which offers the update to every installed server. So raise the version only when it should ship. The same change needs a `## [x.y.z]` section in `CHANGELOG.md`, which becomes the release notes; the workflow fails without it. Merges that keep the version release nothing. Do not edit `manifest.json` by hand and do not push tags.
