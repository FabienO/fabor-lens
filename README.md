<p align="center">
  <img src="docs/logo.png" width="96" alt="Fabor Lens logo">
</p>

<h1 align="center">Fabor Lens</h1>

<p align="center">
  Draw a box on your screen and read what is inside it in your own language.<br>
  Works on text inside images, in any Windows app.
</p>

<p align="center">
  <a href="../../releases/latest"><img src="https://img.shields.io/github/v/release/FabienO/fabor-lens?label=download&color=4F8CFF" alt="Latest release"></a>
  <a href="../../actions/workflows/build.yml"><img src="https://github.com/FabienO/fabor-lens/actions/workflows/build.yml/badge.svg" alt="Build status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-MIT-8B5CF6" alt="MIT licence"></a>
</p>

<p align="center">
  <img src="docs/after.png" alt="A Japanese travel page with its text, including the text inside its images, replaced by English"><br>
  <sub>A Japanese page with Fabor Lens on…</sub>
</p>

<p align="center">
  <img src="docs/before.png" alt="The same travel page in the original Japanese"><br>
  <sub>…and the same page without it. The banner and the coloured card headers are images, which a browser's own translation cannot reach.</sub>
</p>

<p align="center">
  <img src="docs/app.png" width="404" alt="The Fabor Lens window">
</p>

Many websites, especially Japanese ones, put their text inside images, where a browser's translate button cannot reach it. Phones solve this with a camera-style live translate. Fabor Lens does the same for the PC: select an area, and the text in it is replaced, in place, with a translation that matches the original colours. Scroll, and it translates again.

## Features

- **Translates anything you can see**: web pages, images, PDFs and desktop apps
- **Live mode**: re-translates when the page stops scrolling, and ignores parts that never stop moving
- **On demand**: or translate only when you press the hotkey
- **Auto-detects the source language**, with 18 languages to translate into
- **Choice of services**: free and keyless out of the box, fully on your own PC if you prefer, or add your own Microsoft, DeepL, Claude or Google Cloud Vision key for better results
- **Stays with its window**: move the window and the area follows
- **See or copy the original**: hold a key to hide the translations, hover for one block, or copy the area as an image
- **Two ways to read**: translations over the text, or listed in a side panel on crowded pages
- **Remembers your apps**: the area comes back where you left it in each app
- **Keeps an eye on cost**: shows how much of each free allowance you have used and stops before it runs out
- **Light and dark**: follows Windows, or pick one
- **Private by design**: no account, no telemetry, keys and history encrypted on disk

## Contents

- [Install](#install)
- [Using it](#using-it)
- [Languages](#languages)
- [Text readers](#text-readers)
- [Translators](#translators)
- [Settings](#settings)
- [Security and privacy](#security-and-privacy)
- [Known limits](#known-limits)
- [Building from source](#building-from-source)

## Install

1. Download `FaborLens-Setup-<version>.exe` from the [latest release](../../releases/latest).
2. Run it. It installs for your Windows account only, so it does not ask for administrator rights, and it includes everything it needs.
3. Start "Fabor Lens" from the Start menu, press <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>S</kbd> and drag over some text.

Windows may show a "Windows protected your PC" warning the first time, because the installer is not code-signed. Choose "More info", then "Run anyway". To be sure the download is genuine, check it against `SHA256SUMS.txt` (see [SECURITY.md](SECURITY.md)).

Prefer no installer? Download the `-portable.zip`, unzip it anywhere and run `FaborLens.exe`.

**Requirements:** Windows 10 version 2004 or later, or Windows 11 (64-bit), and a Windows language pack for each language you want to read, which the app can install for you (see [Languages](#languages)).

To remove it, use "Installed apps" in Windows Settings. The uninstaller asks whether to delete your settings as well.

## Using it

| Hotkey | Action |
|---|---|
| Ctrl+Alt+S | Select the area to translate (drag a rectangle; Esc cancels) |
| Ctrl+Alt+T | Translate the area once |
| Ctrl+Alt+L | Toggle live mode |
| Ctrl+Alt+H | Clear the area, so nothing is selected |
| Ctrl+Alt+C | Copy the original text under the mouse, or all of it |
| Ctrl+Alt+I | Copy the area, with its translations, as an image |
| Ctrl+Alt+O | Hold to hide the translations and see the original |

The hotkeys can be changed under Settings. The same commands are in the app window and in the tray icon's right-click menu. Closing the window keeps the app running in the tray; double-click the tray icon to bring the window back.

While a translation is running, a "Translating" pill appears in the top-right corner of the area, the frame turns orange, and the window shows a progress bar. The frame colour shows the state: blue is ready, orange is working, green is live. If a translation fails, the reason appears in the same corner for ten seconds, as well as in the window.

**Scrolling.** When the picture in the area changes, the old translations are removed so they never sit over the wrong content. In live mode the app then waits until the area is still and translates again. Outside live mode it waits for you to press Translate.

**Seeing the original.** Hold Shift and move the mouse over a translated block to see the original text in a bubble. Ctrl+Alt+C copies it.

**Copy or save as an image.** "Copy as image" puts the area on the clipboard exactly as it looks, translations included, ready to paste into a chat or document. "Save as image" writes it to a PNG or JPEG file. The frame around the area is left out.

**Adjusting the area.** "Adjust area" shows the area again so you can drag an edge to resize it, drag the middle to move it, or draw a new one. Press Enter to confirm.

**Side panel.** Under Settings, Behaviour, "Show translations" can be switched from "Over the text" to "Side panel". The translations are then listed in a small window beside the area, which is easier to read on crowded pages. Hover over a line to see its original.

**Remembered per app.** The app remembers where the area was in each program's window. Next time, press the Translate or Live hotkey while that program is in front and the area is put back without drawing it. Only the program's name is stored. Turn it off under Settings, Behaviour.

**Following a window.** The area stays attached to the window it was drawn on. Move the window and the area moves with it, resize it and the area scales to match; minimise it and the overlay hides until it comes back. Turn this off under Settings to pin the area to the screen.

**Saved areas.** "Save area" remembers the current rectangle. Pick it from the list later to reuse it.

**Moving content.** In live mode, parts of the area that never stop changing, such as a video or an animated banner, are learned within a second or two and ignored, so the rest of the area still gets translated. Text on those parts is not translated.

The overlay ignores the mouse, so you can click and scroll the page underneath as normal.

## Languages

**From** lists "Auto-detect" plus every language Windows can currently read. **To** lists the translation targets.

**Adding a language.** The Windows reader needs a language pack for each language it reads. Most PCs only have the pack for their own display language. To add one, open Settings in Fabor Lens, pick it under "Languages to read" and press Install. Windows asks for administrator permission, downloads the pack from Windows Update, and the language appears in **From**. This can take a few minutes. If it does not appear, restart the app.

The same page lists the languages Windows can already read, each with an Uninstall button. These packs belong to Windows, not to Fabor Lens: other apps that read text from the screen, such as Snipping Tool, use them too, so uninstalling one removes it for the whole PC. The app asks you to confirm first.

To do it by hand instead, in PowerShell as administrator:

    Get-WindowsCapability -Online | Where-Object Name -Like 'Language.OCR*'
    Add-WindowsCapability -Online -Name "Language.OCR~~~ko-KR~0.0.1.0"

**Auto-detect** reads the area once with each installed language and keeps the one whose result looks most like real text. It does this the first time an area is translated, then remembers the answer for that area, so only the first translation is slower. Pick a language by hand if it guesses wrong.

**Only what needs translating.** Text already in the target language is left alone and never sent to the translator. That makes Fabor Lens a good partner for your browser's own translate button: let the browser handle the ordinary text, and Fabor Lens picks up only what it could not reach, which is mostly text inside images. That is quicker and uses far less of a translator's allowance.

## Text readers

| Reader | Cost | Good at | Needs |
|---|---|---|---|
| Windows | Free, offline | Plain text in ordinary fonts | An OCR pack per language |
| Google Cloud Vision | Paid per read after a free monthly allowance | Stylised fonts, text over photos, vertical text; detects the language itself | An API key |

To use Google Cloud Vision: create a project at console.cloud.google.com, enable the "Cloud Vision API", add billing, and create an API key under "APIs & Services > Credentials". Paste the key under Settings. Every translation of an area is one read, so live mode on a busy page uses the allowance quickly. Check Google's current pricing before leaving live mode on.

## Translators

| Translator | Free allowance | Notes | Needs |
|---|---|---|---|
| Google | Unmetered, but easily rate limited | Unofficial web endpoint. Google blocks an address for a while if it sends too much. Fine for occasional use | Nothing |
| On-device | Unlimited | Runs on your PC: no key, no limits, and the text is sent nowhere. Downloads a language model (about 100 MB) the first time. Plainer wording than the online services, and weakest on short labels. Translates into English only for now, from Japanese, Chinese, Korean, French, German, Spanish, Italian and Russian | Nothing |
| Microsoft | 2 million characters a month | The largest free allowance. The best choice for live mode | A free Azure "Translator" resource key, and its region |
| DeepL | 500,000 characters a month | Often the most natural wording; does not cover every language | A DeepL API key (free keys end in `:fx`) |
| Claude | None; paid per use | Sends all the text in the area together, so labels are translated in context. Slower, usually a second or more per area | An Anthropic API key |

Allowances are the providers' published free tiers at the time of writing; check their pricing pages.

**On-device models.** Choosing On-device shows the language models on your PC. A model downloads by itself the first time it is needed; use Download to get one ready in advance, for example before going somewhere without internet, and Remove to free the space.

**Getting a Microsoft key.** In the Azure portal create a "Translator" resource on the Free (F0) tier, open "Keys and Endpoint", and copy a key and the "Location/Region" into Settings. Leave the region empty if the resource is Global.

**Automatic fallback.** With "If the translator is busy, use another one I have set up" ticked (the default), a translator that fails or is rate limited is rested for a minute and the next one takes over: Microsoft, then DeepL, then Google, then Claude, skipping any without a key. The status line shows which one did the work. Untick it to use only the translator you chose, for example to be sure Claude is never used unasked.

**Not flooding the translator.** Live mode waits for the page to be still, never translates more often than every 1.5 seconds, sends only text it has not translated before, and backs off for a minute when a service says "too many requests".

A translator that needs a key only takes effect once the key is entered. Claude uses the model named in `settings.json` as `ClaudeModel` (default `claude-haiku-5-5`).

## Settings

The Settings button opens a page with four tabs. Everything applies as soon as you change it.

- **Translate**: choose the translator, enter keys, and see how much of each free allowance has been used this month. "Stop at the free monthly allowance" (on by default) stops using a translator once its allowance is used up, so you are never billed by surprise. Usage is counted on this PC only, so treat it as a guide.
- **Read**: choose the text reader and install languages for Windows to read.
- **Behaviour**: theme (System, Light or Dark), where translations are shown, window following, per-app areas, start with Windows, the optional check for a new version, and the live-mode options.
- **Hotkeys**: click a box and press the new combination.

A few extra options live only in `%LOCALAPPDATA%\FaborLens\settings.json`, which is read at start-up: `LivePollMs` (how often the area is checked, default 150), `LiveMinGapMs` (the shortest time between live translations, default 1500), `FontFamily` (default Segoe UI) and `ClaudeModel`.

On first run a welcome page helps you install a language to read and pick the language to translate into.

## Security and privacy

**What leaves your PC.** Only what the chosen services need, always over HTTPS, and only to these hosts:

| Service | Host | What is sent |
|---|---|---|
| Google translator | translate.googleapis.com | The text read from the area |
| DeepL | api.deepl.com or api-free.deepl.com | The text read from the area |
| Microsoft | api.cognitive.microsofttranslator.com | The text read from the area |
| Claude | api.anthropic.com | The text read from the area |
| On-device | huggingface.co, once per language | Nothing of yours; it only downloads the language model, which is checked against a known checksum before use |
| Google Cloud Vision | vision.googleapis.com | A picture of the area |

With the Windows reader, the picture never leaves the PC; only the text does. Do not translate an area showing something you would not paste into that service yourself, such as passwords or private messages. Nothing else is sent anywhere: there is no telemetry. If you turn on "Check for a new version at start-up" (off by default), the app asks api.github.com for the latest release number once at start-up; nothing about you is sent.

**API keys.** Keys are encrypted with Windows data protection (DPAPI) for your Windows account before they are written to `settings.json`, and are typed into masked boxes. The file is useless on another PC or under another account, so after moving PCs you enter the keys again. Programs running as you can still decrypt them, as with any app's saved credentials, so treat a key as you would a saved browser password. Keys are sent only in request headers, never in a web address, and requests carrying a key do not follow redirects.

**Remembered translations.** The cache holds text that was on your screen. It is encrypted the same way. Delete the `cache-*.bin` files in `%LOCALAPPDATA%\FaborLens` to forget it all.

**Other hardening.** Settings are checked on load, since the file can be edited by hand: out-of-range values are corrected, font names that are really file or network paths are refused, and saved areas are clipped to the screen. Replies from the services are size-limited and only ever shown as text. System DLLs are loaded from System32 only. Installing a language pack is the one thing that needs administrator rights: it happens only when you press Install, behind the usual Windows permission prompt, and runs a single fixed Windows command. Shift is checked only while a translation is showing, to show the original text; no keystrokes are recorded.

## Known limits

- Windows OCR is weak on stylised fonts, text over photos and vertical text. Use Google Cloud Vision for those.
- Vertical text is replaced with horizontal text squeezed into the same box, which can be small.
- Outside live mode, an area containing video is cleared almost as soon as it is translated, because the picture keeps changing. Use live mode there, or select an area without the moving part.
- Pressing a hotkey that is already registered runs its command, so it cannot be re-entered in its own settings box. Clear the box with Backspace first.
- Auto-detect can confuse Japanese and Chinese on text made only of kanji; it prefers Japanese.
- Text over a gradient or photo gets a flat-colour box, which can look patchy.
- Right-to-left languages are not offered as targets.

## How it works

1. `Controller.Capture` copies the area from the screen.
2. The reader finds the text: `OcrService` (Windows) returns lines that `Grouper` merges into blocks, or `CloudVisionOcr` returns paragraphs directly.
3. `Appearance` samples each block's background, including gradients, and the colour of its text.
4. The translator turns each block into the target language. Results are cached by source text.
5. `OverlayWindow` draws a box over each block in the matching background, with the translation fitted inside in the original text colour.

The overlay is excluded from screen capture (`WDA_EXCLUDEFROMCAPTURE`), so the app never reads its own output.

## Building from source

You need the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0

    dotnet run --project src/FaborLens -c Release

To run the tests: `dotnet test`. If a build behaves oddly after updating, delete the `bin` and `obj` folders and build again. To build and install your own copy with a Start menu shortcut:

    powershell -ExecutionPolicy Bypass -File .\scripts\install-from-source.ps1

The code is laid out like this:

| Folder | What is in it |
|---|---|
| `src/FaborLens/App` | Start-up, the controller that ties everything together, settings and small helpers |
| `src/FaborLens/Reading` | Finding text on screen: Windows OCR, Google Cloud Vision, language packs |
| `src/FaborLens/Translation` | The translators, fallback, usage metering and the on-device models |
| `src/FaborLens/Windows` | The main window, the overlay, the side panel, area selection and themes |
| `src/FaborLens/Assets` | The icon and splash images |
| `tests/FaborLens.Tests` | Automated tests |
| `installer`, `scripts` | The installer definition and the build scripts |

## Making a release

Pushing a version tag builds the installer on GitHub and publishes a release with it (see [docs/PUBLISHING.md](docs/PUBLISHING.md) for signing and winget):

    git tag v1.0.0
    git push origin v1.0.0

To build the same files on your own PC (needs Inno Setup 6, `winget install JRSoftware.InnoSetup`):

    powershell -ExecutionPolicy Bypass -File .\scripts\build-release.ps1 -Version 1.0.0

The files land in `dist`. Update `CHANGELOG.md` and the `Version` in `src/FaborLens/FaborLens.csproj` before tagging.

## Troubleshooting

If the app fails to start, the error is shown in a message box and written to `%LOCALAPPDATA%\FaborLens\crash.log`.

- **"No language to read with is installed"**: add one under Settings, "Languages to read".
- **A hotkey does nothing**: another app is using that combination. Pick a different one under Settings.
- **"Google is limiting requests from this PC"**: the free Google translator has cut you off for a while. Wait a few minutes, or add a Microsoft or DeepL key under Settings; with a second translator set up, the app switches to it by itself.
- **Nothing is translated**: check that "From" is right, or set it to Auto-detect. For stylised fonts, switch the reader to Google Cloud Vision.

## Licence

[MIT](LICENSE)

The on-device translator downloads [OPUS-MT](https://github.com/Helsinki-NLP/Opus-MT) models by the Language Technology Research Group at the University of Helsinki, licensed CC-BY 4.0, in the ONNX form published by Xenova on Hugging Face.

---

<sub>Built with Claude.</sub>
