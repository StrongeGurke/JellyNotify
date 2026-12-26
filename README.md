<p align="center"><img src="assets/icon.svg" alt="JellyNotify icon" width="112"></p>

# JellyNotify

**Your users' wishes came true? Tell them, right inside Jellyfin.**

[![Build](https://github.com/StrongeGurke/JellyNotify/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/StrongeGurke/JellyNotify/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/StrongeGurke/JellyNotify)](https://github.com/StrongeGurke/JellyNotify/releases/latest)
[![License: GPL v3](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
![Jellyfin 12.x and 10.11.x](https://img.shields.io/badge/Jellyfin-12.x%20%7C%2010.11.x-7c6cff.svg)

<p align="center"><img src="assets/styles.png" alt="Four popup styles in four themes" width="900"></p>

When a request is ready, the person who asked for it sees a popup with a **Watch now** button. A bell in the header keeps the history.

> Unofficial project, not affiliated with Jellyfin, Seerr, Ombi, Sonarr or Radarr.

## Setup

1. In Jellyfin open **Dashboard > Plugins > Repositories** and add
   `https://raw.githubusercontent.com/StrongeGurke/JellyNotify/main/manifest.json`
2. Install **JellyNotify** from the catalog and restart Jellyfin.
3. Open **JellyNotify** in the dashboard menu, enter the address and API key of your request app, click **Test connection** and **Save**.

No webhook is needed for Seerr, Overseerr, Jellyseerr and Ombi. Requests that were already finished when you connect are not announced.

## Supported request systems

| System | Connect by | Who gets the message |
| --- | --- | --- |
| [Seerr](https://github.com/seerr-team/seerr), Overseerr, Jellyseerr | Address and API key, or webhook | Linked Jellyfin user, else same user name |
| [Ombi](https://ombi.io) | Address and API key, or webhook | Same user name |
| Radarr, Sonarr | Webhook ("On File Import") | Users named in the request tags that Seerr adds |
| Bots and scripts (Requestrr, Doplarr, n8n, your own) | [Generic webhook](docs/WEBHOOKS.md), or through the app they talk to | The user you name |
| No request app | Built-in wishlist (turn it on in the settings) | Whoever made the wish |

Names differ between your apps? Add one line per person under **User mapping**: `name in the request app = Jellyfin user name`.

Tested with a real Seerr 3.5 connection; Ombi, Sonarr and Radarr are tested against simulated data that follows their source code. If something does not work with your setup, please open an issue.

## Features

- **Popups** with artwork when a request is ready or declined, never during playback.
- **Live**: a popup appears the moment the title is there, without reloading.
- **Notification bell** with history and unread badge.
- **Nine themes** (Jellyfin, Midnight, Aurora, Cinema, AMOLED, Daylight, Neon, Sunset, Forest), **five popup styles** (spotlight, island, toast, banner, sheet) and an own accent color. New installations start with AMOLED and Island; you set the default, users may pick their own.
- **Waits for the library**: the message is sent when Jellyfin really has the title.
- **Optional wishlist** for servers without a request app. Wishes are fulfilled automatically when the title shows up.
- **English and German**, by the language of each user.
- **Messages from the admin** to everyone or one user.
- **TV and native apps** that are open get Jellyfin's standard message.
- Nothing is loaded from other sites, and no file of your Jellyfin installation is changed.

<p align="center"><img src="assets/panel.png" alt="Notification panel" width="440"> <img src="assets/appearance.png" alt="Appearance settings" width="440"></p>

## Where popups appear

The bell and popups are part of the web interface: browsers, and apps that show the web interface (Jellyfin for Android and iOS, Jellyfin Media Player and Desktop). TV apps cannot show them; they only get the short standard message while they are open, if they support it.

## Requirements

- Jellyfin 12.x or 10.11.x

Automatically tested on Linux with the official Docker images.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| No bell | Reload the page with Ctrl+F5. Check that **Add the bell and popups to the web interface** is on. A proxy that caches `index.html` must be refreshed. |
| Nobody is notified | The settings page lists requesters without a matching Jellyfin user. Add them to **User mapping**. |
| Old requests are missing | Intended: only requests finished after connecting are announced. |
| Connection test fails | The address must be reachable **from the Jellyfin server**. In Docker, `localhost` means the Jellyfin container. |
| Popups come late | A proxy that ends requests after less than 30 seconds delays them a little. |
| Webhook does nothing | Check the token. See [docs/WEBHOOKS.md](docs/WEBHOOKS.md). |

## More

[Webhooks](docs/WEBHOOKS.md) · [Privacy](docs/PRIVACY.md) · [Testing](docs/TESTING.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md)

## License

[GNU General Public License v3.0](LICENSE). Provided "as is", without warranty. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
