# WidgetDesk

Eight independent desktop widgets for Windows 11, built with **WinUI 3** (Windows
App SDK) and the same **acrylic** material the Windows 11 Start menu uses. Each
one sits on the desktop behind your apps, can be resized, moves on its own, snaps
to its neighbours, stacks like an iOS widget, and starts with Windows.

![eight acrylic widgets on the desktop](docs/preview.png)

## Widgets

| Widget | What it does |
| --- | --- |
| **Clock** | Time, seconds, weekday, date. |
| **Weather** | Conditions, feels-like, high/low, humidity; auto-located or set a city. Open-Meteo, no key. |
| **Music** | Now-playing with album art, progress, play/pause/skip from the system transport controls. |
| **Mouse macros** | Profile selector (Work / Edit / Media by default) with macro buttons that send key combos. |
| **Volume** | Master volume, mute and per-app volume for active audio sessions (EarTrumpet-style). |
| **Stream deck** | 12-button action grid: launch apps, open URLs, send macros/media keys. |
| **Ask AI** | Free AI out of the box (no key), plus OpenAI, Anthropic, Gemini, OpenRouter, OpenCode and custom endpoints; models are discovered from the API. |
| **Audio devices** | Switch the default output and input device from dropdowns. |

![settings window](docs/settings.png)

## Using it

- **Move** — drag any card. It snaps to other widgets' edges, centres and the
  12px adjacency gap, plus the screen edges, within 12px.
- **Resize** — drag the ◢ grip in a card's bottom-right corner. Each widget has
  its own minimum and maximum size, and the size is remembered.
- **Stack** — drag one widget onto another (at least ~35% overlap). They become
  one card; the widget you dropped onto stays in front and a `‹ 1 / 2 › ×` badge
  appears. **Swipe left/right** — or use the chevrons — to page through it with an
  iOS-style content fade — the card stays put while its content fades and slides out, then the next fades in. Click the **×** (or
  right-click ▸ Remove from stack) to pull the current widget back out. Moving or
  resizing a stack affects the whole group.
- **Right-click** a card for settings, per-widget toggles, unstack, reset layout,
  autostart and exit. **Widgets ▸** toggles each one.
- **Tray icon** mirrors the menu, so hidden widgets can be restored.

The **Ask AI** card is the one activatable window: click the input to focus it and
type, Enter sends. Everything else never steals focus.

## AI providers

WidgetDesk works out of the box with a **free, no-key AI** (no account needed),
and speaks the native protocols for:

| Provider | Key / endpoint |
| --- | --- |
| **Free (no key)** | Pollinations, `https://text.pollinations.ai`; default model `openai-fast`. |
| **OpenAI** | `sk-…` keys; default model `gpt-4o-mini`. |
| **Anthropic** | `sk-ant-…` keys; `claude-3-5-haiku-latest` by default. |
| **Google Gemini** | `AIza…` keys; `gemini-2.0-flash` by default. |
| **OpenRouter** | `sk-or-…` keys; `https://openrouter.ai/api/v1`. |
| **OpenCode Go** | `oc_…` keys; `https://opencode.ai/zen/go/v1` (sends `x-opencode-session`). |
| **OpenCode Zen** | `oc_…` keys; `https://opencode.ai/zen/v1` for balance-billed models. |
| **Custom / local** | Any OpenAI-compatible endpoint (Ollama, LM Studio, Groq, …). |

- **No key?** The provider resolves to **Free** automatically, so the widget is
  usable immediately. The free service is third-party and rate-limited; for
  unlimited use, connect your own key.
- **Auto-detect** picks the provider from the key prefix (`sk-ant-`, `AIza`,
  `sk-or-`, `oc_` → OpenCode **Go**). A `Custom` provider with an empty URL also
  falls back to key detection, so an OpenCode key never accidentally goes to
  OpenAI.
- **OpenCode Go models**: Go covers a specific set (e.g. `deepseek-v4.1-flash`).
  Zen-only models such as `gpt-6-luna` are billed from your balance, not Go — pick
  a Go model (or add balance) if you see a 402.
- **Model discovery** — press ↻ next to *AI model* (or enter a key) and WidgetDesk
  fetches the provider's `/models` catalog and offers it as suggestions; you can
  still type any model id the API supports.
- The custom base URL is optional and only shown for `Custom`; every other
  provider uses its built-in URL. Keys are DPAPI-encrypted.

## Configuration

Settings, positions and logs live in `%LOCALAPPDATA%\WidgetDesk\`:

```jsonc
{
  "AiProvider": "free",
  "AiModel": "openai-fast",
  "AiBaseUrl": "",
  "MouseProfile": "Work",
  "MouseProfiles": [
    { "Name": "Work", "Macros": [ { "Label": "Copy", "Keys": "CTRL+C" } ] }
  ],
  "StreamDeckActions": [
    { "Title": "Spotify", "Icon": "\uE8D6", "Type": "launch", "Value": "spotify:" },
    { "Title": "Snip", "Icon": "\uE722", "Type": "macro", "Value": "WIN+SHIFT+S" }
  ],
  "Stacks": [
    { "Widgets": ["Clock", "Weather"], "Active": "Clock",
      "X": 924, "Y": 16, "WidthDip": 272, "HeightDip": 160 }
  ]
}
```

- **Macro keys**: `CTRL+SHIFT+S`, `WIN+L`, `ALT+TAB`, `F5`, `PLAYPAUSE`,
  `NEXTTRACK`, `PREVTRACK`, `MUTE`, `VOLUP`, `VOLDOWN`.
- **Deck action types**: `launch` (exe/protocol), `url`, `macro`.
- **Icons** are Segoe Fluent Icons glyphs; invalid glyphs are repaired from the
  built-in defaults on the next launch.
- **Layout is saved automatically** on every move, resize, stack change and
  unstack: positions, per-widget sizes, stack membership, the active member and
  the stack geometry all survive a restart.

## Design

The reference is the Windows 11 Start menu: rounded acrylic with the wallpaper
visibly blurred through it, no hard outline, generous padding, standard controls.

- **Acrylic, not Mica.** Mica's tint is deliberately heavy and reads as a flat dark
  card on a desktop surface. The widgets use `DesktopAcrylicController` directly
  (`AcrylicBackdrop`) with a low tint (`TintOpacity` 0.22 dark / 0.35 light), so
  the blurred wallpaper shows through while text stays legible.
- **No edge.** The 1px `WS_DLGFRAME` WinUI leaves on borderless windows is
  stripped; the acrylic surface is the edge. Corners are DWM-rounded at 8px.
- **Theme-aware** — system light/dark, `TextFillColor*`,
  `AccentFillColorDefaultBrush`, `ControlFillColor*`, high contrast.
- **Type ramp** — Segoe UI Variable, 12px captions, 14px body/title, display size
  only for the clock; 12/16/24px spacing.
- **Standard controls** — `Button`, `TextBox`, `AutoSuggestBox`, `ComboBox`,
  `Slider`, `ToggleSwitch`, `MenuFlyout`; icon buttons have automation names.
- **Behaviour** — no taskbar or Alt+Tab entry; non-interactive widgets are
  `WS_EX_NOACTIVATE` and re-asserted to the bottom of the z-order every second so
  acrylic samples the desktop. Hidden stack members are disabled as well as
  hidden so their input islands cannot swallow clicks.

## Install / run

```
%LOCALAPPDATA%\Programs\WidgetDesk\WidgetDesk.exe
```

A Start Menu shortcut is created for it, and it registers in
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`--startup`).

### Build from source

Requires the .NET 8 SDK. The app is self-contained.

```powershell
.\build.ps1            # build, publish, install to %LOCALAPPDATA%\Programs\WidgetDesk
.\build.ps1 -NoInstall # publish to .\dist only
```

### Tests

```powershell
cd tests\SnapTests;  dotnet run -c Release   # alignment geometry (8 checks)
cd tests\AudioTests; dotnet run -c Release   # Core Audio devices/volume/sessions
cd tests\MacroTests; dotnet run -c Release   # sends CTRL+C after a 5s delay
cd tests\AiTests;    dotnet run -c Release   # provider/model resolution (12 checks)
```

## How it works

- **Windows**: one top-level WinUI `Window` per widget, borderless, tool-window,
  kept at the absolute bottom via `WM_WINDOWPOSCHANGING`.
- **Resizing**: a pointer-driven grip updates a per-widget DIP size, clamped to
  per-widget limits and persisted.
- **Stacking**: groups are stored in settings, applied on startup, and moved as a
  unit. Members keep their own sizes; paging fades/slides the content and morphs
  the card between member sizes.
- **Audio**: Core Audio COM (`IMMDeviceEnumerator`, `IAudioEndpointVolume`,
  `IAudioSessionManager2`, `IPolicyConfig`).
- **Macros**: `SendInput` with scan codes; the previously focused app is restored
  before sending.
- **AI**: OpenAI / Anthropic / Gemini / OpenRouter / OpenCode / compatible
  clients, with live `/models` discovery.

**Memory**: eight acrylic surfaces cost roughly 60–120 MB idle, with peaks around
250 MB while caches are hot; a two-minute `EmptyWorkingSet` timer returns pages.

## Known limitations

- Win+D's desktop peek hides all top-level windows, so the widgets vanish during
  the peek and return when it ends. Acrylic requires top-level windows.
- The mouse widget sends macros; it cannot change on-board DPI or hardware
  profiles without a vendor SDK (Logitech/Razer/etc.).
- Swiping horizontally on a stack pages it; drag vertically (or diagonally) to
  move the stack.
- Chat requires a key that is valid for the selected provider; the model list can
  be public even when chat keys are restricted.
- Positions are stored in physical pixels; DPI changes are handled on
  `WM_DPICHANGED`.

## Uninstall

```powershell
Remove-Item "$env:LOCALAPPDATA\Programs\WidgetDesk" -Recurse
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\WidgetDesk.lnk"
Remove-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name WidgetDesk
```
