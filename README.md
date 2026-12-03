<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/banner-dark.png">
  <img src="docs/readme/banner-light.png" alt="Toastie. Screenshots and screen recordings for Windows. Beside the name, Toastie's editor with a marked-up screenshot of Chowder.">
</picture>

Toastie captures your screen, lets you mark it up, and puts the result on the clipboard. It records the screen too, and lets you edit the recording afterwards. A toastie is a cheese toastie, and you say cheese for a photo.

**[Download for Windows](https://github.com/aogunwoolu/toastie/releases/latest)** &emsp; [Capturing](#capturing) &emsp; [After a capture](#after-a-capture) &emsp; [The editor](#the-editor) &emsp; [Recording and Studio](#recording-and-studio) &emsp; [Uploads](#uploads) &emsp; [Privacy](#privacy)

<br>

## Capturing

| | |
|---|---|
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>4</kbd> | Capture an area |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>3</kbd> | Capture the whole screen |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>5</kbd> | Open the capture bar, with every mode and option |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>6</kbd> | Record the screen, and stop |
| <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>2</kbd> | Copy text from the screen |

Every shortcut can be changed in Settings, and you can add ones for capturing a window and a scrolling page. They stay off <kbd>Win</kbd> <kbd>Shift</kbd> <kbd>S</kbd> and <kbd>Print Screen</kbd>, which Windows gives to Snipping Tool.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/overlay-dark.png">
  <img src="docs/readme/overlay-light.png" alt="Picking an area: the screen is frozen and dimmed, a two-tone crosshair runs through the pointer, and a magnifier shows the pixels, the coordinates and the colour under it.">
</picture>
<sub>The screen freezes while you pick, so menus and videos hold still. The magnifier shows the pixels, the coordinates and the colour under the pointer.</sub>

- **Drag** to select. Hold <kbd>Shift</kbd> to keep it square, or hold <kbd>Space</kbd> to move it while dragging.
- <kbd>Space</kbd> switches to picking a window, and <kbd>Tab</kbd> steps through windows.
- **Arrow keys** move the pointer 1 pixel (10 with <kbd>Shift</kbd>). Once there's a selection they move it, and <kbd>Ctrl</kbd> with the arrows resizes it.
- <kbd>C</kbd> copies the colour under the pointer, and the mouse wheel zooms the magnifier.
- <kbd>Enter</kbd> captures the whole screen. <kbd>Esc</kbd> cancels.

### The capture bar

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/bar-dark.png">
  <img src="docs/readme/bar-light.png" alt="The capture bar: Area, Window, Screen, Scrolling, Record, GIF and Text, then option icons for the timer, aspect ratio, cursor, freezing, desktop clutter, window background, microphone, system sound, camera and the save folder.">
</picture>
<sub>Every mode on the left, every option on the right. An option that's on is filled in ink.</sub>

The bar opens at the top of the screen you're on. The modes start a capture straight away; <kbd>1</kbd> to <kbd>7</kbd> pick one from the keyboard. The icons set the self-timer, an aspect ratio or fixed size, whether the cursor is included, whether the screen freezes, and whether desktop icons and wallpaper are hidden while you capture. Choices such as the timer show their value beside the icon.

**Window captures** can keep what's behind the window, or put it on a transparent background, a plain colour or your wallpaper, with an optional shadow. Toastie asks the window to draw itself, so other windows covering it don't show.

**Scrolling capture** scrolls the app under the area by itself and joins the screens into one tall image, with a preview beside the area that grows as it goes. If the page doesn't move down it tries sideways, for wide sheets. Fixed headers and footers are kept once.

<br>

## After a capture

<p>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/readme/thumbs-dark.png">
    <img src="docs/readme/thumbs-light.png" width="49%" alt="Three thumbnails stacked in the bottom-left corner, each with copy, save, edit, pin and close buttons.">
  </picture>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/readme/flyout-dark.png">
    <img src="docs/readme/flyout-light.png" width="49%" alt="The tray menu: today's captures, the four most recent as small pictures, every capture mode with its shortcut, and the captures folder, history, settings and quit.">
  </picture>
</p>
<sub>Left: thumbnails stack in the corner and follow you between monitors. Right: the tray menu, with your recent captures.</sub>

A thumbnail appears in the bottom-left corner of the screen you're working on and stays until you close it. Up to four stack up.

- **Drag** it into Slack, an email or any app. A copy follows the pointer, and the thumbnail closes once you drop it (Settings can keep it instead).
- <kbd>Ctrl</kbd> <kbd>C</kbd> copies, <kbd>Ctrl</kbd> <kbd>S</kbd> saves, <kbd>E</kbd> edits, <kbd>P</kbd> pins it to the screen, <kbd>U</kbd> uploads, <kbd>Esc</kbd> closes.
- Closed one by mistake? **Bring back the last thumbnail** in the tray menu.

**Pins** float above every window. Scroll to zoom, <kbd>Ctrl</kbd> and scroll to change opacity, arrow keys to nudge. Press <kbd>L</kbd> to lock one so clicks go through it to the app underneath, and unlock it from the tray menu.

Every capture is also kept in the **capture history** for 30 days, or as long as you choose, whether you saved it or not.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/history-dark.png">
  <img src="docs/readme/history-light.png" alt="Capture history: cards for each screenshot and recording with the time and size, filters for screenshots and recordings, and keyboard hints along the bottom.">
</picture>

<br>

## The editor

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/editor-dark.png">
  <img src="docs/readme/editor-light.png" alt="The editor with a screenshot of Chowder: the heading highlighted, the switch boxed and numbered, a curved arrow pointing at the laptop with a label, and the monitor names pixelated.">
</picture>
<sub>A highlight that snaps to the line of text, a box and step numbers, a curved arrow with a label, and pixelation over the monitor names.</sub>

Arrows (straight, curved, two-ended and tapered), rectangles, ellipses, lines, a pen that smooths what you draw, text in seven styles, a highlighter that takes the height of the line of text you drag along, step numbers, blur and pixelate, a spotlight that dims everything else, a magnifier, and crop.

Each tool takes a single letter (<kbd>A</kbd> arrow, <kbd>T</kbd> text, <kbd>B</kbd> blur and so on) and remembers the colour and size you last used with it. Everything stays editable: select a mark to move it, resize it or change its colour. Colours come from Toastie's own picker, which remembers your recent ones.

- **Hide private details** finds email addresses, card numbers, IP addresses and API keys with on-device text recognition, and offers to pixelate them. It never hides anything without asking.
- Drag more images onto the canvas to combine captures.
- **Save a copy** can save a `.toastie` project, which keeps the marks editable when you open it again.

### Backgrounds

<img src="docs/readme/gradients.gif" alt="The same marked-up screenshot on each of Toastie's nine gradient backgrounds in turn: Dusk, Sea glass, Ember, Moss, Sand, Peach, Slate, Citrus and Graphite.">
<sub>The nine gradients, made by Toastie's own editor.</sub>

**Background** wraps the picture in padding and rounded corners, on a colour, a gradient or an image, at a ratio such as 16:9 or 1:1, for docs and posts. The gradients have a fine grain so they don't band, which you can turn off, and you can make your own from two to four colours. **Balance** leaves more room on the lighter side of a screenshot so it looks centred.

<br>

## Recording and Studio

Record an area, a window or a whole screen as MP4 or GIF, with your microphone, the system's sound and your camera. A bar under the area shows the time and has pause, restart, delete, microphone and camera buttons, and Stop. The bar isn't recorded.

The screen, each sound and the camera are recorded separately, along with where the pointer went and what you clicked. The finished video is made from those, so you can still change any of them afterwards in Studio.

<img src="docs/readme/studio.gif" alt="A recording on the Dusk gradient with rounded corners, zooming in towards the laptop and back out, made by Studio's export.">
<sub>A three-second recording, put on a gradient and zoomed in Studio, exported as a GIF.</sub>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/studio-dark.png">
  <img src="docs/readme/studio-light.png" alt="Studio: the preview on a gradient, the transport with the timecode, the timeline with frame thumbnails and a zoom, and the inspector with background, frame and cursor settings.">
</picture>

- <kbd>I</kbd> and <kbd>O</kbd> set where it starts and ends. <kbd>S</kbd> splits at the playhead; select a part and press <kbd>Delete</kbd> to cut it, or again to put it back.
- <kbd>Z</kbd> adds a zoom. Or turn on **Zoom on clicks** and Toastie zooms in around your clicks, following the pointer.
- Put the recording on a colour, one of the gradients or an image, with padding, rounded corners and a shadow, as landscape, square or vertical video.
- Change the pointer's size, smooth its movement, show clicks, and add a short trail when it moves fast.
- Move or resize the camera, make it round or square, or hide it.
- Turn the system sound and the microphone up or down separately.
- <kbd>Ctrl</kbd> <kbd>E</kbd> exports MP4 at 1080p, 720p or the original size, or a GIF.

Keystrokes, when they're turned on, show only shortcuts and special keys such as <kbd>Enter</kbd>. What you type is never recorded.

<br>

## Text and QR codes

<kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>2</kbd>, then drag over any text: it's read with Windows' own text recognition and copied. QR codes are read too. Both run on your PC, in the languages installed in Windows (Settings, Time and language, Language).

## Uploads

Choose a service in Settings and the thumbnail gets an upload button. The link is copied when it's done. Nothing is uploaded unless you press it.

- **No account needed:** Catbox, Litterbox (temporary), 0x0.st.
- **With an account or key:** Imgur, Pixeldrain, Dropbox.
- **Your own storage:** Amazon S3 and S3-compatible storage (Cloudflare R2, Backblaze B2, Wasabi, MinIO, DigitalOcean Spaces), Nextcloud and ownCloud, any WebDAV server (Seafile, Synology), FTP and FTPS, SFTP.
- **Self-hosted servers:** Immich (adds the capture to your library and makes a share link), Zipline, Chibisafe, and anything with a ShareX custom uploader (`.sxcu`) file.
- **Synced folders:** OneDrive, Google Drive or iCloud for Windows. The capture is copied in and your sync app does the rest.

Passwords and keys are encrypted for your Windows account before they're saved.

## Privacy

- Captures stay on your PC unless you upload them.
- Toastie's own windows (the capture bar, thumbnails, recording bar) are kept out of every screenshot and recording, including other apps'.
- The only other network request is a daily check with GitHub for a newer version, which you can turn off in Settings.

## Settings

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/settings-dark.png">
  <img src="docs/readme/settings-light.png" width="520" alt="Toastie settings: shortcuts as buttons you click and then press keys for, and switches for what happens after a capture.">
</picture>

Click a shortcut and press the keys you want. `Toastie.exe --settings` opens Settings directly, and `Toastie.exe file.toastie` opens a saved project.

## Known limits

- Recording copies the screen with GDI. A large 4K area at 60 fps can drop frames; 30 fps is reliable.
- Windows has no public way for an app to turn on Do Not Disturb, so Toastie can't silence notifications while you record. Turn it on from the notification centre first.
- Some apps that draw only on the GPU come out black when asked to draw themselves for a window capture. Toastie then falls back to what's on screen.
- Shortcuts are logged during every recording, so you can turn keystrokes on in Studio afterwards. Apps running as administrator don't pass their keys or clicks to Toastie unless Toastie runs as administrator too.

## Install

Download the latest build from [Releases](https://github.com/aogunwoolu/toastie/releases):

- `Toastie-x.y.z.exe` needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- `Toastie-x.y.z-standalone.zip` runs without installing anything else.

Run it. It lives in the tray and starts with Windows; you can turn that off in Settings.

## Build

Requires the .NET 10 SDK on Windows 10 (2004 or later) or Windows 11.

```powershell
dotnet build src/Toastie
dotnet publish src/Toastie -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The icons are drawn by `tools/make-icons.ps1`. The design rules every window follows are in [docs/DESIGN.md](docs/DESIGN.md). The pictures in this README are real captures made with Toastie's debug build and its own editor and Studio.

Debug builds read a few environment variables for working on the UI without touching your real data: `TOASTIE_DATA` (a separate data folder; a copy started with it runs beside your normal one), `TOASTIE_PREVIEW` (`editor`, `studio`, `settings`, `history`, `bar`, `flyout`, `area`, `thumbs` or `record` opens that part on start), `TOASTIE_PREVIEW_THEME` (`light` or `dark`) and `TOASTIE_SHOW_IN_CAPTURES=1` (lets screenshots see Toastie's own windows).

## The family

Toastie is one of three small Windows apps made the same way. [Brisket](https://github.com/aogunwoolu/brisket) keeps everything you copy. [Chowder](https://github.com/aogunwoolu/chowder) keeps your laptop running with the lid closed. They share one look: ink on paper, hairline borders, a dotted canvas and plain words.

## Licence

MIT. See [LICENSE](LICENSE).
