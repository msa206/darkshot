# Darkshot

A screenshot tool for Windows and Mac. Press a key, drag, draw if you want, copy.
It lives in the tray or menu bar, and everything happens on your computer: nothing is uploaded.

Both versions do the same things, but each is its own app made for its system: C# and WPF in `windows/`, Swift and AppKit
in `mac/`.

## Keys

| Anywhere | Windows | Mac |
|---|---|---|
| Take a screenshot | `PrtScn` or `Win Shift Z` | `⌘ ⇧ 2` or `⌃ ⇧ Z` |
| Copy text from the screen | `Ctrl PrtScn` | `⌃ ⇧ T` |
| Pick a color | `Shift PrtScn` | `⌃ ⇧ C` |
| Ruler | `Ctrl Shift PrtScn` | `⌃ ⇧ R` |

All of these can be changed in Settings.

| While taking a screenshot | |
|---|---|
| `Ctrl C` / `⌘ C`, `Enter`, or double-click | Copy |
| `Ctrl S` / `⌘ S` | Save |
| `Ctrl Shift C` / `⇧ ⌘ C` | Save and copy the file path |
| `G` | Copy the text in the selection |
| `S` | Scrolling capture. You scroll down, Darkshot joins what goes by into one tall picture. `Enter` when you're done |
| `Ctrl A` / `⌘ A` | Select the whole screen. On Windows, again for all screens |
| `C` | Color picker, with the pixels around the mouse zoomed in. `C` again goes back |
| `M` | Switch to the ruler |
| `A` `R` `L` `P` `H` `T` `N` `I` `B` | Arrow, box, line, pen, highlighter, text, numbered steps, stamps, pixelate |
| `N`, then type a number | Continue the steps from that number. Point at a step first to change that one |
| `I`, then `1` to `6` | Pick a stamp: check, cross, warning, question, star or mouse pointer |
| Drag a step or stamp | Move it |
| Right-click a step or stamp, or point at it and press `Delete` | Erase it. The steps after it move up |
| Scroll wheel | Thinner or thicker. The dot at the mouse is as thick as the line |
| `Shift` while drawing | Straight lines and squares |
| `Ctrl Z`, `Ctrl Y` / `⌘ Z`, `⇧ ⌘ Z` | Undo, redo |
| Arrow keys | Move the selection. With `Shift` resize it, with `Ctrl` / `⌘` go 10 pixels at a time |
| Right-click anywhere else | Step back: put the tool away, clear the selection, close |

## Install on a Mac

Needs macOS 14 or newer, Apple silicon or Intel. Paste this in Terminal:

    curl -fL https://github.com/msa206/darkshot/releases/latest/download/Darkshot-mac.zip -o /tmp/Darkshot-mac.zip && ditto -x -k /tmp/Darkshot-mac.zip /Applications && open /Applications/Darkshot.app

The same line updates it later. Quit Darkshot first.

The first time, macOS asks three things:

1. **Screen recording.** Turn on Darkshot, then choose Quit & Reopen.
2. **"Darkshot is requesting to bypass the system private window picker."** Choose Allow. Every screenshot app gets this
   question, and macOS repeats it now and then.
3. **Accessibility**, the first time you use scrolling capture. That's how Darkshot scrolls for you.

You can also download the zip from the [Releases](https://github.com/msa206/darkshot/releases) page in a browser. Then macOS
refuses to open it at first, because Darkshot isn't registered with Apple. Choose Open Anyway in System Settings, under
Privacy & Security.

## Install on Windows

In the `windows` folder:

    .\build.ps1              build, install to %LOCALAPPDATA%\Programs\Darkshot, and start it
    .\build.ps1 -OutputOnly  only build
    .\build.ps1 -Test        only run the tests

It needs the .NET 10 SDK. The installed app doesn't need anything.

To uninstall: turn off "Start with Windows" in Settings, quit from the tray menu, and delete
`%LOCALAPPDATA%\Programs\Darkshot`, `%APPDATA%\Darkshot` and the Start menu shortcut.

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

Things that aren't obvious on Windows:

- One unit in the overlay is one physical pixel, on every monitor. Toolbars are scaled separately.
- Windows 11 gives `PrtScn` to Snipping Tool, and tells other apps that registering it worked. Darkshot turns that Windows
  setting off while it runs and puts it back when it quits. See `PrintScreenKey`.
- Darkshot's own messages can't be captured, by any screenshot tool. That's on purpose, so they never end up in a picture.
- The overlay tests save pictures to the folder in the `DARKSHOT_SNAPSHOTS` environment variable. Look at them after changing the UI.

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
