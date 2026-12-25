# Changelog

## [1.1.1] - 2026-12-25

Reliability: fixes for missed, false and mixed up notifications.

- Fixed: one title that Seerr cannot look up no longer stops the notifications of everybody.
- Fixed: a request for a new season is no longer announced as ready just because an older season is there.
- Fixed: series and films without a TMDb id were mixed up, so later ones were never announced.
- Fixed: a remake with the same name and year is no longer taken for the requested title.
- Fixed: titles deleted in Seerr are no longer announced as ready.
- Fixed: a wrong Seerr or Ombi address no longer blocks other work, and its answer no longer counts as your history.
- Fixed: turning on "Notify about declined requests" no longer brings up all old ones.
- Privacy: the wishlist and links follow the library access and parental controls of each user.
- Web: an open page reconnects by itself after a restart of the server, instead of up to five minutes later.
- Web: the answer to a wish stays visible, and an update no longer erases what you are typing.
- Web: searching for a word like "wizard" no longer hides the bell.
- Settings page: a new token keeps unsaved changes, errors are shown, and mapped requesters leave the "not found" list at once.

## [1.1.0] - 2026-12-25

New look, and there the moment it happens.

- **Live.** Notifications, wishes and read marks appear at once in every open window, instead of up to 30 seconds later, and with fewer requests to your server.
- **Redesigned popups** with artwork, poster, smooth motion and a little celebration when a wish comes true. Swipe them away on a phone. People who prefer reduced motion get none.
- **New popup style "Island"** and two new themes, **Aurora** and **Cinema**.
- **Better panel**: grouped by day, remove single notifications, unread count, wish status at a glance.
- **English and German**, chosen by the language of each user. TV and native apps get the language of the server.
- **New settings page** with numbers, connection state, copy buttons and a live preview of the real popup.
- **Accessible**: the keyboard stays inside open dialogs, and screen readers hear about new notifications.
- Faster with a long request history.
- Fixed: closing a preview popup no longer sends a useless request.

## [1.0.0] - 2026-12-24

First release.

- Popups and a notification bell in the Jellyfin web interface.
- Seerr, Overseerr, Jellyseerr and Ombi by polling or webhook; Sonarr, Radarr and a generic webhook.
- Optional built-in wishlist and admin messages.
- Seven themes, four popup styles, own accent color.
- Jellyfin 12.x and 10.11.x.
