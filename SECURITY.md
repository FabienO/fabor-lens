# Security

## Reporting a problem

Please do not open a public issue for a security problem. Use GitHub's private reporting instead: on this repository, open the **Security** tab and choose **Report a vulnerability**. Include what you did, what happened and the version (shown at the top of the tray menu).

## What the app protects

- API keys and the translation cache are encrypted with Windows DPAPI for the signed-in user.
- Keys are sent only over HTTPS, in request headers, to the service they belong to.
- The app sends nothing else anywhere: no telemetry and no update checks.

The README's "Security and privacy" section lists exactly what is sent to which host.

## What it does not protect against

- Other programs running under your Windows account. They can read your screen and decrypt DPAPI data, as they can for any app.
- The translation and text-reading services themselves, which receive the text (or, for Google Cloud Vision, a picture) of the area you select.

## Checking a download

Each release includes `SHA256SUMS.txt`. To check the installer, run this in PowerShell and compare the result with the file:

    Get-FileHash .\FaborLens-Setup-1.0.0.exe -Algorithm SHA256
