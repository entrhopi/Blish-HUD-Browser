# Browser (Blish HUD module)

Browse the web without leaving Guild Wars 2.

`Browser` is a Blish HUD module targeting **.NET Framework 4.7.2**. It drives the
Microsoft Edge or Google Chrome installation that is already on your machine in
headless mode through **PuppeteerSharp** (Chrome DevTools Protocol), captures the
page with `Page.startScreencast`, and renders the frames inside a native-looking
Blish HUD window. Mouse, wheel and keyboard input is forwarded to the page.

Because no browser engine is bundled, the module stays small and automatically
benefits from the security updates of the installed browser.

## Features

- Blish HUD window with tabs, back/forward, reload/stop, address/search bar
- Full JavaScript/CSS rendering using the installed Edge or Chrome
- Mouse, wheel, keyboard and text input forwarding
- Persistent, isolated browser profile (cookies/login survive restarts, separate
  from your normal browser profile)
- Automatic browser detection (Edge, Chrome, Brave, Chromium; Windows and common
  Wine/Proton paths) plus an optional manual path override in module settings
- Corner icon and configurable hotkey (default `Ctrl+Shift+O`) to toggle the window
- Pauses the browser when the window is closed to keep memory usage low

## Requirements

- Blish HUD 1.2.0 or newer
- Microsoft Edge or Google Chrome installed (or a Chromium-based browser with a
  compatible DevTools Protocol implementation)

## Build

```powershell
dotnet build Browser.csproj -c Release
```

The packaged module is written to `bin\x64\Release\Browser.bhm`.

> **Why PuppeteerSharp 18.x?**
> Blish HUD embeds `System.Text.Json` 5.0 (via Costura.Fody) and resolves it
> before module-local assemblies. PuppeteerSharp 18.x is the newest release line
> that uses `Newtonsoft.Json`; newer releases require `System.Text.Json` 8+ and
> fail to load inside Blish HUD.

## Install

Copy `Browser.bhm` into Blish HUD's `modules` folder, or load it directly for
development:

```powershell
"Blish HUD.exe" --module "C:\path\to\Browser.bhm"
```

## Settings

| Setting | Default | Description |
| --- | --- | --- |
| Start page | `https://duckduckgo.com/` | Page opened when a new tab starts |
| Search URL | `https://html.duckduckgo.com/html/?q={0}` | Used when the address bar text is not a URL; `{0}` is the URL-encoded query |
| Browser executable path | *(auto)* | Optional full path to `msedge.exe`/`chrome.exe` (or a Linux browser binary under Wine) |
| Toggle window keybind | `Ctrl+Shift+O` | Global hotkey that shows/hides the browser |
| JPEG frame quality | `80` | Screencast quality (30-95); higher is sharper but uses more CPU |
| Max frame rate | `30` | Maximum decoded screencast frames per second |
| Keep browser running when window is closed | `false` | Keep the headless browser alive while the window is hidden |

## Controls

- **Click inside the page** to give it keyboard focus. A blue border shows that
  the page receives keyboard input; all typed keys are blocked from reaching the
  game while focused.
- **Escape** releases keyboard focus (and closes the window if the page is not
  focused).
- **Ctrl+L** focuses the address bar, **Enter** navigates, **F5 / Ctrl+R**
  reloads, **Alt+Left / Alt+Right** go back/forward, **Ctrl+T** opens a new tab,
  **Ctrl+W** closes the active tab, **Ctrl+Tab / Ctrl+Shift+Tab** switch tabs.
- **Back / Fwd / Reload** buttons work as expected; while a page is loading the
  Reload button turns into Stop.

## Linux / Wine notes

Blish HUD runs on Linux through Wine/Proton. The module looks for browsers in
common Windows locations and in `Z:\usr\bin`, `Z:\snap\bin`, etc. Installing
Edge or Chrome inside the Wine prefix, or setting the browser path explicitly in
the module settings, is the most reliable setup. If you are running under Wine,
the module automatically passes `--no-sandbox` and `--disable-gpu`.

## Limitations

- Audio from web pages is muted (`--mute-audio`); Blish HUD has no web audio
  output pipeline.
- Native browser dialogs (alert/confirm/prompt) are auto-handled; alerts and
  leave-page prompts are accepted, confirm/prompt dialogs are dismissed.
- Downloads are not surfaced in the UI.
- Holding a letter key does not auto-repeat inside web page inputs (Blish HUD's
  keyboard hook only reports key-down once); Backspace/Delete/arrow keys do
  repeat.
- `Tab` is not blocked from reaching Guild Wars 2 because Blish HUD's keyboard
  hook ignores Tab even while a text input listener is active.

## License

MIT
