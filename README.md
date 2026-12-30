# Magitech Browser (Blish HUD module)

Browse the web without leaving Guild Wars 2.

`Magitech Browser` is a Blish HUD module targeting **.NET Framework 4.7.2**. It drives the
Microsoft Edge or Google Chrome installation that is already on your machine in
headless mode through **PuppeteerSharp** (Chrome DevTools Protocol), captures the
page with `Page.startScreencast`, and renders the frames inside a native-looking
Blish HUD window. Mouse, wheel and keyboard input is forwarded to the page.

Because no browser engine is bundled, the module stays small and automatically
benefits from the security updates of the installed browser. Screencast JPEG
frames are decoded with the Windows Imaging Component (WIC) via the
`SharpDX.Direct2D1` assembly supplied by Blish HUD, then uploaded directly as
BGRX pixels without a channel swizzle.

## Features

- Tabbed Guild Wars 2-style window with a sidebar for **Browser** (page tabs, navigation toolbar, address bar, **Favorite**), **Favorites** (saved pages; defaults are Guild Wars 2, the Guild Wars 2 Wiki and Blish HUD) and **Settings**
- Browser tab with its own page tabs, back/forward, reload/stop, address/search bar
- Full JavaScript/CSS rendering using the installed Edge or Chrome
- Web page audio through the default Windows output device
- Mouse, wheel, keyboard and text input forwarding
- Persistent, isolated browser profile (cookies/login survive restarts, separate
  from your normal browser profile)
- Automatic browser detection (Edge, Chrome, Brave, Chromium; Windows and common
  Wine/Proton paths) plus an optional manual path override in the module's Settings tab
- Corner icon and configurable hotkey (default `Ctrl+Shift+O`) to toggle the window
- Pauses the browser when the window is closed to keep memory usage low

The corner icon and Browser sidebar tab icon share the same 32×32 beige
wireframe globe texture (`browser-tab-icon.png`) from the Magitech Browser
icon. The Favorites tab uses a beige-tinted 32×32
version of the Guild Wars 2 heart icon `156627`
(`browser-favorites-icon.png`) so it matches the other sidebar icons. The
titlebar emblem is the custom Magitech Browser icon
(`browser-emblem.png`), resized to a 96×96 transparent texture and drawn as
an unclipped badge at the top-left corner so it can extend beyond the window
frame.

## Requirements

- Blish HUD 1.3.2 or newer
- Microsoft Edge or Google Chrome installed (or a Chromium-based browser with a
  compatible DevTools Protocol implementation)

> **Administrator warning:** If Blish HUD is running as administrator,
> Magitech Browser is disabled because the headless browser would inherit the
> same elevation. Instead of the browser window, a large message explains that
> browsing the internet with elevated privileges is strongly discouraged.
> Restart Blish HUD without administrator privileges to use the module.

## Build

```powershell
dotnet build Browser.csproj -c Release
```

The packaged module is written to `bin\x64\Release\Browser.bhm`.

## Debugging

`Properties\launchSettings.json` provides two Visual Studio debug profiles that launch
Blish HUD from `C:\Projects\Blish.HUD\Blish HUD.exe`:

- **Run with Blish HUD** – overlays Guild Wars 2 with the freshly built debug module.
- **Run with Powershell HUD** – overlays a PowerShell console instead of the game:

  ```text
  --debug --module "$(ProjectDir)$(OutputPath)$(TargetName).bhm" -p powershell -w ConsoleWindowClass
  ```

Select the profile from Visual Studio's debug target dropdown and press **F5**. The
module path is generated from `$(ProjectDir)$(OutputPath)$(TargetName).bhm`, so it
follows the active build configuration automatically.

For UI testing, setting the environment variable `BLISH_BROWSER_AUTOSHOW=1`
opens the Magitech Browser window automatically once the module has loaded.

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

The module's browser profile (cookies, cache, local storage) lives in Blish
HUD's registered `browser` directory, normally
`<Blish HUD settings>\browser\profile`. Delete that folder to reset the module's
browsing data.

## Settings

All settings live in the **Settings** sidebar tab of the Magitech Browser window.
Blish HUD's built-in module settings page shows an **Open Magitech Browser Settings**
button that opens that tab directly. The **Reset to Defaults** button restores
all settings on that tab to their defaults; saved favorites are kept.

| Setting | Default | Description |
| --- | --- | --- |
| Start page | `https://duckduckgo.com/` | Page opened when a new tab starts |
| Search URL | `https://html.duckduckgo.com/html/?q={0}` | Used when the address bar text is not a URL; `{0}` is the URL-encoded query |
| Browser executable path | *(auto)* | Optional full path to `msedge.exe`/`chrome.exe` (or a Linux browser binary under Wine) |
| Toggle window keybind | `Ctrl+Shift+O` | Global hotkey that shows/hides the browser; hiding keeps the session and tabs alive |
| JPEG frame quality | `80` | Screencast quality (30-95); higher is sharper but uses more CPU |
| Max frame rate | `30` | Maximum decoded screencast frames per second |

## Controls

- **Click inside the page** to give it keyboard focus. A blue border shows that
  the page receives keyboard input; all typed keys are blocked from reaching the
  game while focused.
- **Sidebar tabs** switch between the browser, Favorites and the module Settings.
  The browser session keeps running while you visit another sidebar tab.
- **Hiding** the window with the toggle keybind, corner icon, or Escape keeps
  the browser session and open tabs alive. **Closing** it with X or Ctrl+Shift+W
  stops the browser; the last page is reopened next time.
- **Favorites** lists saved pages. Clicking a favorite opens it in a new browser
  tab; use the **X** button on a card to delete it.
- **Favorite** on the browser toolbar saves the active page to Favorites. When
  the active page is already saved, the button reads **In Favorites**. Adding a
  page shows a brief **Added to Favorites** confirmation in the browser view.
- **Escape** releases keyboard focus (and hides the window if the page is not
  focused).
- **Ctrl+L** focuses and selects the address bar (clicking the unfocused address
  bar also selects all of its text), **Enter** navigates, **F5 / Ctrl+R**
  reloads, **Alt+Left / Alt+Right** go back/forward, **Ctrl+T** opens a new tab,
  **Ctrl+Shift+T** reopens the most recently closed tab, **Ctrl+W** closes the
  active tab, **Ctrl+Shift+W** closes the window, and
  **Ctrl+Tab / Ctrl+Shift+Tab** switch tabs. These shortcuts work whenever any
  part of the Magitech Browser window was the last thing focused, not only when
  the page viewport has keyboard focus. Showing the window with its toggle
  keybind or the corner icon grabs that focus automatically.
- **Ctrl+F** opens the in-page find bar. Type to highlight matches, use
  **Enter / Shift+Enter** or **Prev / Next** to move through results, and
  **Escape** or **X** to close it.
- **Ctrl++ / Ctrl+-** zoom the page in and out; **Ctrl+0** resets zoom to 100%.
  A brief zoom indicator appears at the top-left of the page viewport.
- **Back / Fwd / Reload** buttons work as expected; while a page is loading the
  Reload button turns into Stop.

## Linux / Wine notes

Blish HUD runs on Linux through Wine/Proton. The module looks for browsers in
common Windows locations and in `Z:\usr\bin`, `Z:\snap\bin`, etc. Installing
Edge or Chrome inside the Wine prefix, or setting the browser path explicitly in
the module's Settings tab, is the most reliable setup. If you are running under Wine,
the module automatically passes `--no-sandbox` and `--disable-gpu`.

## Troubleshooting

- **"Magitech Browser unavailable" in the window** – the module could not find Edge or
  Chrome. Install one of them, or set **Browser executable path** in the module's
  Settings tab to the full path of the browser executable, then click **Reload**.
- **A site shows a bot challenge or broken layout** – make sure Edge/Chrome is
  up to date. The module strips the `HeadlessChrome` token from the user agent so
  sites see a normal desktop browser, but some sites still block automation.
- **Linux / Wine** – see the notes above; pointing the executable path setting
  at a browser installed inside the Wine prefix is the most reliable option.
- **Reset cookies/logins** – delete the `browser` directory from Blish HUD's
  registered module directories (see Install).

## Limitations

- Page audio is routed to the default Windows output device and is independent of
  Blish HUD's audio volume settings.
- Native browser dialogs (alert/confirm/prompt) are auto-handled: alerts and
  leave-page prompts are accepted, confirm/prompt dialogs are dismissed.
- Downloads are not surfaced in the UI.
- `Tab` is not blocked from reaching Guild Wars 2 because Blish HUD's keyboard
  hook ignores Tab even while a text input listener is active.
- The frame quality setting is read when a screencast starts (new tab, resize or
  reopen); max frame rate is applied immediately.
- The overlay's keyboard hook only reports one key-down per press, so the module
  emulates key repeat for held text and navigation/edit keys itself.

## License

MIT
