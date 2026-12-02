# Toastie design

This is the visual and interaction spec for every Toastie window, bar and string. Toastie is a screenshot and screen recording app for Windows. It is the third app in a family with Chowder and Brisket and has to look like it came from the same hands: monochrome ink on paper, hairline borders, a dotted canvas, plain words.

Every UI task checks its work against this file. If a rule here turns out to be wrong for a real screen, change this file in the same pull request and say why.

1. [House style (from siblings)](#1-house-style-from-siblings)
2. [Research and sources](#2-research-and-sources)
3. [AI-tell blacklist](#3-ai-tell-blacklist)
4. [Toastie tokens and components](#4-toastie-tokens-and-components)
5. [Screen layouts](#5-screen-layouts)
6. [Copy guide](#6-copy-guide)
7. [Checklist for UI pull requests](#7-checklist-for-ui-pull-requests)
8. [Changes since the first draft](#8-changes-since-the-first-draft)

---

## 1. House style (from siblings)

Read on 1 December 2026 from `brisket/src/Brisket` and `chowder/src/Chowder`: `Palette.cs`, `Styles.xaml`, `TrayFlyout.xaml`, `SettingsWindow.xaml` (Chowder keeps its settings in `MainWindow.xaml`), `ShelfWindow.xaml`, `StackPill.xaml`, `EditorWindow.xaml`, `App.xaml`, `TrayFlyout.xaml.cs`, `StackPill.xaml.cs`, both `README.md` files and both `tools/make-icons.ps1`. Chowder has no shelf, pill or separate settings window. Where the two apps differ, Brisket is the reference.

### 1.1 Palette

Six brushes, set by `Palette.Apply` from the Windows app theme. Toastie uses these values unchanged.

| Token | Light | Dark | Used for in the siblings |
|---|---|---|---|
| `Paper` | `#F4F4F4` | `#121212` | Window backgrounds (Settings, editor, Chowder's main window); hover fill on menu rows; insets behind code and images on cards |
| `Surface` | `#FFFFFF` | `#1A1A1A` | Groups, flyouts, cards, the paste-stack pill, popups; text and knob colour on `Ink` fills |
| `Line` | `#E2E2E2` | `#2C2C2C` | 1px borders and dividers; hover fill on tool and quiet buttons; pressed fill on menu rows |
| `Ink` | `#111111` | `#F2F2F2` | Main text; checked switch track; `Solid` button fill; selected card and tab marks; focus rings |
| `Ink2` | `#5E5E5E` | `#A6A6A6` | Hints, section labels, values, summaries, unselected tab and chip text |
| `Ink3` | `#8C8C8C` | `#6E6E6E` | Shortcut notes, version text, unchecked switch track, hover borders, the pill's border |

Canvas brushes, also from `Palette.cs`:

| Brush | Light | Dark | Shape |
|---|---|---|---|
| `DotCanvas` | background `#FAFAFA`, dot `#D3D3D3` | background `#0D0D0D`, dot `#2E2E2E` | One dot of radius 1.1px centred in each 18px cell. A tiled `DrawingBrush`, frozen and cached, so the compositor draws it for free |
| `CanvasFade` | edge `#FAFAFA` | edge `#000000` | Radial vignette over the dots. Centre 0.5,0.5, radius 0.62. Stops: alpha 0 at 0.42, alpha 150 at 0.78, alpha 255 at 1.0 |
| `ShelfFade` | edge `#FAFAFA` | edge `#000000` | Linear, top left to bottom right. Stops: alpha 0 at 0.25, alpha 130 at 0.65, alpha 245 at 1.0. Brisket's shelf only |

Differences between the siblings, and what Toastie does about them:

- Chowder's `CanvasFade` is softer (radius 0.72; alpha 0 at 0.6, 60 at 0.85, 150 at 1.0) and Chowder has no `ShelfFade`. Toastie copies Brisket's `Palette.cs`.
- Both apps read `CHOWDER_PREVIEW_THEME` in Debug builds (Brisket copied the name with the file). Toastie reads `TOASTIE_PREVIEW_THEME`. Apart from the namespace, that is the only line of `Palette.cs` that changes.
- `Styles.xaml` repeats the light values as design-time defaults. Keep them in step with `Palette.cs`.

The one place a sibling puts colour in its chrome is Brisket's pinboards: `PinboardStore.Colors` is `#8A8A8A`, `#C0563F`, `#C9933A`, `#5E8F5A`, `#4C7BA8`, `#8A64A8`, shown as an 8px dot beside a pinboard the user has coloured. Colour marks content the user labelled. It never marks the app's own state. Toastie follows the same rule (section 4.2).

### 1.2 Light, dark and stock controls

- `App.xaml` sets `ThemeMode="System"`. `Palette.Apply` then sets `Application.Current.ThemeMode` to `Dark` or `Light` from `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`, so the stock Windows 11 (Fluent) controls match the palette.
- Stock controls stay stock: `ComboBox`, `ContextMenu`, `TextBox`, `ScrollViewer`, `Hyperlink`. Custom templates only exist where the family has its own look (switch, menu rows, buttons, chips, tabs, cards).
- Brushes are always `{DynamicResource ...}` so a theme change repaints. Styles are `{StaticResource ...}`.

### 1.3 Type

Neither app sets `FontFamily`, so text uses the Windows UI font that WPF and the Fluent theme supply. The only named families are:

- `Glyphs`: `Segoe Fluent Icons, Segoe MDL2 Assets` (Brisket's shelf and editor).
- `Mono`: `Cascadia Mono, Consolas, Courier New` (code previews and colour values on shelf cards).

| Size | Weight | Colour | Where |
|---|---|---|---|
| 24 | SemiBold | Ink | Settings heading; Chowder's window headline |
| 20 | SemiBold | Ink | Editor header title |
| 15 | SemiBold | Ink | Tray flyout title (Brisket) and headline (Chowder) |
| 14 | Regular | Ink | `RowTitle`; editor text; empty-state line |
| 14 | Regular | Ink2 | `RowValue` (right-aligned, tabular numerals); summary under a window heading |
| 13 | Regular | Ink | Menu rows, buttons, flyout switch label, card text, search box |
| 13 | SemiBold | Ink2 | `SectionLabel` above each group; the pill heading uses it in Ink |
| 12 | Regular | Ink2 | `RowHint`; header summaries; chips |
| 12 | Regular | Ink3 | Shortcut notes in menu rows; keyboard-hint footers; version line |
| 11 to 11.5 | Regular | Ink2 or Ink3 | Card meta (time, kind, size); code previews in `Mono` |

Numbers that change in place (counts, times, sizes) set `Typography.NumeralAlignment="Tabular"`.

### 1.4 Surfaces, borders and shape

- Windows sit on `Paper`. Content sits in `Group` borders: `Surface`, 1px `Line`, `CornerRadius` 6, no shadow, never nested. The comment in `Styles.xaml` says it best: "One surface per group, like Windows Settings. Hairline border, no shadow, no nesting."
- Rows inside a group are split by `Divider` (a 1px `Line` rectangle), not by gaps or extra boxes.
- Borderless windows (tray flyout, paste-stack pill) use a `Surface` background and a 1px border: `Line` for the flyout, which is anchored to the tray, and `Ink3` for the pill, which floats over other apps. Both ask Windows 11 for rounded corners with `DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, 2 /* DWMWCP_ROUND */)`.
- Neither app uses `DropShadowEffect`, `BlurEffect`, `AllowsTransparency`, Mica or Acrylic.
- Radius scale: 4 (menu rows, insets inside cards), 6 (groups, buttons, tabs, find bar), 8 (shelf cards, the editor's text area). Fully round only for the switch track (10) and chips and toggles (12).

### 1.5 Components

| Component | Spec |
|---|---|
| `Switch` (CheckBox) | Track 40x20, radius 10, 1.5px border. Off: transparent track, `Ink3` border, 12px `Ink2` knob 4px from the left. On: `Ink` track and border, `Surface` knob, knob slides 20px. Hover while off: border `Ink2`, knob `Ink`. Keyboard focus: 46x26 ring, radius 13, 2px `Ink`. Disabled: opacity 0.45 |
| `MenuRow` (flyout) | Transparent, radius 4, padding 10,8, margin 6,1, text 13 `Ink`. Hover `Paper`, pressed `Line`. Chowder also fills `Paper` on keyboard focus; Brisket doesn't. A right-aligned note (shortcut or state) in 12 `Ink3` |
| `Quiet` (Settings, editor) | Transparent, 1px `Line` border, radius 6, padding 10,4 (Settings) or 12,6 (editor), text 13 `Ink`. Hover border `Ink3` |
| `Quiet` (shelf) | Borderless, radius 6, padding 8,5, text 13 `Ink2`. Hover fill `Line` |
| `Solid` | `Ink` fill, radius 6, padding 12,6 to 14,6, text 13 `Surface`. Hover opacity 0.85. One per view, the main action |
| `Tool` (editor) | Borderless, radius 6, padding 10,6, text 13 `Ink`, optional 12 to 13px glyph. Hover fill `Line`. Drop-down chevron is glyph `E70D` at 9px |
| `Toggle` / `Chip` | Pill, radius 12, 1px `Line`, padding 10,4, text 12 `Ink2`. Hover border `Ink3`. On: `Ink` fill, `Surface` text |
| Tab (shelf pinboards) | Transparent, radius 6, padding 10,6, text 13 SemiBold `Ink2`. Hover fill `Line`. Selected: `Ink` text and a 2px `Ink` underline |
| Card (shelf) | 236x226, radius 8, `Surface`, 1px `Line`. Header row 38 (16px app icon, app name 12 SemiBold, time 11 `Ink3`), body, footer row 30. Hover border `Ink3`; selected 2px `Ink` |
| Pill (`StackPill`) | Sizes to content, margin 14,9,8,9. Heading 13 SemiBold `Ink`, detail 12 `Ink2`, max 360 wide, trimmed. "Stop" button on the right, hover fill `Line` |
| Section header | `DotCanvas` with `CanvasFade` on top, a title and a one-line summary at the left, then a 1px `Line` rule. 64 tall in Brisket's flyout, 70 in its editor, 128 in Chowder's flyout (with the mini laptop) |

### 1.6 Layout and spacing

- **Settings window:** 500x760, minimum 440x420, centred on screen, `Paper`, one scrolling column. Content margin 24,14,24,28. Heading "Settings" at 24, summary at 14 `Ink2` 6px below. `SectionLabel` margin 2,26,0,8. Each row: grid margin 16,12,14,12, title and hint on the left with 16 to the control, control on the right (switch, combo box 96 to 150 wide, or `Quiet` button). Version line at 12 after the last group.
- **Tray flyout:** 290 (Brisket) or 300 (Chowder) wide, height from content, `WindowStyle="None"`, not resizable, not in the taskbar, topmost. Header on the dot canvas, rules between sections, menu list margin 0,5,0,6. Placed centred on the tray click, 12px above it, and kept 12px inside the work area. Closes when it loses focus or on Esc.
- **Paste-stack pill:** bottom centre of the work area, 20px up. `ShowActivated="False"` so it never takes focus from the app you're typing in.
- **Shelf:** full screen width, 352 tall, whole window on `DotCanvas` with `ShelfFade`. 20px side margins, 12px between cards, a footer of keyboard hints in 12 `Ink3`, hints separated by three spaces.
- **Editor:** 960x660, minimum 620x380. Dot-canvas header 70 tall, a row of tools, the text in an 8-radius `Surface` box, actions at the bottom right with the `Solid` one last.

### 1.7 Motion

- Switch knob: 20px over `0:0:0.12`, `CubicEase` `EaseOut`, both ways.
- Shelf opening: its root slides up 24px in 110 ms, `CubicEase` `EaseOut`.
- Nothing else moves. Disabled controls drop to opacity 0.45.

### 1.8 Icons

- **App icon** (`make-icons.ps1`): a black tile, fill `#0E0E0E` (14,14,14), inset 3% of the size (at least 0.5px), corner radius 11.5% of the size, with a hairline edge in `#3A3A3A` (58,58,58) at `max(1, size/128)` so the tile still reads on a black taskbar. The glyph is `#F5F5F5`, about 66 to 70% of the tile, drawn on its own layer with gaps cut back to transparent (`CompositingMode = SourceCopy`) so the tile shows through the cuts. Written as an `.ico` at 16, 24, 32, 48, 64, 128 and 256, plus `docs/icon.png` at 256 for the README.
- **Tray icons:** the glyph alone, white `#FFFFFF` and black `#121212`, each in an "on" state and an "off" state drawn at alpha 115 (dimmed), at 16, 20, 24, 32, 40 and 48. A contact sheet (dark half, light half) is written for checking the small sizes by eye.
- **In-app glyphs:** Segoe Fluent Icons through the `Glyphs` resource: `E710` add, `E70D` chevron down, `E721` search, `E7A7` undo, `E7A6` redo, `E8A5` document. Sizes 26 (file card), 12 to 13 (tools), 9 (chevrons). Every glyph-only button has a tooltip and an `AutomationProperties.Name`.

### 1.9 Copy

Sentence case, plain English, second person, short. Menu rows are verb phrases ("Open the shelf", "Start a paste stack", "Keep awake for 1 hour"). Hints are full sentences that say what happens ("Turn off to pause. Nothing is recorded while it's off."). Units are short with a space ("5 s", "30 min", "10%"). British spelling ("Colours", "Licence"). Section 6 has the full guide.

---

## 2. Research and sources

### 2.1 How this was researched

Web search and page reads on 1 December 2026. Product pages and reviews describe versions that change, so where sources disagreed the vendor's own page was preferred. The three AI-tell lists in section 3 were read in full; the product notes come from search results and the pages they quote. One page (the Impeccable anti-patterns page on Mintlify) returned HTTP 410 and was not used. Mobbin was not used: its library needs an account and is mostly mobile and web apps. Dribbble searches found very little that is specific to capture overlays; the one useful case study is cited. Reddit was not used.

### 2.2 What the tools do, and what Toastie takes

| Tool | What it does that matters here | Toastie takes | Toastie leaves |
|---|---|---|---|
| CleanShot X [1-5] | **Quick Access Overlay:** a small thumbnail in a screen corner after every capture, with copy, save, annotate and upload, and keys for each (Cmd+C, Cmd+S, Cmd+W, Cmd+E). **All-In-One:** one shortcut opens a floating chooser for every capture mode, with a fixed size and aspect-ratio lock. **Pin:** always on top, adjustable size and opacity (two-finger scroll), and a **Lock Mode** that lets clicks through to the app underneath. **Annotate:** highlight or hide parts, drag another capture in to combine them. **Studio Mode** (5.0): a timeline editor after recording, cut anywhere, smooth the cursor, change keystroke and camera overlays after the fact. Recording to video or GIF, with camera and keystrokes | The corner thumbnail; one shortcut for every mode; pins with lock and opacity; an editor that accepts more images; a timeline editor after recording where cursor, keystroke and camera settings can still be changed | Its macOS look (vibrancy, menu bar). Toastie's chrome is the family's monochrome, not CleanShot's materials |
| Shottr [6-8] | Pixel-level zoom; colour picking (a pixel, text colour, or the average of an area); a pixel ruler nudged with the arrow keys; OCR and QR reading; scrolling capture; a magnifier callout as an annotation tool (1.9); several captures on one canvas | The loupe with coordinates and the hex value under the cursor; arrow-key nudging; C to copy the colour; the magnifier callout as an editor tool | Nothing in particular; its chrome is macOS-native |
| ShareX [9] | Region capture with a "background dim strength" option; a cross at the centre of a region; mouse wheel toggles the magnifier; a frozen region mode and a live ("transparent") one; restricting the overlay to the active monitor for frame rate | A frozen screen by default with a live option; one overlay window per monitor; mouse wheel changes the loupe zoom | The dim-strength setting (Toastie uses one value, chosen for contrast in section 4.2) and ShareX's dense settings screens |
| Snagit [10-12] | A customisable editor toolbar; Quick Styles and favourites for annotation styles; trimming and cutting video | Each tool remembers the last style you used with it, a light version of Quick Styles | Toolbar customisation and style galleries. One fixed toolbar is easier to learn and to document |
| Xnapper [13-15] | Balanced padding around a screenshot, a background picked for you, rounded corners and shadow, and on-device detection that hides emails, card numbers, IP addresses and API keys | Balanced padding in Studio's frame options; on-device detection of private details offered as a suggestion you confirm | Gradient background presets and default drop shadows (section 3, items 1 and 5) |
| Windows Snipping Tool [16-17] | A Fluent capture toolbar at the top centre; one bar for screenshots and recordings since 2023; Win+Shift+S and Win+Shift+R open it, and Print Screen does too by default | The capture bar at the top centre, where Windows users already look; one bar for both kinds of capture | Its shortcuts. Toastie doesn't claim Win+Shift+S, Win+Shift+R or Print Screen by default |
| Dribbble / Contra [18] | Eugene Dobrik's "Video Editor & Screen Capture" case study: a compact bottom toolbar while recording (pause, stop, annotate) that carries over into the editor. Most other shots in this space are dark dashboards with gradient accents | The recording bar's controls reappear in the same order in Studio's transport | The gradient-dashboard look |
| Microsoft guidance [19-21] | Segoe Fluent Icons has over 1,000 monoline glyphs drawn with a 1 epx stroke, with metrics that match SVG workflows. Windows layouts use a 40x40 epx target, or 32 epx "compact" sizing meant for pointer input | Segoe Fluent Icons as the icon set; 32px compact targets for pointer-first bars | Touch-first 40px bars (Toastie is pointer- and keyboard-first) |
| WCAG 2.2 [22] | 2.5.8 Target Size (Minimum): 24x24 CSS px, or enough spacing | 32px targets clear it with room | |

Patterns Toastie adopts, in one list:

1. A thumbnail in the corner after every capture, with its actions always visible.
2. One floating capture bar for every mode, opened by one shortcut.
3. A frozen screen while you select, with a loupe that shows pixels, coordinates and the colour under the cursor.
4. Keyboard nudging of the crosshair and the selection, 1px at a time.
5. Pins that stay on top, change opacity, and can be locked so clicks pass through.
6. A compact floating bar while recording, kept out of the recording.
7. A timeline editor after recording, with preview, inspector and timeline.
8. Per-tool remembered styles in the editor.
9. Private details found on the PC and offered for hiding, never hidden silently.

### 2.3 Sources

1. CleanShot X, All features. <https://cleanshot.com/features>
2. CleanShot X changelog. <https://cleanshot.com/changelog>
3. iMore, "CleanShot X gains new keyboard shortcuts, Quick Access Overlay and more". <https://www.imore.com/cleanshot-x-gains-new-keyboard-shortcuts-quick-access-overlay-more>
4. Podfeet, "I'm Addicted to Screenshot Apps". <https://www.podfeet.com/blog/2022/04/cleanshot-x/>
5. AlternativeTo, "CleanShot X 5.0 introduces Studio Mode" (September 2026). <https://alternativeto.net/news/2026/9/cleanshot-x-5-0-introduces-studio-mode-to-turn-a-screen-recording-into-a-polished-video/>
6. Shottr. <https://www.shottr.cc/>
7. Bitdoze, "Shottr Mac Screenshot Tool". <https://www.bitdoze.com/shottr-mac-screenshot-tool/>
8. Setapp, "CleanShot X vs Shottr". <https://setapp.com/app-reviews/cleanshot-x-vs-shottr>
9. ShareX changelog. <https://getsharex.com/changelog>
10. TechSmith, "Explore Snagit Editor". <https://www.techsmith.com/learn/tutorials/snagit/how-to-edit-a-screenshot/>
11. TechSmith, "Quick Styles and Favorites". <https://www.techsmith.com/learn/tutorials/snagit/quick-styles-and-favorites/>
12. TechSmith, "Edit a Video" (Snagit). <https://www.techsmith.com/learn/tutorials/snagit/editing-video/>
13. Xnapper on the App Store. <https://apps.apple.com/app/xnapper-beautiful-screenshot/id1630178233>
14. The Sweet Bits, "Xnapper review". <https://thesweetbits.com/tools/xnapper-review/>
15. iTechGuides, Xnapper. <https://www.itechguides.com/products/xnapper/>
16. Windows Insider Blog, "New updates for Snipping Tool and Notepad" (31 August 2023). <https://blogs.windows.com/windows-insider/2023/08/31/new-updates-for-snipping-tool-and-notepad-for-windows-insiders/>
17. XDA, "Windows 11 deep dive: the new Snipping Tool". <https://www.xda-developers.com/windows-11-snipping-tool/>
18. Eugene Dobrik, "Video Editor & Screen Capture UI/UX Design" (Contra). <https://contra.com/p/qBPFlrRY-video-editor-and-screen-capture-uiux-design>
19. Microsoft Learn, Iconography in Windows 11. <https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/iconography>
20. Microsoft Learn, Spacing and sizing. <https://learn.microsoft.com/en-us/windows/apps/design/style/spacing>
21. Microsoft Learn, Guidelines for touch targets. <https://learn.microsoft.com/en-us/windows/uwp/design/input/guidelines-for-targeting>
22. W3C, Understanding SC 2.5.8 Target Size (Minimum). <https://www.w3.org/WAI/WCAG22/Understanding/target-size-minimum>
23. Laith0003, "Anti AI slop ban list" (ux-skill wiki). <https://github.com/Laith0003/ux-skill/wiki/Anti-AI-slop-ban-list>
24. The Fountain Institute, "7 Tells that a UI is AI-Generated". <https://pages.thefountaininstitute.com/posts/7-tells-that-a-ui-is-ai-generated>
25. Alan West, "Why every AI-built website looks the same (blame Tailwind's indigo-500)". <https://dev.to/alanwest/why-every-ai-built-website-looks-the-same-blame-tailwinds-indigo-500-3h2p>
26. "AI purple problem: make your UI unmistakable". <https://dev.to/jaainil/ai-purple-problem-make-your-ui-unmistakable-3ono>
27. Kosta Canatselis, "Spot the slop: a UI designer's guide to fixing AI defaults". <https://world.hey.com/kostac/spot-the-slop-a-ui-designer-s-guide-to-fixing-ai-defaults-4c448c9c>
28. Reuters Institute, "How AI-generated prose diverges from human writing". <https://reutersinstitute.politics.ox.ac.uk/news/how-ai-generated-prose-diverges-human-writing-and-why-it-matters>
29. TechRadar, "Did ChatGPT ruin the em dash?". <https://www.techradar.com/computing/artificial-intelligence/did-chatgpt-ruin-the-em-dash-heres-how-to-stop-it-putting-them-everywhere>
30. Inc., "Wondering if AI wrote that document? These are the surprising new clues". <https://www.inc.com/chris-morris/wondering-if-ai-wrote-that-document-these-are-the-surprising-new-clues/91413963>

---

## 3. AI-tell blacklist

These are the marks of UI and copy produced from defaults, collected from [23-30]. The sources agree on the cause: generated output drifts to the most common patterns it has seen, so the result looks like everyone else's. None of these may appear in Toastie's windows, bars, strings, README, store listing or screenshots.

| # | Banned | Toastie does instead |
|---|---|---|
| 1 | Purple or indigo to blue gradients (the "default" `#667eea` to `#764ba2`, Tailwind `indigo-500` to `purple-600`), and gradients on buttons, headings or backgrounds generally | No gradients in chrome. The only gradients in Toastie's own windows are the greyscale `CanvasFade` and `ShelfFade` vignettes over the dot grid. Gradient backgrounds exist only as content, behind a screenshot or recording (section 4.2), and none of them is purple to blue |
| 2 | Glassmorphism everywhere: frosted blur panels, `backdrop-filter`, Acrylic and Mica on every surface | Opaque `Surface` and `Paper`. The capture scrim is a flat 45% black with no blur |
| 3 | Emoji in UI labels, headings, notifications or as icons | Segoe Fluent Icons glyphs, or words. No emoji in any string, including the README |
| 4 | Sparkle icons and "AI magic" badges on automatic features | Name what the feature does: "Hide private details", "Copy text from the screen". No sparkle glyph, no "magic", no "smart", no "AI" badge |
| 5 | Gratuitous drop shadows and glows: soft shadows under flat cards, coloured glows, glow rings under floating buttons | 1px hairline borders. No `DropShadowEffect` or glow anywhere. Whatever Windows draws around a top-level window is fine. The two-tone capture edge (section 4.2) is a pair of 1px lines, not a shadow |
| 6 | Everything rounded to 12 to 16px, the same radius on every box | The family scale: 4 for rows and small buttons, 6 for groups and buttons, 8 for cards, the canvas frame and Windows' own rounded window corners. Fully round only for switches, chips, swatches and the record dot |
| 7 | Generic marketing copy: "Elevate your workflow", "Seamlessly", "Unleash", "effortless", "powerful", "supercharge", "unlock", "empower", "leverage", "next-level", "reimagine" | Say what happens, with a key or a number: "Press Ctrl+Shift+4 and drag over what you want." The word list in section 6.3 is enforced in review |
| 8 | Em-dash-heavy copy, sentences strung together with dashes | No em dashes in UI strings at all, and none in Toastie's docs. One idea per sentence. Use a full stop, comma, colon or brackets |
| 9 | Title Case Buttons And Menus ("Get Started Today For Free") | Sentence case for every label, button, menu row, heading and tooltip: "Save and copy", "Open the capture bar". Proper nouns and formats keep their capitals: Windows, OneDrive, PNG, MP4, GIF |
| 10 | The three-feature-card grid: an icon, a bold heading and two lines, three across | Settings are rows in groups. The README is short sections of prose and lists, as Brisket's is. Toastie has no feature cards anywhere, including first run |
| 11 | Inter on everything, or any bundled web font | The Windows UI font (leave `FontFamily` unset), `Mono` for hex values, `Glyphs` for icons. No fonts are shipped with the app |
| 12 | Centred everything: centred headings, centred paragraphs, centred forms | Text and rows align left; values align right. Centring is for spatial things only: the capture bar and hint at the top or bottom centre of a screen, the countdown number, a one-line empty state in the middle of a canvas |
| 13 | Placeholder content: lorem ipsum, "John Doe", "Jane Smith", "Acme Inc.", round fake numbers ("10,000+ users") | Real captures of real windows (Toastie, Chowder, Brisket, Windows Settings) in mock-ups, tests and the README. Real measured numbers, like Chowder's CPU and memory table |
| 14 | A random accent colour per screen, or a "brand colour" splashed on buttons and links | Monochrome chrome on every screen. Colour appears only in your content (annotation colours, Studio backgrounds), in the swatches that choose it, and in the record dot (section 4.2) |
| 15 | Identical icon-in-a-circle bullets beside every list item or heading | Plain lists. An icon appears only on a button where it is the control. No decorative icons beside rows or headings |
| 16 | Gradient text and neon text glow | Text is solid `Ink` or `Ink2` |
| 17 | Dark mode with an aurora or radial glow behind everything | Dark mode is the same layout with the dark palette. The only background texture is `DotCanvas` with its greyscale fade |
| 18 | Cards inside cards inside cards | One level: a `Paper` window holding `Surface` groups. The editor and Studio canvases hold the image directly |
| 19 | Coloured status dots on everything, rainbow side tabs on cards | State is said in words ("Recording", "Paused", "Saved") and shown with `Ink` fills. The single coloured dot is the record dot |
| 20 | Chirpy messages: "Oops!", "Awesome!", "You're all set!", "Yay", exclamation marks, "Let's get started" | Plain statements: what happened, then what to do. No exclamation marks |
| 21 | Fade-up on scroll, bouncy springs, pulsing or spinning elements, shimmer skeletons, 600 ms transitions on routine actions | 120 ms `CubicEase` `EaseOut` where anything moves at all (section 4.7). Nothing loops or pulses, the record dot included. Progress is a number or a 2px `Ink` bar |
| 22 | Pairs of equal-weight buttons ("Get started" and "Learn more"), several primary buttons in one view | At most one `Solid` button per view, for the action you'd take most. Everything else is `Quiet` |
| 23 | Mystery icons: icon-only buttons with no tooltip, or controls that only appear on hover | Every icon button has a tooltip ("Copy (Ctrl+C)") and an `AutomationProperties.Name`. Actions you need are visible without hovering; the pinned capture's hover bar is backed by keys and a right-click menu |
| 24 | Mixed icon styles: filled next to outline, emoji next to glyphs, a third-party set next to the system one | One set, Segoe Fluent Icons. Glyphs it lacks are drawn as 16px paths with a 1px stroke to match (section 4.5) |
| 25 | Welcome carousels, onboarding checklists and "Welcome to Toastie" splashes | First run opens the tray flyout once so you can see the shortcuts. That's all |

---

## 4. Toastie tokens and components

### 4.1 Palette

Toastie uses `Paper`, `Surface`, `Line`, `Ink`, `Ink2`, `Ink3`, `DotCanvas`, `CanvasFade` and `ShelfFade` with exactly the values in section 1.1, copied from `brisket/src/Brisket/Palette.cs`. No palette value changes.

What changes is how `Ink3` is used. Measured contrast (WCAG 2.x relative luminance):

| Pair | Light | Dark | Good for |
|---|---|---|---|
| Ink on Surface | 18.88 | 15.55 | Text |
| Ink on Paper | 17.17 | 16.73 | Text |
| Surface on Ink (`Solid` buttons, selected tools) | 18.88 | 15.55 | Text |
| Ink2 on Surface | 6.48 | 7.15 | Text |
| Ink2 on Paper | 5.90 | 7.70 | Text |
| Ink2 on Line (hovered row) | 5.01 | 5.74 | Text |
| Ink3 on Surface | 3.36 | 3.41 | Non-text marks only |
| Ink3 on Paper | 3.06 | 3.67 | Non-text marks only |
| Line on Surface | 1.30 | 1.25 | Decoration only |

Rules that follow from this:

- **Text is `Ink` or `Ink2`.** Both clear 4.5:1 everywhere. `Ink3` text fails 4.5:1, so Toastie doesn't use it for anything you need to read. The siblings put shortcut notes and the version line in `Ink3`; Toastie puts them in `Ink2`. The only `Ink3` text is disabled text, which WCAG exempts.
- **`Ink3` is for non-text marks** that need 3:1: the unchecked switch track, hover borders, the border of windows that float over other apps, the dimmed tray glyph.
- **`Line` is decoration.** It is never the only sign of a control's state. Selected, checked and focused states use `Ink`.

### 4.2 Colour beyond the palette

The principle comes from Brisket's pinboards: colour belongs to the user's content, not to Toastie's chrome. There is exactly one colour in chrome, the record dot. Everything else listed here is content, a swatch showing a content colour, or a mark drawn over other people's pixels.

**`Scrim`: `#73000000`** (black at alpha 115, 45%). Same in light and dark mode. Used only on the capture overlay, over everything outside the selection.
Why 45%: over a white page it gives `#8C8C8C`, against which the white selection edge measures 3.36:1, above the 3:1 WCAG asks of non-text marks. At 40% the same edge is 2.85:1. Darker than 45% hides the thing you are aiming at. Alpha 115 is also the value `make-icons.ps1` uses for the dimmed tray glyph, so the family has one "dimmed" number.

**`EdgeLight`: `#FFFFFF` and `EdgeDark`: `#99000000`** (black at 60%). Always drawn together as a pair of 1px lines, light on the inside, dark on the outside, so the edge shows on any content. Used only over screen pixels: the selection edge, the crosshair, the hovered-window outline, the recording-area outline and the loupe's centre-pixel box. No blur, no offset.

**`Record`: `#E5372B`.** The 8px dot in the recording bar and nothing else. The tray icon stays monochrome. A recording in progress is a privacy state and red is the convention for it everywhere. Contrast: 4.27 on light `Surface`, 4.07 on dark `Surface`, 3.89 on light `Paper`. It never pulses. It is never the only signal: the timer and the word "Paused" carry the state too.

**Annotation colours.** They live inside the editor canvas, and as swatches in the editor's style strip. They never colour a button, border, tab or selection.

| Name | Hex | On white | On black | Default for |
|---|---|---|---|---|
| Red | `#E5372B` | 4.27 | 4.91 | Arrows, shapes, lines, text, counters |
| Orange | `#E8710A` | 3.09 | 6.80 | |
| Yellow | `#F5C400` | 1.64 | 12.78 | Highlighter (drawn at 40% opacity, multiply) |
| Green | `#1E8E3E` | 4.21 | 4.99 | |
| Blue | `#1A73E8` | 4.51 | 4.66 | |
| Black | `#111111` | 18.88 | 1.11 | |
| White | `#FFFFFF` | 1.00 | 21.00 | |

Red, green and blue were picked from the middle of the luminance range so the default reads on light and dark screenshots alike (at least 4.2:1 against both white and black). There is no purple and nothing neon. "Custom" opens the Windows colour dialog. Swatches are 20px circles with a 1px `Line` ring; the chosen one gets a 2px `Ink` ring outside it. Red is the same hex as `Record`, so Toastie has one red.

**Backgrounds (editor and Studio).** A screenshot or recording can sit on a background. Presets are: None, `Paper`, `Ink`, Brisket's six pinboard colours as flat solids (`#8A8A8A`, `#C0563F`, `#C9933A`, `#5E8F5A`, `#4C7BA8`, `#8A64A8`), nine gradients, plus "Image" and "Colour".

The gradients (`Gradients.cs`) are Dusk, Sea glass, Ember, Moss, Sand, Peach, Slate, Citrus and Graphite. Each is two or three colours from one family or a warm and cool pair, eased between stops, with a soft light from the top left (22%), a little shade bottom right (18%) and a fixed grain of ±5 levels. The grain is the same in every frame, so it doesn't flicker, and it stops banding when a video or GIF is compressed. They are swatches like the solids, never a button, border or panel fill. No purple-to-blue or indigo pairs (section 3, item 1).

### 4.3 Type

Toastie uses the sibling sizes in section 1.3 with three changes:

- **Nothing you need to read is smaller than 12.** The 11 to 11.5 sizes from shelf cards aren't used.
- **Changing numbers are tabular:** the selection size label, loupe coordinates, the recording timer, timecodes and the timeline ruler all set `Typography.NumeralAlignment="Tabular"`.
- **`Mono` is for colour values** (the loupe's hex readout, copied colours). Paths and file names stay in the UI font, as in Brisket's Settings.

The countdown number is the one large size: 48 SemiBold, tabular.

### 4.4 Sizes and hit targets

Toastie is pointer- and keyboard-first, so it uses Microsoft's 32px compact size for pointer input [20]. Every target is at least 32x32 or, for small handles, has a 24x24 hit area, which meets WCAG 2.5.8 [22].

| Element | Visual | Hit target |
|---|---|---|
| Icon button (editor toolbar, recording bar, thumbnail, pin bar) | 16px glyph centred in 32x32, radius 4 | 32x32 |
| Launch button (capture bar) | 16px glyph over a 12px label, 56x48, radius 4 | 56x48 |
| Text button (`Quiet`, `Solid`) | 13px text, padding 12,6, radius 6 | At least 32 tall |
| Menu row | 13px text, padding 10,8, radius 4 | Full width, about 34 tall |
| Swatch | 20px circle | 32x32 |
| Selection handle | 8x8 square, `Surface` fill, 1px `Ink` border | 24x24 |
| Switch | 40x20 | The whole settings row is clickable |
| Timeline trim handle | 6px wide, full track height | 16px wide |
| Playhead handle | 10x10 | 24x24 |

Icon buttons sit 2px apart. Groups of buttons in one bar are split by a 1x20 `Line` divider with 6px either side. Floating bars have 6px padding, so a bar of icon buttons is 44 tall plus its 1px border.

Icon button states: rest is a transparent background with an `Ink` glyph; hover fills `Line`; pressed fills `Line` with an `Ink2` glyph; on (current tool, mic on, toggles) fills `Ink` with a `Surface` glyph; disabled is opacity 0.45.

### 4.5 Icons

**In-app glyphs: Segoe Fluent Icons**, through the same `Glyphs` resource Brisket uses (`Segoe Fluent Icons, Segoe MDL2 Assets`). It ships with Windows 11, so nothing is bundled; the MDL2 fallback covers Windows 10; and its monoline 1 epx style matches the family's hairlines [19]. Research gave no reason to switch.

- 16px in 32px buttons, 12px inline with text, 9px for drop-down chevrons.
- Glyphs are `Ink` (or `Surface` on an `Ink` fill). Never coloured.
- Where the font has no fitting glyph (arrow tool, ellipse, counter, scrolling capture, window capture), draw a 16x16 `Path` with a 1px `Ink` stroke and square caps, kept as a `Geometry` resource, so it matches the monoline set. Don't mix in filled icons or another icon set.

Glyphs to start from. These are standard Segoe MDL2 and Fluent code points; check each in the WinUI 3 Gallery's Iconography page before shipping and note the name beside it in XAML.

| Use | Glyph | Code point |
|---|---|---|
| Copy | Copy | `E8C8` |
| Save | Save | `E74E` |
| Close, cancel | Cancel | `E711` |
| Edit, open in editor | Edit | `E70F` |
| Pin, unpin | Pin, Unpin | `E718`, `E77A` |
| Lock, unlock (pins) | Lock, Unlock | `E72E`, `E785` |
| Delete, discard | Delete | `E74D` |
| Crop | Crop | `E7A8` |
| Text tool | Font | `E8D2` |
| Highlighter | Highlight | `E7E6` |
| Undo, redo | Undo, Redo | `E7A7`, `E7A6` |
| Zoom in, out | ZoomIn, ZoomOut | `E8A3`, `E71F` |
| Whole screen | TVMonitor | `E7F4` |
| Record, video | Video | `E714` |
| Camera | Camera | `E722` |
| Microphone, muted | Microphone, Mute | `E720`, `E74F` |
| Play, pause, stop | Play, Pause, Stop | `E768`, `E769`, `E71A` |
| Restart | Refresh | `E72C` |
| Cut (timeline) | Cut | `E8C6` |
| More, options | More | `E712` |
| Settings | Setting | `E713` |
| Drop-down | ChevronDown | `E70D` |

**App and tray icons** are drawn by `tools/make-icons.ps1` with the sibling constants from section 1.8: the same tile colour, inset, corner radius, hairline edge, glyph colour, sizes and contact sheet. Proposed glyph: a slice of toast with its rounded top, cut corner to corner by a transparent gap (a toastie cut in half), which still reads at 16px. The icon task can change the drawing but not the constants. Tray icons come in white and black. Toastie has no paused state; while recording, the tray glyph is replaced by a filled rounded square (stop), so clicking it reads as "stop".

### 4.6 Capture overlay

- **Windows:** one borderless, topmost window per monitor, covering the whole monitor (taskbar included). Each shows a frozen copy of its monitor at device pixels, with `RenderOptions.BitmapScalingMode="NearestNeighbor"`, so what you select is exactly what you get. "Freeze the screen while selecting" can be turned off for a live overlay.
- **Scrim:** `Scrim` over everything except the selection, or the hovered window in window mode.
- **Crosshair:** before you drag, two 1px lines (`EdgeLight` and `EdgeDark` side by side) cross the active monitor through the cursor's hotspot, with a 9px gap around the hotspot so the target pixel stays visible. The system cursor is hidden while the crosshair shows.
- **Selection:** undimmed, outlined with the two-tone edge. Eight handles (8x8, `Surface` fill, 1px `Ink` border, 24x24 hit area) appear once the drag ends.
- **Window mode:** the window under the cursor is undimmed and outlined with the two-tone edge. The size label shows the window's title and size.
- **Size label:** "812 × 340" in physical pixels, 12 `Ink`, tabular, on a `Surface` box with a 1px `Line` border, radius 4, padding 6,2. It sits 8px below the selection's bottom-right corner and moves inside the selection when there's no room outside.
- **Loupe:** 120x120, showing 15x15 source pixels at 8x with nearest-neighbour scaling, a 1px grid between pixels at black 15%, and the centre pixel boxed with the two-tone edge. The frame is `Surface` with a 1px `Ink3` border and radius 6. Under the pixels, a 24px readout strip: coordinates ("1204, 388", 12 `Ink`, tabular), the hex value of the centre pixel (12 `Mono` `Ink2`) and a 10x10 swatch with a 1px `Line` border. It sits 24px right of and below the hotspot and flips to stay on the monitor. The mouse wheel steps the zoom (4x, 8x, 16x). C copies the hex value. "Show the magnifier" in Settings turns it off.
- **Hint:** one line at the bottom centre, 20px above the work area: 12 `Ink2` on a `Surface` box with a 1px `Line` border, radius 6, padding 10,6, hints separated by three spaces. It disappears as soon as you start dragging.
- **No flash and no sound by default.** The thumbnail appearing is the confirmation. "Play a sound" is an option, off by default.

### 4.7 Motion

| What moves | Duration | Easing | How |
|---|---|---|---|
| Switch knob | 120 ms | `CubicEase` `EaseOut` | 20px, as in `Styles.xaml` |
| Thumbnail stack making room for a new one | 120 ms | `CubicEase` `EaseOut` | Existing thumbnails slide up by one slot |
| Thumbnail stack following you to another monitor | 200 ms | `CubicEase` `EaseOut` | The stack slides to the new monitor's corner |
| Dragging a thumbnail out | 100 to 180 ms | Cubic ease-out | The picture follows the pointer; on a drop it shrinks into the target (160 ms), on a cancel it flies back (180 ms) |
| Content sliding in inside an open window (Brisket's shelf pattern) | 110 to 120 ms | `CubicEase` `EaseOut` | `TranslateTransform` on the root element, 24px at most |
| Pin zoom and opacity label | Shown for 1 s, then hidden | None | Appears and disappears; no fade |
| Countdown | 1 s per number | None | The number changes, nothing else |
| Hover, press, focus, tool changes, the overlay appearing | Instant | | |

- Nothing takes longer than 200 ms. No bounce, spring, scale-up, pulse, shimmer or loop.
- Windows open and close the way Windows animates them. Toastie doesn't fade or slide whole windows: in WPF that takes `AllowsTransparency` or layered-window tricks, which lose the rounded corners or cost performance.
- When Windows' animation effects are off (`SystemParameters.ClientAreaAnimation` is false), every duration is 0.

### 4.8 Focus visuals

- A shared `FocusRing` style, set as `FocusVisualStyle`: a 2px `Ink` border drawn 3px outside the control, with the control's radius plus 3 (the same ring the `Switch` draws). WPF shows a `FocusVisualStyle` only when focus arrived from the keyboard, so mouse users don't see it. The siblings set `FocusVisualStyle="{x:Null}"` and draw their own; Toastie sets `FocusRing` instead.
- Menu rows also fill `Paper` when keyboard-focused, as Chowder's do.
- Toolbars and bars are one Tab stop each (`KeyboardNavigation.TabNavigation="Once"`), with the arrow keys moving between buttons (`DirectionalNavigation="Cycle"`).
- Brisket's editor tools are `Focusable="False"`. Toastie's aren't: every button can be reached from the keyboard.
- The capture overlay has no focus ring. The crosshair and selection show where the keyboard is.

### 4.9 Keyboard first

Every action Toastie offers can be done without a mouse, and every shortcut is shown where the action is: right-aligned in menu rows (12 `Ink2`), and in tooltips in brackets, "Copy (Ctrl+C)", as Brisket's editor does.

Everywhere:

- Esc closes or cancels one level. Enter does the main action. Tab follows reading order.
- Global shortcuts are changed in Settings the Brisket way: click the shortcut, press the keys you want.
- Ctrl+Z and Ctrl+Y undo and redo anywhere there's something to undo.

Proposed default global shortcuts (the shortcuts task owns the final list and must check them for clashes):

| Action | Proposed default |
|---|---|
| Open the capture bar | Ctrl+Shift+5 |
| Capture an area | Ctrl+Shift+4 |
| Capture the whole screen | Ctrl+Shift+3 |
| Copy text from the screen | Ctrl+Shift+2 |
| Record the screen, and stop | Ctrl+Shift+6 |

They follow the macOS numbering that CleanShot users already know, and stay off Win+Shift+S, Win+Shift+R and Print Screen, which Windows 11 gives to Snipping Tool. Print Screen can be chosen in Settings once Windows' own Print Screen setting is off.

Capture overlay:

| Key | Does |
|---|---|
| Arrow keys | Move the crosshair 1px; Shift+arrows 10px. After a selection exists, move the selection |
| Ctrl+arrow keys | Resize the selection from its bottom-right corner, 1px (Shift for 10px) |
| Space | Before dragging: switch between area and window. While dragging: hold to move the selection |
| Shift (while dragging) | Keep the aspect ratio |
| Tab | In window mode, step through windows |
| Enter | Capture the selection, or the whole monitor if nothing is selected |
| C | Copy the hex value under the cursor |
| Esc | Cancel |

Editor tools take single letters, shown in their tooltips: V select, A arrow, R rectangle, O ellipse, L line, P pen, T text, H highlighter, B blur, N counter, M magnifier callout, C crop. Studio: Space play and pause, J, K and L for back, pause and forward, Left and Right one frame, Shift+Left and Shift+Right one second, I and O set the in and out points, S splits at the playhead, Z adds a zoom, Delete removes the selected segment, Ctrl+E exports.

### 4.10 Accessibility

- **Contrast:** text 4.5:1 or better, non-text marks 3:1 or better, measured as in section 4.1. Colour is never the only signal (the record dot has a timer and "Paused"; selected states use `Ink` fills).
- **Names:** every icon-only button sets `AutomationProperties.Name` to the same words as its tooltip without the shortcut ("Copy"), and `AutomationProperties.AcceleratorKey` to the shortcut ("Ctrl+C"). Switches and combo boxes use the row title as their name, as the siblings do. Thumbnails and recent captures are named by what they are: "Capture from 14:32, 1280 by 720".
- **Announcements:** results that appear without a window change ("Copied to the clipboard.", "Saved to Pictures\Toastie.") are announced to screen readers with `AutomationPeer.RaiseNotificationEvent`.
- **The overlay** sets its window's `AutomationProperties.Name` to the hint line, so Narrator reads how to use it.
- **High contrast:** when `SystemParameters.HighContrast` is true, `Palette.Apply` maps `Paper` and `Surface` to `SystemColors.WindowBrush`, `Ink` and `Ink2` to `SystemColors.WindowTextBrush`, `Ink3` and `Line` to `SystemColors.GrayTextBrush`, and replaces `DotCanvas` with plain `WindowBrush`. Selected states use `SystemColors.HighlightBrush`. The siblings don't do this yet.
- **Motion:** honour Windows' animation setting (section 4.7). No flashing.
- **Targets:** section 4.4.

### 4.11 Window rules

- **Keep Toastie out of its own captures.** The overlay, capture bar, recording bar, countdown, thumbnails and tray flyout call `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` (Windows 10 2004 and later). Pins are not excluded: they are content you put on screen and may want in a recording.
- **Floating windows** (flyout, capture bar, recording bar, countdown, thumbnails): `WindowStyle="None"`, `ResizeMode="NoResize"`, `ShowInTaskbar="False"`, `Topmost="True"`, `Surface` background, rounded corners through `DwmSetWindowAttribute` attribute 33, value 2. Border `Line` when anchored to the tray, `Ink3` when floating over other apps (as the pill does).
- **Pins** ask for square corners (attribute 33, value 1, `DWMWCP_DONOTROUND`) so the image isn't clipped. Opacity and click-through come from Win32 (`WS_EX_LAYERED` with `SetLayeredWindowAttributes`, plus `WS_EX_TRANSPARENT` when locked), not from `AllowsTransparency`.
- **Focus:** the flyout and capture bar take focus because they take keys. Thumbnails, the recording bar and pins open with `ShowActivated="False"`, like the pill, so they never pull you out of the app you're working in.
- **Normal windows** (Settings, editor, Studio): the system title bar, `Paper` background, centred on the screen they were opened from, with a minimum size.
- **Placement:** floating things stay 12px (flyout) or 20px (everything else) inside the work area of the monitor they belong to, like the siblings.

### 4.12 New shared styles

Brisket defines `MenuRow`, `Quiet`, `Solid` and `Tool` inside each window, with small differences. Toastie puts one copy of each in `Styles.xaml` next to the sibling styles (`Group`, `SectionLabel`, `RowTitle`, `RowHint`, `RowValue`, `Divider`, `Switch`), and adds:

| Style | For |
|---|---|
| `FocusRing` | Keyboard focus ring (section 4.8) |
| `IconButton` | 32x32 glyph button (section 4.4) |
| `IconToggle` | 32x32 toggle (`RadioButton` for tools, `ToggleButton` for mic and camera) with the `Ink` "on" fill |
| `LaunchButton` | 56x48 glyph-and-label button for the capture bar |
| `FloatingBar` | `Border` for floating bars: `Surface`, 1px `Ink3`, padding 6 |
| `BarDivider` | 1x20 `Line` with 6px side margins |
| `Swatch` | `RadioButton` drawn as a 20px colour circle in a 32x32 target |
| `SizeLabel` | The small `Surface` box used for selection sizes, pin zoom and opacity |

---

## 5. Screen layouts

Sizes are in device-independent pixels. Boxes drawn with `+`, `-` and `|` are borders; dots are `DotCanvas`; slashes are `Scrim`.

### 5.1 Tray flyout

Opens on a click or right-click on the tray icon. 300 wide, height from content, placed like the siblings' flyouts.

```
+--------------------------------------------+
| .  .  .  .  .  .  .  .  .  .  .  .  .  .   |  64 tall: DotCanvas + CanvasFade
|  Toastie                                   |  15 SemiBold Ink
|  14 captures today. Saved to Pictures\...  |  12 Ink2, trimmed
+--------------------------------------------+  1px Line
|  +------+ +------+ +------+ +------+       |  Recent: up to 4 thumbnails, 60x40,
|  |      | |      | |      | |      |       |  radius 4, 1px Line, 8 apart.
|  +------+ +------+ +------+ +------+       |  Hidden when there are none
+--------------------------------------------+
|  Capture an area            Ctrl+Shift+4   |  MenuRow, note 12 Ink2
|  Capture a window                          |
|  Capture the whole screen   Ctrl+Shift+3   |
|  Record the screen          Ctrl+Shift+6   |
|  Copy text from the screen  Ctrl+Shift+2   |
|  Open the capture bar       Ctrl+Shift+5   |
+--------------------------------------------+
|  Open the captures folder                  |
|  Unlock pinned captures                    |  only while a pin is locked
|  Settings                                  |
|  Quit                                      |
+--------------------------------------------+
```

- While recording, the first row reads "Stop recording" with the timer as its note ("01:12"), and the summary reads "Recording, 01:12".
- Recent thumbnails are buttons: Enter or a click opens the capture in the editor; dragging one out drops the file.
- Up and Down move between rows; Esc closes; it closes when it loses focus.

### 5.2 Settings window

"Toastie settings", 500x760, minimum 440x420, laid out exactly as Brisket's Settings (section 1.6).

```
+------------------------------------------------------+
| Toastie settings                            _  []  x |  system title bar
+------------------------------------------------------+
|                                                      |  Paper
|  Settings                                            |  24 SemiBold
|  214 captures so far, saved to Pictures\Toastie.     |  14 Ink2
|                                                      |
|  Shortcuts                                           |  SectionLabel
|  +------------------------------------------------+  |
|  |  Capture an area              [ Ctrl+Shift+4 ] |  |  Quiet, MinWidth 150
|  |  Click the shortcut, then press the keys you   |  |  RowHint
|  |  want.                                         |  |
|  |------------------------------------------------|  |  Divider
|  |  Capture the whole screen     [ Ctrl+Shift+3 ] |  |
|  |------------------------------------------------|  |
|  |  ...                                           |  |
|  +------------------------------------------------+  |
|                                                      |
|  After a capture                                     |
|  +------------------------------------------------+  |
|  |  Copy to the clipboard                    (o ) |  |  Switch
|  |------------------------------------------------|  |
|  |  Show a thumbnail                         (o ) |  |
|  |  A small preview in the corner. Drag it into   |  |
|  |  another app, or click it to edit.             |  |
|  |------------------------------------------------|  |
|  |  Thumbnail corner             [ Bottom left v] |  |  stock ComboBox
|  |------------------------------------------------|  |
|  |  Close the thumbnail after    [ Never       v] |  |
|  +------------------------------------------------+  |
|                                                      |
|  Files / Selecting / Recording / General ...         |
|                                                      |
|  Version 0.1.0                                       |  12 Ink2
+------------------------------------------------------+
```

Sections and rows, in order:

- **Shortcuts:** one row per global shortcut in section 4.9.
- **After a capture:** Copy to the clipboard; Show a thumbnail; Thumbnail corner (Bottom left, Bottom right); Close the thumbnail after (Never, 10 s, 30 s, 1 min); Open the editor straight away.
- **Files:** Save captures to (path as the hint, `Quiet` "Change"); Image format (PNG, JPEG); Open the captures folder (`Quiet` "Open folder").
- **Selecting:** Freeze the screen while selecting; Show the magnifier; Include the cursor; Play a sound.
- **Recording:** Format (MP4, GIF); Frame rate (30 fps, 60 fps); Microphone (None, or each device); Camera (None, or each device); Show clicks; Show keystrokes; Countdown (Off, 3 s, 5 s); Open in Studio after recording.
- **General:** Start with Windows; Check for updates (Chowder's hint, adapted: "Once a day, ask GitHub if there's a newer version. Nothing else is sent.").

### 5.3 Selection overlay HUD

```
+--------------------------------------------------------------------------+
|//////////////////////////////////////////////////////////////////////////|  frozen screen
|//////////////+------------------------------+////////////////////////////|  + Scrim 45%
|//////////////|                              |////////////////////////////|
|//////////////|       selection, undimmed    |////////////////////////////|  two-tone 1px edge,
|//////////////|                              |////////////////////////////|  8 handles after the drag
|//////////////+------------------------------+////////////////////////////|
|///////////////////////////////+-----------+//////////////////////////////|
|///////////////////////////////| 812 × 340 |//////////////////////////////|  SizeLabel, 8px below
|///////////////////////////////+-----------+//////////////////////////////|  the bottom-right corner
|//////////////////////////////////////////////////+-------------+/////////|
|//////////////////////////////////////////////////|  . . . . .  |/////////|  loupe 120x120,
|//////////////////////////////////////////////////|  . .[.]. .  |/////////|  8x, pixel grid,
|//////////////////////////////////////////////////|  . . . . .  |/////////|  centre pixel boxed
|//////////////////////////////////////////////////|-------------|/////////|
|//////////////////////////////////////////////////| 1204, 388   |/////////|  12 Ink, tabular
|//////////////////////////////////////////////////| [] #1A73E8  |/////////|  swatch + Mono hex
|//////////////////////////////////////////////////+-------------+/////////|
|///////+-----------------------------------------------------------+//////|
|///////| Drag to select   Space for a window   Enter for the whole |//////|  hint, bottom centre,
|///////| screen   Esc cancels                                      |//////|  gone once you drag
|///////+-----------------------------------------------------------+//////|
+--------------------------------------------------------------------------+
```

Before the first drag, the crosshair runs edge to edge through the cursor instead of the selection box. Specs are in section 4.6, keys in section 4.9.

### 5.4 All-in-One bar

The plan's "All-in-One bar". In the UI it's the **capture bar**: "All-in-One" is CleanShot's name and is in title case. It opens at the top centre of the monitor with the cursor, 24px below the top of the work area, where Snipping Tool's bar appears. `FloatingBar` style, rounded corners, excluded from captures.

```
+---------------------------------------------------------------------------------------------------------------+
|  [ ]    [=]    [_]    [|]   |  (*)   [>]  |  Tt  |  (T)3 s [<>] (m) [||] [_] [#]  |  (mic) (snd) (cam)  | [f] [x] |
| Area  Window Screen Scroll  | Record  GIF | Text |  option icons, 32 tall         |  sound and camera   |         |
+---------------------------------------------------------------------------------------------------------------+
  LaunchButtons, 56x48: 16px glyph over a 12px Ink2 label            Option toggles (IconToggle), BarDivider between groups
```

- Groups split by `BarDivider`: screenshots (Area, Window, Screen, Scrolling), recordings (Record, GIF), text (Text, which copies text from the screen), then the options.
- Each mode button starts that capture straight away. The modes are launchers, so none stays selected.
- The options are icons on the bar, like the toolbars in CleanShot and Snipping Tool, so you can see how the next capture will be taken without opening a menu. Each is an `IconToggle`: `Ink` fill when it's on, and a tooltip that says its state ("Timer: 3 s"). Options that are a choice show their value beside the icon (12, tabular) and open a stock `ContextMenu` under the icon:
  - Timer (Stopwatch `E916`): Off, 3 s, 5 s, 10 s.
  - Aspect ratio (AspectRatio `E799`): Free, 16:9, 4:3, 1:1, fixed sizes.
  - Include the cursor (Mouse `E962`): on or off.
  - Freeze the screen while selecting (Pause `E769`): on or off.
  - Hide desktop icons and wallpaper (1px screen path): on or off.
  - Window background (1px window-on-backdrop path): as it is on screen, transparent, plain colour, your wallpaper, and a shadow.
  - Microphone (`E720`), system sound (Volume `E767`), camera (`E722`): a device list, or on and off.
  - Save to (Folder `E8B7`, an `IconButton`): the folder picker.
- Focus starts on the mode you used last. Left and Right move, Enter starts, 1 to 7 start a mode directly, Esc closes.
- Labels are always shown, so no button relies on its icon alone (section 3, item 23).

### 5.5 Quick Access thumbnail

The plan's "Quick Access" overlay. In the UI it's called the **thumbnail**. 240 wide, in the bottom-left corner of the monitor the capture came from (or bottom right, from Settings), 20px inside the work area. Bottom left keeps it away from Windows notifications, which appear bottom right.

```
+----------------------------------+
| +------------------------------+ |  Surface, 1px Ink3, rounded window, padding 6
| |                              | |
| |       capture, scaled to     | |  image: max 228x160, Uniform, radius 4,
| |       fit, 1px Line          | |  1px Line. Drag it out to drop the file
| |                       0:42   | |  recordings: duration in a SizeLabel
| +------------------------------+ |
| [Copy] [Save] [Edit] [Pin]   [x] |  IconButtons 32x32, always visible
+----------------------------------+
```

- Buttons: Copy (Ctrl+C), Save (Ctrl+S), Edit (E: the editor, or Studio for a recording), Pin (P: screenshots only), Close (Esc). For a recording, Pin is replaced by Delete.
- Opens without taking focus. Clicking it focuses it, and then its keys work. While it has focus its border is 2px `Ink`.
- Thumbnails stay until you close them or drag them out. "Close the thumbnail after" in Settings defaults to Never.
- Dragging one out: a copy of the picture (180 wide, `Surface`, 1px `Ink3`, 88% opacity, clicks pass through it) follows the pointer, and the thumbnail fades to 15% (100 ms). On a drop the copy shrinks into the pointer and fades (160 ms) and the thumbnail closes; "Close the thumbnail after dragging it out" in Settings keeps it instead. On a cancel the copy flies back to the thumbnail (180 ms) and it fades back in.
- Up to four stack upwards, 12px apart, newest at the bottom, the others sliding up one slot (120 ms). A fifth capture moves the oldest out; "Bring back the last thumbnail" in the tray menu restores it.
- The stack follows you: when the window you're working in is on another monitor, the whole stack slides to that monitor's corner (200 ms, `CubicEase` `EaseOut`). Clicking a thumbnail or another Toastie window doesn't move it.
- The close timer (Settings) pauses while the pointer is over it or it has focus.

### 5.6 Pinned screenshot chrome

A capture floated above other windows at 100%. Borderless, square corners, topmost.

```
+==========================================+  1px Ink3 border, square corners
|                     +------------------+ |
|                     | [Copy][Edit][x]  | |  shown on hover or focus: FloatingBar,
|                     +------------------+ |  inset 6 from the top-right corner
|                                          |
|               pinned image               |
|                                          |
| +-------+                                |
| |  75%  |                                |  SizeLabel, shown for 1 s after a
| +-------+                                |  zoom or opacity change
+==========================================+
```

- Drag anywhere to move. Arrow keys move it 1px, Shift+arrows 10px.
- Scroll to zoom (25% to 400%), Ctrl+scroll to change opacity (20% to 100% in 10% steps). + and - zoom, 0 returns to 100%.
- L locks it: clicks pass through to the app underneath, the hover bar no longer appears, and the border becomes a dashed `Ink3` line (4 on, 3 off) so you can tell. Unlock from the tray flyout ("Unlock pinned captures").
- Right-click menu (stock): Copy, Save, Edit, Lock, Opacity, Close.
- Ctrl+C copies, E edits, Esc or a double-click closes.

### 5.7 Editor window and toolbar

"Edit capture". Opens at the image's size plus chrome, up to 90% of the work area, minimum 720x480. Normal window with the system title bar.

```
+--------------------------------------------------------------------------------------------------+
| Edit capture                                                                            _  []  x |
+--------------------------------------------------------------------------------------------------+
| [V][A][R][O][L][P][T][H][B][N][M][C] | [<-][->] |  (o)(o)(o)(o)(o)(o)(o)  [2 px v]  [100% v]     |
+--------------------------------------------------------------------------------------------------+
|  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  |
|  .  .  .  .  .  +----------------------------------------------------------+ .  .  .  .  .  .  . |
|  .  .  .  .  .  |                                                          | .  .  .  .  .  .  . |
|  .  .  .  .  .  |                      the capture                         | .  .  .  .  .  .  . |
|  .  .  .  .  .  |                                                          | .  .  .  .  .  .  . |
|  .  .  .  .  .  +----------------------------------------------------------+ .  .  .  .  .  .  . |
|  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  |
+--------------------------------------------------------------------------------------------------+
| 1280 × 720 px   PNG   Not saved yet                [Cancel] [Copy] [Save a copy] [Save and copy] |
+--------------------------------------------------------------------------------------------------+
```

- **Structure:** toolbar 48 tall on `Surface` with a 1px `Line` under it; canvas on `DotCanvas` with `CanvasFade`; the image centred with a 1px `Line` border, no shadow, at least 40 from the canvas edge; footer on `Paper`. `[<-][->]` are undo and redo.
- **Tools** (left): `IconToggle`s, one selected at a time, letters in section 4.9. The selected tool is an `Ink` fill with a `Surface` glyph.
- **Style strip** (right): changes with the tool. Swatches (section 4.2) and a stock combo box for stroke width (1, 2, 4, 6, 8 px); text adds a size; blur adds a strength; counter adds the starting number. Each tool remembers the last style used with it.
- **Zoom:** a stock combo box (Fit, 50%, 100%, 200%). Ctrl+scroll zooms, Space+drag pans, Ctrl+0 fits, Ctrl+1 shows 100%.
- **Footer:** status at the left in 12 `Ink2` (size, format, save state). Buttons at the right in the order of Brisket's editor, with the one `Solid` last: Cancel, Copy (Ctrl+C), Save a copy (Ctrl+Shift+S), **Save and copy** (Ctrl+Enter).
- Dragging another image onto the canvas adds it as a layer. Unsaved changes on close show Brisket's confirm bar: "Close without saving your changes?" with "Discard changes" and **Keep editing**.

### 5.8 Recording control bar

Appears when recording starts. Centred under the recorded area, 12px below it, or bottom centre of the monitor 20px above the work area when there's no room. Excluded from the recording.

```
        +------------------------------------------------------------------------+
        |  *  01:12  |  [pause] [restart] [delete]  |  [mic] [cam]  |  [ Stop ]  |
        +------------------------------------------------------------------------+
           Record dot     IconButtons 32x32            IconToggles      Solid
           + 13 Ink tabular
```

- Left: the `Record` dot and the elapsed time. Paused: the dot becomes an 8px `Ink3` ring, and the text reads "Paused 01:12" in `Ink2`.
- Buttons: Pause or Resume, Restart, Delete (asks first), microphone and camera on or off (`Ink` fill when on), then **Stop** as the bar's `Solid` button. The record shortcut also stops.
- Opens without taking focus, so from the keyboard it's driven by the global shortcuts (the record shortcut stops). Once it's clicked, Tab and the arrow keys move through its buttons.
- The recorded area is outlined with the two-tone edge, drawn outside the area so it isn't recorded. The rest of the screen isn't dimmed: you're still working in it.
- **Countdown**, when on: a 96x96 `Surface` tile with a 1px `Ink3` border in the centre of the area, the number at 48 SemiBold, "Esc cancels" under it at 12 `Ink2`.

### 5.9 Studio Mode window

"Studio", opened after a recording (or from a recording's thumbnail). Normal window, opens maximised, minimum 1100x700.

```
+---------------------------------------------------------------------------------------------+
| Studio: Recording 2026-12-01 14.32                                                 _  []  x |
+---------------------------------------------------------------------------------------------+
| [<-] [->]                                                        [ MP4, 1080p v ]  [Export] |
+--------------------------------------------------------------+------------------------------+
| .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .| Background                   |
| .  .  .  +--------------------------------------+.  .  .  .  | +--------------------------+ |
| .  .  .  |                                      |.  .  .  .  | | ( )(o)(o)(o)(o)(o)(o)(o) | |
| .  .  .  |     preview, at the export ratio     |.  .  .  .  | | Image         Colour     | |
| .  .  .  |                                      |.  .  .  .  | +--------------------------+ |
| .  .  .  +--------------------------------------+.  .  .  .  | Frame                        |
| .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .  .| +--------------------------+ |
|         [<]   [ play ]   [>]      00:12.4 / 01:03.0          | | Padding        48 px v   | |
+--------------------------------------------------------------+ | Corners         8 px v   | |
| 0:00      0:10      0:20      0:30      0:40      0:50       | +--------------------------+ |
|            | playhead                                        | Cursor, Zoom, Camera,        |
| [=== video ==========][/// cut ///][=========== video ===]   | Keystrokes, Audio            |
|      [ 2× ]                      [ 1.5× ]                    |                              |
| ..||||.|||..|||||||....||||||..|||...|||||..||||.|.....|||.  |                              |
+--------------------------------------------------------------+------------------------------+
```

- **Structure:** toolbar 48 tall on `Surface` (`[<-][->]` are undo and redo); preview on the left; inspector on the right, 320 wide, on `Paper`, scrolling, built from `SectionLabel` and `Group` like Settings; timeline along the bottom of the left side.
- **Preview:** on `DotCanvas` with `CanvasFade`, showing the frame exactly as it will export (background, padding, corners, cursor, zoom, camera, keystrokes). 1px `Line` around it, no shadow.
- **Transport** under the preview: back one frame, play or pause, forward one frame, then the timecode ("00:12.4 / 01:03.0", 13 tabular `Ink`, total in `Ink2`). The order matches the recording bar.
- **Inspector:** `SectionLabel` plus `Group` per section, exactly like Settings: Background (section 4.2 presets), Frame (padding, corner radius of the recording), Cursor (size, smooth movement, show clicks), Zoom (zoom on clicks, zoom level), Camera (shape, size, corner), Keystrokes (show, position), Audio (microphone level, system sound).
- **Timeline:** a `Surface` band along the bottom with a 1px `Line` top edge. A ruler (12 `Ink2`, tabular), then tracks: video (40 tall, frame thumbnails, radius 4), zoom (24 tall, `Paper` blocks with a 1px `Ink2` border and a "2×" label), audio (24 tall, waveform in `Ink3`). Cut ranges are hatched with 1px `Line` diagonals and labelled "Cut". The playhead is a 1px `Ink` line with a 10x10 `Ink` handle on the ruler; trim handles are 6px `Ink` bars at the clip ends. A selected segment gets a 2px `Ink` border. No colour anywhere on the timeline.
- **Export:** the format combo box and **Export** (`Solid`, Ctrl+E) at the top right. While exporting, a 2px `Ink` bar runs along the bottom of the toolbar and the status reads "Exporting MP4, 1080p. About 40 s left." with a `Quiet` "Cancel".

---

## 6. Copy guide

### 6.1 Voice

Toastie talks like Brisket's README: short, concrete, second person, no marketing. It says what happens, then what you can do about it.

- **Say what happens.** "Copies the capture and closes the editor", not "Streamlines your sharing".
- **Second person, present tense.** "You can drag it into another app." Toastie is named in the third person when it needs to be: "Toastie stays in the tray when you close this window."
- **Short.** One idea per sentence. Hints and messages are one or two sentences.
- **Concrete.** Keys, numbers, folder names: "Press Ctrl+Shift+4", "Saved to Pictures\Toastie", "About 40 s left".
- **Honest about limits,** the way Chowder's README has a "Known limits" section.

### 6.2 Mechanics

- **Sentence case** everywhere: buttons, menu rows, section labels, tooltips, window titles ("Toastie settings", "Edit capture").
- **Full stops** on hints, messages and summaries. None on labels, buttons, menu rows or section labels.
- **British spelling:** colour, centre, grey, behaviour, licence, customise.
- **Contractions are fine:** it's, can't, don't, isn't, couldn't.
- **Numbers as digits, short units with a space:** 3 s, 30 min, 1 hour, 48 px, 60 fps, 1080p, 75%, "1280 × 720".
- **Keys** as Windows writes them: Ctrl+Shift+4, Esc, Enter, Space, Print Screen. Bold in the README (**Ctrl+Shift+4**), plain in the UI.
- **Paths** with backslashes, starting from a folder people know: "Pictures\Toastie".
- **Buttons name the action.** "Delete recording" and "Keep it", never "Yes" and "No" or "OK" and "Cancel" for a choice.
- **Errors:** what failed, why if Toastie knows, what to do next. No "Oops", no "Sorry", no blame.
- **No exclamation marks, no emoji, no em dashes.**
- **Words for things:** "capture" covers screenshots and recordings (noun and verb); "screenshot" only for images; "recording"; "thumbnail"; "pin"; "capture bar"; "editor"; "Studio". Not "snip" (Microsoft's), "snap", "shot", "media" or "asset".
- **The name joke stays in the README.** Like Chowder's "(Clamshell, clam chowder.)", the README may say once that a toastie is a cheese toastie and you say cheese for a photo. The app never makes the joke: no "Say cheese!" on a button or a countdown.

### 6.3 Banned words

In UI strings, the README and release notes: seamless, seamlessly, effortless, effortlessly, powerful, unleash, elevate, supercharge, unlock (except unlocking a pin), empower, leverage, robust, delve, magic, magical, smart (as a feature prefix), next-level, game-changing, revolutionary, cutting-edge, intuitive, streamlined, reimagine, simply, just (as in "just drag"), please, Oops, Awesome, Yay, "Let's", "Welcome to".

### 6.4 Strings Toastie will use

| Where | String |
|---|---|
| Tray flyout summary | 14 captures today. Saved to Pictures\Toastie. |
| Capture overlay hint | Drag to select   Space for a window   Enter for the whole screen   Esc cancels |
| Thumbnail tooltip | Drag into another app, or click to edit |
| Announcement after copying | Copied to the clipboard. |
| Settings hint, "Freeze the screen while selecting" | Keeps menus and hover effects still while you pick an area. |
| Settings hint, "Show keystrokes" | Shows the keys you press in a corner of the recording. |
| Countdown | Recording starts in 3. Esc cancels. |
| Error, save folder missing | Couldn't save the capture. D:\Shots isn't available. Choose another folder in Settings. |
| Delete confirmation | Delete this recording? It's 3 min 12 s long. Buttons: "Delete recording", "Keep it" |
| No microphone | No microphone found. Recording without sound. |
| After copying text from the screen | Copied 214 words from the screen. |
| Pin tooltip | Scroll to zoom. Ctrl+scroll changes opacity. L lets clicks through. |
| Empty recent list | Nothing captured yet. Press Ctrl+Shift+4 to capture an area. |
| Studio export status | Exporting MP4, 1080p. About 40 s left. |
| Scrolling capture hint | Scroll slowly to the end of the page, then press Enter. |

### 6.5 Before and after

| Not this | This |
|---|---|
| ✨ Smart Capture | Capture an area |
| Oops! Something went wrong 😕 | Couldn't save the capture. D:\Shots isn't available. Choose another folder in Settings. |
| Effortlessly elevate your screenshots (README opening) | Toastie captures your screen, lets you mark it up, and puts the result on the clipboard. |
| Are You Sure? [Yes] [No] | Delete this recording? [Delete recording] [Keep it] |
| Recording saved successfully! | Saved to Pictures\Toastie. |
| Unleash the power of OCR | Copy text from the screen |
| Say cheese! 3... 2... 1... | Recording starts in 3. Esc cancels. |

---

## 7. Checklist for UI pull requests

- [ ] Only palette brushes (section 1.1) in chrome, referenced with `{DynamicResource}`. Any other colour is one of the section 4.2 additions, used where that section says.
- [ ] Text is `Ink` or `Ink2`. `Ink3` only for non-text marks and disabled text.
- [ ] Groups are `Surface`, 1px `Line`, radius 6, not nested. No shadows, glows, blur, gradients or `AllowsTransparency`.
- [ ] Radii are 4, 6 or 8, or fully round for switches, chips and swatches.
- [ ] Icons are Segoe Fluent Icons through `Glyphs` (or matching 1px paths), 16px in 32px buttons.
- [ ] Every target is at least 32x32 (24x24 for handles).
- [ ] Every icon button has a tooltip with its shortcut, `AutomationProperties.Name` and `AutomationProperties.AcceleratorKey`.
- [ ] Every action works from the keyboard; `FocusRing` shows on keyboard focus.
- [ ] Motion is 120 ms `CubicEase` `EaseOut` or none, and stops when Windows' animations are off.
- [ ] Floating windows are excluded from capture and don't steal focus unless they take keys.
- [ ] Strings follow section 6: sentence case, no banned words, no exclamation marks, emoji or em dashes.
- [ ] Checked in light mode, dark mode and high contrast, at 100% and 150% scaling.

---

## 8. Changes since the first draft

The spec says to change this file when a rule turns out to be wrong for a real screen. These are the changes made while building Toastie 0.1, and why.

| Section | Was | Now | Why |
|---|---|---|---|
| 4.6, 4.9 | The selection gets handles when the drag ends; Enter captures | Screenshots and Copy text capture when you let go of the mouse. Recording and scrolling capture keep the handles and wait for Enter | Waiting for Enter after every screenshot is a step nobody needs; CleanShot and Snipping Tool capture on release. For a recording the area matters more and you start it once, so the adjust step stays |
| 4.6 | Loupe readout is one 24px strip | Two lines, 40px: coordinates, then the swatch and hex value | Four-digit coordinates, the swatch and the hex value don't fit in 120px on one line |
| 4.6 | "Freeze the screen" off gives a live overlay | The live overlay copies the screen again 15 times a second and shows that | The overlay windows are kept out of captures, so the screen under them can be read without `AllowsTransparency`, which section 1.4 rules out |
| 3 (item 5), 4.2 | No shadows | Still none in Toastie's chrome. A shadow is an option, off by default, on content: window captures, the editor's background frame and Studio's frame | People ask for it on the picture they're making. It's their content, like the annotation colours |
| 5.1 | Tray rows as listed | Adds "Capture a scrolling page", "Capture history", and "Bring back the last thumbnail" and "Toastie x.y is available" when they apply | Every capture mode belongs in the menu; the history and restoring a closed thumbnail need a way in |
| 5.2 | Settings rows as listed | Adds "Save to the captures folder", "Keep history for", a Window captures group, an Uploads group, GIF width and a Text recognition row. Window and scrolling shortcuts exist but are unset by default | Each is a choice a person needs; unset shortcuts avoid claiming keys nobody asked for |
| 5.4 | An "Options" drop-down on the capture bar | Options are icons on the bar (section 5.4 rewritten) | Requested: options visible at a glance, as in other capture toolbars |
| 5.5 | Up to three thumbnails, with a timer option | They stay until closed, stack up to four, and follow you between monitors (section 5.5 rewritten) | Requested |
| 5.7 | Tool letters V A R O L P T H B N M C | Adds S for the spotlight. B is one tool, blur or pixelate, chosen in the style strip. "Hide private details" and "Copy text" sit at the right of the toolbar. With Background on, the canvas shows the finished picture | The spotlight is a tool of its own; blur and pixelate do the same job |
| 5.8 | The camera bubble is part of the recording | The camera is recorded to its own file and added when the video is made. The bubble is a preview, kept out of the recording | So Studio can change the camera's shape, size and corner afterwards, as section 2.2 promises |
| 5.8 | The bar closes on Stop | It turns into "Saving the recording, 40%" while the video is made | Making the finished video takes a few seconds; the bar is where you're looking |
| 6.4 | "Recording starts in 3. Esc cancels." | The tile shows the number; the caption under it reads "Recording starts soon. Esc cancels." A self-timer for screenshots doesn't take the keyboard and says "Click to cancel." | The number is already on the tile. A self-timer has to leave the keyboard with your app, or you couldn't open the menu you're timing |
| 3 (item 1), 4.2 | Background presets are solids only | Nine gradient backgrounds as well, in the editor and Studio | Requested. They are content, like annotation colours, so the chrome stays monochrome. Section 4.2 sets what they may look like |
| 4.2 | "Custom" opens the Windows colour dialog | Toastie's own colour picker: a 240x160 saturation and brightness square, a hue strip, the hex value in `Mono`, the annotation colours and the last seven colours picked. `Surface`, 1px `Ink3`, one `Solid` ("Use colour") | The Windows dialog is from another era and doesn't follow light or dark mode |
| 4.2 | Gradient presets only | You can make your own gradients (two to four colours and a direction, CSS angles) and turn the grain off. Your gradients sit after the presets; right-click one to edit or delete it | Requested |
| 5.7 | One toolbar row, 48 tall | The toolbar's groups wrap onto more rows when the window is narrow | Fixed-width groups were cut off in small windows |
| New | | While a scrolling capture runs, a panel beside the area (280 wide) shows a 240px-wide preview of the page so far, kept scrolled to the newest part, above the status and Cancel and Done. It's built a few rows at a time, so it costs the same however long the page gets | Requested: you can see what's been captured and stop at the right place |
| New | | Capture history window: a dot-canvas header (70 tall, title 20 SemiBold), All, Screenshots and Recordings chips, cards 236 wide on `Surface` with radius 8, and a footer of keyboard hints in 12 `Ink2` | The history needed a screen; it borrows Brisket's shelf cards and footer |