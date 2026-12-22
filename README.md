# Darkshot

A screenshot tool for Windows and Mac. Press a key, drag, draw if you want, copy. It records GIFs too.
It lives in the tray or menu bar, and everything happens on your computer: nothing is uploaded.

![Taking a screenshot: press PrtScn, drag, draw an arrow, type, hide the email addresses, number the steps, and copy](docs/demo.gif)

**[Download for Windows](https://github.com/msa206/darkshot/releases/download/windows-1.3.0/Darkshot-windows.zip)**
([how to install it](#install-on-windows)) · **[Install on a Mac](#install-on-a-mac)**

## What it does

| | |
|---|---|
| ![A screenshot with an arrow, a box, text, a highlight, steps, stamps and pixelated email addresses](docs/annotate.png) **Draw on it.** Arrows, boxes, text, a highlighter, and pixelate for what nobody should read. | ![The window under the mouse is lit up and the rest of the screen is dark](docs/window.png) **Click a window** to take just that window, or drag over any part of the screen. |
| ![A number circled with the pen, and two straight lines](docs/pen.png) **Pen and lines.** The pen steadies your hand. Hold `Shift` for a perfectly straight line. | ![Four arrows from thin to thick, next to the color palette with a hex code and a size](docs/palette.png) **Any color, any thickness.** Pick a color or type its hex code, and scroll to go thinner or thicker. |
| ![A selected arrow with a dot at each end](docs/change.png) **Change what you drew.** Move it, reshape it, give it another color, or type in a text again. | ![Drawings disappear one by one with Ctrl Z, and come back with Ctrl Y](docs/undo.gif) **Undo and redo** everything you draw, move and erase. |
| ![Numbered steps and six kinds of stamps next to the rows of a table](docs/stamps.png) **Steps and stamps.** Steps count up by themselves, and renumber when you erase one. | ![A screenshot opened again with Ctrl Alt PrtScn, with its drawings](docs/reopen.png) **Open the last one again.** Your drawings are still there to change, and you can copy it once more. |
| ![Two screens. The right one is selected with Alt 2](docs/screen.png) **Take a whole screen** with one shortcut. Each screen has its own number. | ![A message that says Saved, with the name of the file](docs/save.png) **Save it.** Click the message to see the file in its folder. |
| ![The button that saves and copies the file path](docs/path.png) **Copy the file path** in one go, to paste it into another app. | ![A selection over the text of a note](docs/text.png) **Copy text** out of pictures, videos, and anything else you can see but not select. |
| ![A magnifier with the pixels around the mouse and the color #976988](docs/color.png) **Pick a color** from anywhere on the screen, with the pixels zoomed in. A click copies it. | ![A button being measured, 110 by 36 pixels](docs/ruler.png) **Measure things.** Point at something to get its size, or drag a box. |
| ![A red frame around a chart, with the time, the file size, and buttons to stop or discard](docs/record.png) **Record a GIF** of any part of the screen. It's on the clipboard when you stop. | ![The menu of the icon next to the clock](docs/menu.png) **Everything is in the menu too.** On Windows, right-click the icon next to the clock. A normal click takes a screenshot. |
| ![A long web page as one picture, in a window with the drawing tools](docs/scroll.png) **Scrolling capture.** Scroll down a page, and it becomes one tall picture you can draw on. | ![Settings with a box for each hotkey, the save folder and the default color](docs/settings.png) **Make it yours.** Every hotkey, where files go, and the color you start with. |

The pictures are from the Windows version. The keys for all of it are below.

Both versions do the same things, but each is its own app made for its system: C# and WPF in `windows/`, Swift and AppKit
in `mac/`.

## Keys

| Anywhere | Windows | Mac |
|---|---|---|
| Take a screenshot | `PrtScn` or `Win Shift Z` | `⌘ ⇧ 2` or `⌃ ⇧ Z` |
| Take a screenshot of one screen, with all of it selected. `1` is the screen on the left | `Alt 1`, `2`, `3`… | `⌃ ⌥ 1`, `2`, `3`… |
| Open the last screenshot again, to change its drawings or copy it once more | `Ctrl Alt PrtScn` | `⌃ ⌥ Z` |
| Record a GIF. The same keys stop it | `Win Shift G` | `⌃ ⇧ G` |
| Copy text from the screen | `Ctrl PrtScn` | `⌃ ⇧ T` |
| Pick a color | `Shift PrtScn` | `⌃ ⇧ C` |
| Ruler | `Ctrl Shift PrtScn` | `⌃ ⇧ R` |

All of these can be changed in Settings.

| While taking a screenshot | |
|---|---|
| Click a window | Select it |
| `Ctrl C` / `⌘ C`, `Enter`, or double-click | Copy |
| `Ctrl S` / `⌘ S` | Save |
| `Ctrl Shift C` / `⇧ ⌘ C` | Save and copy the file path |
| `G` | Copy the text in the selection |
| `S` | Scrolling capture. You scroll down, Darkshot joins what goes by into one tall picture. `Enter` when you're done |
| `F` | Record the selection as a GIF. It starts after 3 seconds, and ends up in the folder and on the clipboard |
| `Ctrl A` / `⌘ A` | Select the whole screen. On Windows, again for all screens |
| `C` | Color picker, with the pixels around the mouse zoomed in. `C` again goes back |
| `M` | Switch to the ruler |
| `A` `R` `L` `P` `H` `T` `N` `I` `B` | Arrow, box, line, pen, highlighter, text, numbered steps, stamps, pixelate |
| `N`, then type a number | Continue the steps from that number. Point at a step first to change that one |
| `I`, then `1` to `6` | Pick a stamp: check, cross, warning, question, star or mouse pointer |
| `V` | Change what's drawn. Click a drawing to select it, then drag it or use the arrow keys to move it |
| Drag a dot on the selected drawing | Reshape it |
| Pick a color or scroll with a drawing selected | Give it that color, or make it thinner or thicker |
| Double-click a text | Type in it again |
| Right-click a drawing, or select it and press `Delete` | Erase it. When it's a step, the ones after it move up |
| Scroll wheel | Thinner or thicker. The dot at the mouse is as thick as the line |
| `Shift` while drawing | Straight lines and squares |
| `Ctrl Z`, `Ctrl Y` / `⌘ Z`, `⇧ ⌘ Z` | Undo, redo |
| Arrow keys | Move the selection. With `Shift` resize it, with `Ctrl` / `⌘` go 10 pixels at a time |
| Right-click anywhere else | Step back: put the tool away, clear the selection, close |
| `Esc` | Let go of the selected drawing, or else close |

## Install on a Mac

Needs macOS 14 or newer, Apple silicon or Intel. Paste this in Terminal:

    curl -fL https://github.com/msa206/darkshot/releases/latest/download/Darkshot-mac.zip -o /tmp/Darkshot-mac.zip && ditto -x -k /tmp/Darkshot-mac.zip /Applications && open /Applications/Darkshot.app

The same line updates it later. Quit Darkshot first.

The first time, macOS asks two things:

1. **Screen recording.** Turn on Darkshot, then choose Quit & Reopen.
2. **"Darkshot is requesting to bypass the system private window picker."** Choose Allow. Every screenshot app gets this
   question, and macOS repeats it now and then.

You can also download the zip from the [Releases](https://github.com/msa206/darkshot/releases) page in a browser. Then macOS
refuses to open it at first, because Darkshot isn't registered with Apple. Choose Open Anyway in System Settings, under
Privacy & Security.

## Install on Windows

Needs 64-bit Windows 10 or 11.

1. Download [Darkshot-windows.zip](https://github.com/msa206/darkshot/releases/download/windows-1.3.0/Darkshot-windows.zip).
2. Right-click it and choose Extract All.
3. Open `Install` in the new folder. Darkshot starts right away, and it's in the Start menu from then on.

Windows may say that it protected your PC, because Darkshot isn't registered with Microsoft. Choose More info, then Run anyway.

To update, do the same with the newer zip. Your settings stay.

To uninstall: turn off "Start with Windows" in Settings, quit from the tray menu, and delete
`%LOCALAPPDATA%\Programs\Darkshot`, `%APPDATA%\Darkshot` and the Start menu shortcut.

## Build the Windows version

In the `windows` folder:

    .\build.ps1              build, install to %LOCALAPPDATA%\Programs\Darkshot, and start it
    .\build.ps1 -OutputOnly  only build
    .\build.ps1 -Package     make the zip for a release
    .\build.ps1 -Test        only run the tests

It needs the .NET 10 SDK. The installed app doesn't need anything.

To release it, change the version in `Darkshot.csproj`, `app.manifest` and the links in this file, then:

    .\build.ps1 -Package
    gh release create windows-1.3.0 artifacts\Darkshot-windows.zip --title "Darkshot 1.3.0 for Windows" --latest=false

**Keep `--latest=false`.** The Mac install line downloads from the latest release, so that has to be a Mac one.

## Build the Mac version

On a Mac with Xcode: `mac/build.sh --install`. Without one, GitHub does it:

    gh workflow run mac.yml                    test, build, and use the app on real Macs with a simulated mouse and keyboard
    gh workflow run mac.yml -f release=true    the same, and publish it as a release

Change the version in `mac/Resources/Info.plist` before a release. This only runs by hand: in a private
repo, GitHub charges for Mac minutes.

## How it's put together

Files with the same name do the same thing in both versions. `Capturer` runs a capture from hotkey to clipboard, so start
there. `OverlayView` is what you see after pressing the key: it has all the mouse and keyboard behavior and only reports what
was chosen, so tests can use it without a screen. `Stitcher` joins the frames of a scrolling capture.

**If you fix something in `Stitcher`, fix it in both.** They're the same code in two languages, with the same tests.

`GifRecorder` films an area and `GifWriter` turns it into a GIF on the way. Each frame only holds the pixels that changed, so
a still screen costs nothing. GIFs are at most 1280 pixels wide or high, 3 minutes long and 100 MB. **These two are the same
in both versions as well.**

Things that aren't obvious on Windows:

- One unit in the overlay is one physical pixel, on every monitor. Toolbars are scaled separately.
- Windows 11 gives `PrtScn` to Snipping Tool, and tells other apps that registering it worked. Darkshot turns that Windows
  setting off while it runs and puts it back when it quits. See `PrintScreenKey`.
- Darkshot's own messages can't be captured, by any screenshot tool. That's on purpose, so they never end up in a picture.
- The overlay tests save pictures to the folder in the `DARKSHOT_SNAPSHOTS` environment variable. Look at them after changing the UI.
- The pictures in this file come from `Showcase.cs`, which draws the real overlay on a made-up desktop. To make them again, run
  the tests with `DARKSHOT_SHOWCASE` set to the full path of `docs`. Git ignores pictures, so add them with `git add -f`.

Things that aren't obvious on a Mac:

- Views are in points, pictures are in pixels. There are two pixels per point on a Retina screen.
- The overlay never brings Darkshot to the front, so the app you're capturing stays as it is. That needs a private macOS
  call to change the mouse cursor. See `BackgroundCursor`.
- Scrolling captures are taken in whole points. With half ones, macOS resizes every picture a little and no two of them match.
- The app is signed with a certificate made only for Darkshot, kept in the repo's secrets. It's how macOS knows that an
  update is the same app. With another certificate, everyone has to turn on the permissions again.
- The test run on GitHub keeps its screenshots for download. Look at them after changing the UI.

## License

[MIT](LICENSE). Most of the Windows icons are from Lucide, under [their own license](LICENSES.md).
