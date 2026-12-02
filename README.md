<img src="docs/icon.png" width="72" alt="Toastie icon: a slice of toast cut corner to corner, on a black tile">

# Toastie

A screenshot and screen recording app for Windows. It captures your screen, lets you mark it up, and puts the result on the clipboard. (A toastie is a cheese toastie, and you say cheese for a photo.)

## Capturing

| Shortcut | Does |
|---|---|
| **Ctrl+Shift+4** | Capture an area |
| **Ctrl+Shift+3** | Capture the whole screen |
| **Ctrl+Shift+5** | Open the capture bar, with every mode and option |
| **Ctrl+Shift+6** | Record the screen, and stop |
| **Ctrl+Shift+2** | Copy text from the screen |

Every shortcut can be changed in Settings, and you can add ones for capturing a window and a scrolling page. They stay off Win+Shift+S and Print Screen, which Windows gives to Snipping Tool.

While you pick an area the screen is frozen, so menus and videos hold still. A magnifier shows the pixels, the coordinates and the colour under the pointer.

- **Drag** to select. Hold **Shift** to keep it square, or hold **Space** to move it while dragging.
- **Space** switches to picking a window. **Tab** steps through windows.
- **Arrow keys** move the pointer 1 pixel (10 with **Shift**). Once there's a selection they move it, and **Ctrl+arrows** resize it.
- **C** copies the colour under the pointer. The mouse wheel zooms the magnifier.
- **Enter** captures the whole screen. **Esc** cancels.

The capture bar's icons set the timer, an aspect ratio or fixed size, whether the cursor is included, whether the screen freezes, and whether desktop icons and wallpaper are hidden while you capture.

**Window captures** can keep what's behind the window, or put it on a transparent background, a plain colour or your wallpaper, with an optional shadow. Toastie asks the window to draw itself, so other windows covering it don't show.

**Scrolling capture** scrolls the app under the area by itself and joins the screens into one tall image. If the page doesn't move down it tries sideways, for wide sheets. Fixed headers and footers are kept once.

## After a capture

A thumbnail appears in the bottom-left corner of the screen you're working on, and stays until you close it. Up to four stack up, and they follow you to another monitor.

- **Drag** it into Slack, an email or any app.
- **Ctrl+C** copies, **Ctrl+S** saves, **E** edits, **P** pins it to the screen, **U** uploads, **Esc** closes.
- Closed one by mistake? **Bring back the last thumbnail** in the tray menu.

Every capture is also kept in the **capture history** for 30 days (or as long as you choose), saved to your folder or not.

**Pins** float above every window. Scroll to zoom, Ctrl+scroll to change opacity, arrow keys to nudge. Press **L** to lock one so clicks go through it to the app underneath; unlock from the tray menu.

## The editor

Arrows (straight, curved, two-ended and tapered), rectangles, ellipses, lines, a pen that smooths what you draw, text in seven styles, a highlighter that snaps to the height of the line of text you drag along, step numbers, blur and pixelate, a spotlight that dims everything else, a magnifier, and crop.

Each tool takes a single letter (**A** arrow, **T** text, **B** blur and so on) and remembers the colour and size you last used with it. Everything stays editable: select a mark to move it, resize it or change its colour.

- **Hide private details** finds email addresses, card numbers, IP addresses and API keys with on-device text recognition, and offers to pixelate them. It never hides anything without asking.
- **Background** wraps the picture in padding and rounded corners on a colour, a gradient or an image, at a ratio such as 16:9 or 1:1, for docs and posts. **Balance** leaves more room on the lighter side so it looks centred.
- Drag more images onto the canvas to combine captures.
- **Save a copy** can save a `.toastie` project, which keeps the marks editable when you open it again.

## Recording

Record an area, a window or a whole screen as MP4 or GIF, with your microphone, the system's sound and your camera. A bar under the area shows the time and has pause, restart, delete, microphone and camera buttons, and Stop. It isn't recorded.

The screen, each sound and the camera are recorded separately, along with where the pointer went and what you clicked. The finished video is made from those, so you can still change them afterwards in Studio.

Keystrokes, when they're turned on, show only shortcuts and special keys such as Enter. What you type is never recorded.

## Studio

Opens a recording to trim and edit it.

- **I** and **O** set where it starts and ends. **S** splits at the playhead; select a part and press **Delete** to cut it, or again to put it back.
- **Z** adds a zoom. Or turn on **Zoom on clicks** and Toastie zooms in around your clicks, following the pointer.
- Put the recording on a colour, one of nine gradients or an image, with padding, rounded corners and a shadow, as landscape, square or vertical video.
- Change the pointer's size, smooth its movement, show clicks, and add a short trail when it moves fast.
- Move or resize the camera, make it round or square, or hide it.
- Turn the system sound and the microphone up or down separately.
- **Ctrl+E** exports MP4 at 1080p, 720p or the original size, or a GIF.

## Text and QR codes

**Ctrl+Shift+2**, then drag over any text: it's read with Windows' own text recognition and copied. QR codes are read too. Both run on your PC. Text recognition reads the languages installed in Windows (Settings, Time and language, Language).

## Uploads

Choose a service in Settings and the thumbnail gets an upload button; the link is copied when it's done. Nothing is uploaded unless you press it.

- **No account needed:** Catbox, Litterbox (temporary), 0x0.st.
- **With an account or key:** Imgur, Pixeldrain, Dropbox.
- **Your own storage:** Amazon S3 and S3-compatible storage (Cloudflare R2, Backblaze B2, Wasabi, MinIO, DigitalOcean Spaces), Nextcloud and ownCloud, any WebDAV server (Seafile, Synology), FTP and FTPS, SFTP.
- **Self-hosted servers:** Immich (adds the capture to your library and makes a share link), Zipline, Chibisafe, and anything with a ShareX custom uploader (`.sxcu`) file.
- **Synced folders:** OneDrive, Google Drive or iCloud for Windows. The capture is copied in and your sync app does the rest.

Passwords and keys are encrypted for your Windows account before they're saved.

## Privacy

- Captures stay on your PC unless you upload them.
- Toastie's own windows (the capture bar, thumbnails, recording bar) are kept out of every screenshot and recording, Windows' and other apps' included.
- The only other network request is a daily check with GitHub for a newer version, which you can turn off in Settings.

## Known limits

- Recording copies the screen with GDI. A large 4K area at 60 fps can drop frames; 30 fps is reliable.
- Windows has no public way for an app to turn on Do Not Disturb, so Toastie can't silence notifications while you record. Turn it on from the notification centre first.
- Some apps that draw only on the GPU come out black when asked to draw themselves for a window capture. Toastie then falls back to what's on screen.
- Shortcuts are logged during every recording, so you can turn keystrokes on in Studio afterwards. Apps running as administrator don't pass their keys or clicks to Toastie unless Toastie runs as administrator too.

## Install

Download the latest build from [Releases](https://github.com/aogunwoolu/toastie/releases):

- `Toastie-x.y.z.exe` needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- `Toastie-x.y.z-standalone.zip` runs without installing anything else.

Run it. It lives in the tray and starts with Windows; you can turn that off in Settings. `Toastie.exe --settings` opens Settings directly, and `Toastie.exe file.toastie` opens a saved project.

## Build

Requires the .NET 10 SDK on Windows 10 (2004 or later) or Windows 11.

```powershell
dotnet build src/Toastie
dotnet publish src/Toastie -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The icons are drawn by `tools/make-icons.ps1`. The design rules every window follows are in [docs/DESIGN.md](docs/DESIGN.md).

Debug builds read a few environment variables for working on the UI without touching your real data: `TOASTIE_DATA` (a separate data folder; a copy started with it runs beside your normal one), `TOASTIE_PREVIEW` (`editor`, `studio`, `settings`, `history`, `bar`, `flyout`, `area` or `record` opens that part on start), `TOASTIE_PREVIEW_THEME` (`light` or `dark`) and `TOASTIE_SHOW_IN_CAPTURES=1` (lets screenshots see Toastie's own windows).

## Licence

MIT. See [LICENSE](LICENSE).
