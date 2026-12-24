# Privacy

- Everything stays on your server. No telemetry, no external fonts, scripts or images.
- JellyNotify contacts only the request apps whose address you enter.
- Stored in `data/jellynotify/state.json` of Jellyfin: notifications (at most 100 per user), wishes, appearance choices and the ids of handled requests.
- API keys and the webhook token are kept in the plugin configuration, which only Jellyfin administrators can read.
- Users see only their own notifications and wishes. Administrators see all wishes.
