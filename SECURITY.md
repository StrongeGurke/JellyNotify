# Security Policy

Only the latest release receives fixes.

## Reporting a vulnerability

Please do not open a public issue. Open the **Security** tab of this repository and choose **Report a vulnerability**. Include the affected version, your Jellyfin version, steps to reproduce and the impact. Never include API keys, webhook tokens.

Expect a first answer within about a week. Good faith research that uses only your own accounts and systems will not be pursued.

## Trust model

- Only Jellyfin administrators can configure the plugin, send messages and manage wishes.
- Users can read and change only their own data.
- Webhooks work without a Jellyfin login and are protected by a random token. Whoever has the token can send notifications to your users. Create a new one on the settings page if it leaked.
- The client script adds text only as text, never as HTML.

## Verifying releases

Releases come with `SHA256SUMS.txt` and a build provenance attestation: `gh attestation verify <file> --repo StrongeGurke/JellyNotify`.
