# Microsoft Store listing: Toastie

Text for Partner Center. The package comes from `make-msix.ps1`.

## Properties

- **Category:** Productivity (subcategory: none). Secondary: Photo & video.
- **Privacy policy:** https://buffet-apps.vercel.app/privacy.html
- **Website:** https://buffet-apps.vercel.app/toastie.html
- **Support:** https://github.com/aogunwoolu/toastie/issues
- **Pricing:** Free

## Store listing (English, United States)

**Product name:** Toastie

**Short description:**
Screenshots and screen recording the Mac way: Ctrl+Shift+4 for an area, a thumbnail that waits in the corner, and an editor for marking it up.

**Description:**
Toastie captures your screen, lets you mark it up, and puts the result on the clipboard. It records the screen too, and lets you edit the recording afterwards.

Press Ctrl+Shift+4 and drag to capture an area. The screen freezes while you pick, so menus and videos hold still, and a magnifier shows the pixels and the colour under the pointer. Ctrl+Shift+3 captures the whole screen and Ctrl+Shift+5 opens the capture bar with every mode and option: window, scrolling page, recording, GIF and copying text off the screen.

After a capture, a thumbnail waits in the corner. Drag it into another app, or open the editor to add arrows, boxes, numbered steps, highlights and text, blur private details, or crop. Recordings open in Studio, where you can cut, zoom and put them on a background before exporting an MP4 or GIF.

Every shortcut can be changed, and none of them take over Win+Shift+S or Print Screen. Toastie has no account and no analytics; captures stay on your PC unless you choose an upload service.

**Features:**
- Capture an area, a window, the whole screen or a scrolling page
- A frozen screen and a magnifier while you pick
- A thumbnail in the corner to drag, copy, save or edit
- Arrows, boxes, numbered steps, highlights, text, blur and crop
- Record the screen with sound, the microphone and the camera
- Cut, zoom and add a background to recordings in Studio
- Export MP4 or GIF
- Copy text from anywhere on the screen
- Capture history, kept for as long as you choose

**Search terms:** screenshot, snipping tool, screen recorder, markup, annotate, gif, capture

**Screenshots:** `2-toastie.png` from the Discord post (2160x1440), plus `docs/readme/editor-light.png`, `overlay-light.png` and `studio-light.png`.

## Notes for certification

Toastie is a WPF desktop app packaged as MSIX.
- **runFullTrust:** it's a desktop app; it registers global hotkeys (Ctrl+Shift+3/4/5) and captures the screen.
- **unvirtualizedResources:** captures and the capture history are files that people drag from Toastie into other apps and open in Explorer, so they have to be written to the real AppData and Pictures folders, not a private copy.
- **microphone, webcam:** screen recordings can include the microphone and a camera overlay, only when the user turns them on.

To try it: press Ctrl+Shift+4 and drag over part of the screen. A thumbnail appears in the bottom-left corner; click the pencil to open the editor.
