# Changelog

All notable changes to Magitech Browser are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.4.0] - 2026-12-31

### Added

- `Ctrl++` / `Ctrl+-` / `Ctrl+0` page zoom controls with per-tab zoom state, reapplication after navigation, and a temporary zoom indicator.
- `Ctrl+Shift+W` closes the window and `Ctrl+Shift+T` reopens the most recently closed tab, restoring its URL, title, and zoom (up to 25 closed tabs); reopening after the last tab was closed replaces the automatic start page.
- Browser shortcuts now work whenever any part of the Magitech Browser window was last focused (page, address bar, find bar, tab strip, toolbar, title bar, or sidebar). Showing the window via its toggle keybind or corner icon grabs that focus automatically.

### Changed

- Hiding the window via the toggle keybind, corner icon, or Escape preserves the browser session and open tabs. Closing it via X or `Ctrl+Shift+W` stops the browser and reopens the last page next time.
- Removed the **Keep browser running when window is closed** setting; hide versus close behavior is now fixed.

### Fixed

- Fixed YouTube playback stopping after roughly 45 seconds with a player error. Chromium was launching in automation mode (`--enable-automation` and port-0 remote debugging), which sets `navigator.webdriver`; it now uses an explicit localhost debugging port and consistent user-agent client hints.

## [1.3.0] - 2026-12-29

### Added

- `Ctrl+F` in-page find bar with live match highlighting, result count, Prev/Next controls, Enter/Shift+Enter navigation, and Escape/X to close.
- Find highlights are cleared automatically when navigating, switching tabs, or leaving the Browser sidebar tab.

### Changed

- Replaced the titlebar emblem with the custom 96×96 Magitech Browser icon, with the emblem shifted slightly downward.
- Replaced the painted globe corner icon and sidebar tab icon with a shared, padded 32×32 beige wireframe globe derived from the new window icon.

## [1.2.0] - 2026-12-25

### Changed

- Running Blish HUD as administrator now disables Magitech Browser completely before any browser session starts and shows a dedicated notice explaining how to re-enable it; replaced the old in-window warning strip.
- Updated the Favorites heart icon to a beige tint matching the other sidebar icons.
- Switched screencast JPEG decoding from GDI+ to Windows Imaging Component (WIC) via the `SharpDX.Direct2D1` assembly supplied by Blish HUD, making decode+copy roughly 2.1× faster.
- Removed the per-pixel BGRA→RGBA swizzle by uploading frames directly as BGRX (`SurfaceFormat.Bgr32`) with row copies, making the copy stage roughly 4.7× faster.

## [1.1.0] - 2026-12-23

### Added

- **Added to Favorites** confirmation toast when saving a page.
- **Reset to Defaults** button in the Settings tab while preserving saved favorites.
- Administrator warning banner when Blish HUD is running elevated.

## [1.0.0] - 2026-12-22

### Added

- Headless Edge/Chrome browser embedded in a tabbed Guild Wars 2-style Blish HUD window using PuppeteerSharp/CDP.
- Browser page tabs, navigation toolbar, address/search bar, mouse/wheel/keyboard/text input forwarding, and web page audio.
- Persistent isolated browser profile, automatic browser detection (Windows and Wine/Proton paths), stale profile lock recovery, and configurable browser executable path.
- Favorites sidebar with Guild Wars 2, Guild Wars 2 Wiki, and Blish HUD defaults; add current page, open in new tab, and remove favorites.
- In-window Settings tab, corner icon, configurable `Ctrl+Shift+O` toggle hotkey, large titlebar emblem, and pause/resume behavior for reduced memory usage.
- Requires Blish HUD 1.3.2 or newer.
