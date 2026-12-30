<img src="docs/icon.png" alt="" width="96" align="right">

# Usage Limit Viewer

[日本語](README.md) | English

A lightweight Windows 11 tray app that shows remaining AI usage limits for your connected [T3 Code](https://github.com/pingdotgg/t3code) providers as two lines right next to the taskbar clock.

No separate logins or per-CLI setup are needed in this viewer. Only providers signed in through T3 Code appear automatically—unused or unconfigured subscriptions stay hidden.

![Taskbar display](docs/taskbar.jpg)

## Quick install

Run one line in PowerShell (no administrator rights needed):

```powershell
irm https://raw.githubusercontent.com/hinatamaxxx/usage-limit-viewer/main/get.ps1 | iex
```

It downloads the latest release from GitHub Releases, verifies its SHA-256 checksum, installs into `%LOCALAPPDATA%\Programs\UsageLimitViewer`, and enables startup on new installs.

**Or ask your agent in T3 Code** (see [AGENTS.md](AGENTS.md)):

> Install https://github.com/hinatamaxxx/usage-limit-viewer.

### Requirements

- **Windows 10 / 11** (runs on built-in .NET Framework 4.8; single ~1.4 MB executable, no extra runtime needed)
- **[T3 Code](https://github.com/pingdotgg/t3code)** installed and running with your desired providers signed in
- Optional: local Pi sign-in (`~/.pi/agent/auth.json`) if you also want monthly Google AI Ultra allowance

### Keep the display visible

In Windows **Settings → Personalization → Taskbar → Other system tray icons**, turn on **all four icons** for Usage Limit Viewer and place them side by side to form the two-line display.

## Supported quotas

Limits are read via T3 Code's official `t3 usage limits` command, so checking limits **never consumes quota** and automatically tracks whatever T3 Code supports.

| Provider | Quotas displayed | Source |
| --- | --- | --- |
| **Codex** | 5-hour session, Weekly | Via T3 Code |
| **Claude** | 5-hour session, Weekly, per-model weekly (e.g. Fable) | Via T3 Code |
| **Antigravity** | Gemini (5-hour, Weekly), Claude / GPT (5-hour, Weekly) | Via T3 Code |
| **Grok Build / Cursor** | Weekly / Overall plan allowance | Via T3 Code |
| **Other T3 Code providers** | OpenCode, Muse Code, multiple accounts, external quota sources (picked up automatically) | Via T3 Code |
| **Pi (Google AI Ultra)** | Monthly allowance and model share breakdown (shown only when Pi is signed in locally) | Local Pi auth (supplement) |

- **Unconfigured subscriptions stay hidden**: providers that are not signed in or enabled in T3 Code do not appear in the taskbar or popup (if you sign out of a provider currently shown in the taskbar, its last value stays grayed out until restarted or updated).
- With only **one** provider connected, only the top taskbar row is shown.
- Multiple accounts under the same provider name are automatically disambiguated (e.g. `Codex`, `Codex (2)`).

## Usage

![Usage popup](docs/preview-en.jpg)

| Action | Result |
| --- | --- |
| **Left-click** | Open the “Usage” popup. Click again or outside to close. |
| **Drag & drop cards** | Reorder providers: **card #1 is the top taskbar row, card #2 is the bottom row**, and card #3 onward fold to one line (click to expand). |
| **Right-click** | Shows current limits plus “Open usage”, “Open T3 Code”, “Reload latest limits”, “More”, “Updates”, and “Exit the app”. |
| **Open details on hover** | Enable under “More” to open the popup simply by hovering over the taskbar display. |

- **5-hour & weekly format**: providers with both windows display as `20%(80%)` (5-hour first, weekly in parentheses). Switch to `Weekly (5-hour) order` under **More → Value order**.
- **Polling & sleep**: reloads T3 Code's local limit cache every minute, pauses during lock/sleep, and keeps the last known values in gray while T3 Code is closed or a provider shown in the taskbar is temporarily unavailable.
- **Languages**: switch between Japanese and English under **More → Language / 言語**.

## Startup and updates

- **Startup**: toggle under **More → Start with Windows** (stays in sync with Windows **Settings → Apps → Startup**).
- **Auto-updates**: checks GitHub Releases daily, verifies SHA-256, swaps the executable, and restarts cleanly when idle (no UAC). Manage under **Updates** in the right-click menu.

## Data and security

- **No access to T3 Code secrets**: never reads T3 Code's encrypted secret files or tokens—only quota numbers returned by `t3 usage limits`.
- **No emails stored or shown**: email addresses and email-like labels from T3 responses are stripped automatically and never written to the UI, cache, or diagnostics.
- **Optional Pi supplement**: only if `~/.pi/agent/auth.json` exists, the local OAuth token is sent solely to Google's quota endpoint and never modified or logged.

### Registry and files

| Kind | Location |
| --- | --- |
| Registry | `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\UsageLimitViewer` (Installed apps entry only) |
| App binary | `%LOCALAPPDATA%\Programs\UsageLimitViewer` |
| Settings | `%APPDATA%\UsageLimitViewer\settings.json` |
| Quota cache, update record, diagnostics | `%LOCALAPPDATA%\UsageLimitViewer` |
| Start menu | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Usage Limit Viewer.lnk` |
| Startup (when enabled) | `Usage Limit Viewer.lnk` in the Startup folder |

## Uninstalling

Uninstall **Usage Limit Viewer** from Windows **Settings → Apps → Installed apps**, or run:

```powershell
& "$env:LOCALAPPDATA\Programs\UsageLimitViewer\UsageLimitViewer.exe" --uninstall --silent
```

Add `--keep-settings` to preserve settings and cached data. If you previously enabled the v2 Claude Code status line bridge, `%LOCALAPPDATA%\UsageLimitViewer\ClaudeCodeStatusLine.ps1` and the `statusLine` entry in `~/.claude/settings.json` are preserved and can be removed manually if no longer needed.

## Linux (KDE Plasma 6)

See [linux/README.md](linux/README.md) (Japanese) for the KDE Plasma 6 companion, which operates independently from Windows v3 by querying each CLI / API directly.

## Notes

- Unofficial, unsigned personal open-source project for Windows 10 / 11, unaffiliated with T3 Code (Ping Labs / T3 Tools) or any AI provider.
- Mixed-DPI multi-monitor setups are unverified.
- Provided as is under the [MIT License](LICENSE).
