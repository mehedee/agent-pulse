# AgentPulse

See how much of your **Codex** and **Claude Code** allowance is left, without opening either one. AgentPulse is a small bar beside the macOS Dock, in the menu bar, on the Windows taskbar, or floating on your desktop.

![AgentPulse bar with both providers](docs/images/bar.png)

It shows the 5-hour and weekly windows for each provider: the percentage left, the time until the reset, and a colour that changes when you are running low. It reads the numbers your own Codex and Claude Code sign-ins already have. There is no AgentPulse account, no server and no telemetry.

AgentPulse is a personal, unofficial project. It is not affiliated with OpenAI or Anthropic. It does not show ChatGPT conversation limits or API usage.

## Features

- **Both providers in one place**: 5-hour and weekly allowance, countdown and reset clock time.
- **Fits where you want it**: beside the Dock (left or right), in the menu bar, on the Windows taskbar, or floating.
- **Compact menu bar item** (Mac): about 100 points wide for both providers. Three layouts: both windows stacked, 5-hour only, or just the provider with the least left.
- **Size slider**, like the Dock's. Beside the Dock, the bar never grows past the Dock's own height.
- **Clear colours**: green is fine, amber is 30% or less, red is at or below your low allowance level (10% by default).
- **Pace estimate**: tells you when you are likely to run out before the reset.
- **Alerts** for low allowance, resets, high pace and exhausted windows, with quiet hours and snooze.
- **Explains problems**: "sign-in expired", "offline" or "server error", instead of a silent dash.
- **Scheduled first message** (optional, off by default): starts your 5-hour window at a time you choose.
- **Signed updates**, checked daily. Nothing installs until you agree.

| Menu bar | Details |
| --- | --- |
| ![Menu bar item](docs/images/menubar.png) | ![Details card](docs/images/details.png) |

![Appearance settings with a live preview](docs/images/settings.png)

## Install

You need [Codex CLI](https://developers.openai.com/codex/cli/), [Claude Code](https://code.claude.com/docs/en/overview), or both, installed and signed in with a subscription plan.

- **Mac:** download the DMG from the [latest release](https://github.com/mehedee/agent-pulse/releases/latest).
- **Windows:** download the MSI from the [latest release](https://github.com/mehedee/agent-pulse/releases/latest).

### macOS 13 or later, Apple silicon

1. Open the `.dmg` and drag AgentPulse to Applications.
2. Open it. The app is not notarized by Apple, so macOS blocks the first launch.
3. If you trust the download, go to System Settings > Privacy & Security and choose **Open Anyway**. You only do this once.

For an Intel Mac, build from source (see below).

### Windows 11, 64-bit

1. Run the `.msi`. It installs for your user only and does not need administrator rights.
2. The installer is not code-signed, so SmartScreen may warn. If you trust the download, choose **More info**, then **Run anyway**.
3. Start AgentPulse from the Start menu.

Releases that support automatic updates list the files' SHA-256 checksums in `manifest.json`.

## Use

**Mac**

- Click the bar or the menu bar item for the details card. It has Refresh, Settings and Quit.
- Right-click (or Control-click) for the menu: refresh, position, settings, updates and quit.
- Lost the bar? Open AgentPulse again from Applications. That always opens Settings.

**Windows**

- Hover over the bar for details, or click to pin them.
- Right-click the bar, or click the notification icon, for the menu.
- If the taskbar has no room, the bar hides and the notification icon stays.
- Lost the bar? Open AgentPulse again from the Start menu, or choose **Bring bar back** from the notification icon.

### Settings

| Page | What is there |
| --- | --- |
| Appearance | Position, size, layout, line bars, what to show, provider order, theme, font, with a live preview |
| General | Start at login, Codex refresh interval, automatic Claude sign-in renewal |
| Providers | Show, pause, test or remove a provider |
| Alerts | Low allowance level, notification rules, quiet hours, snooze |
| Schedule | Reminder or first message at a set time and on chosen days |
| Diagnostics | Last reading, next check, and a summary you can copy without private data |
| Updates | Version, update check, release notes |

## Where the numbers come from

- **Codex**: AgentPulse asks the Codex CLI (`codex app-server`) every 5 minutes by default. No prompt is sent and no allowance is used.
- **Claude**: AgentPulse asks the same Anthropic usage address that Claude Code's `/usage` uses, every 3 minutes, with your existing Claude Code sign-in. No allowance is used. This address is not documented, so it may change.
- A reading older than 15 minutes is dimmed or replaced by a dash. After a reset time passes, AgentPulse waits for a new reading instead of guessing.

### When the Claude sign-in expires

Claude Code's sign-in expires after some hours and only Claude Code can renew it. When that happens, AgentPulse sends one very small message through your own `claude` command, which makes Claude Code renew the sign-in.

- This **uses a little allowance**. It happens only while a 5-hour window is already running, so it never starts a window by itself, and at most once per expired sign-in.
- Turn it off in Settings > General. You can then use the **Renew sign-in** button, or just use Claude Code. The button works at any time, so it can start a new 5-hour window.

### Scheduled first message

At a time you choose, AgentPulse can send one short message so your 5-hour window starts then. It is off by default, uses a little allowance, and skips when a window is already running, the weekly limit is reached, or it is more than an hour late. Check that this fits your provider's terms before you turn it on.

## Privacy and security

- Everything stays on your computer. AgentPulse contacts Anthropic for the Claude reading, GitHub for updates, and otherwise only runs your own `codex` and `claude` commands.
- Your Claude sign-in token is read from where Claude Code keeps it (the Keychain on Mac, its credentials file on Windows), sent only to `api.anthropic.com`, and never saved or logged by AgentPulse. A one-way fingerprint is kept so an expired sign-in is not retried.
- Updates are accepted only if a signed manifest and the download's checksum both verify.
- Saved data is in `~/Library/Application Support/AgentPulse` (Mac) and `%LOCALAPPDATA%\AgentPulse` (Windows). Extra profiles there can contain provider sign-ins, so keep the folder private.

## Troubleshooting

| You see | What to do |
| --- | --- |
| **Sign in** next to Claude | The sign-in expired. Choose Renew sign-in in the details, or open Claude Code once. |
| **Claude Code is not signed in** | Run `claude` in a terminal and sign in, then choose Refresh. |
| **Unavailable** | Claude is limiting checks or has a server error. AgentPulse tries again, waiting up to 15 minutes. |
| **No window** | No 5-hour window is running. It starts with your next message. |
| Codex shows no reading | Run `codex` in a terminal and check that you are signed in with ChatGPT. |
| No notifications | Settings > Alerts shows the permission on Mac. On Windows, check system notification settings and quiet hours. |
| The bar is missing on Windows | Open AgentPulse again from the Start menu. If it stays hidden, the taskbar is full or an app is full screen: Settings > Diagnostics shows the reason, and Settings > Appearance > Position > Floating always has room. |

For anything else, use Settings > Diagnostics > Copy redacted summary and include it in your report.

### Uninstall

- **Mac**: turn off Start at login and any schedule, quit AgentPulse, then move it to the Trash.
- **Windows**: turn off Start with Windows, any schedule and Claude monitoring, choose Exit, then uninstall from Settings > Apps.
- Saved data stays in the folders above until you delete it.

## Build from source

**Mac**, with Xcode command line tools:

```bash
bash Mac/build.sh        # out/AgentPulse.app
bash Mac/build.sh dmg    # also out/AgentPulse-<version>.dmg
out/AgentPulse.app/Contents/MacOS/AgentPulse --selftest
out/AgentPulse.app/Contents/MacOS/AgentPulse --snapshot out/shots   # renders every layout from sample data
```

**Windows**, in PowerShell, with .NET Framework 4.8. Exit AgentPulse first:

```powershell
.\build.ps1        # out\AgentPulse.exe and PulseStatus.exe, and runs the checks
.\build-msi.ps1    # also the MSI; needs WiX 3.14 in tools\wix, or pass -Wix <folder>
```

Keep `AgentPulse.exe` and `PulseStatus.exe` in the same folder. Pull requests build and check both platforms in GitHub Actions.

**Release**: on a Mac, `bash Mac/release.sh` builds, signs and publishes the version set in `Mac/build.sh`; `--dry-run` stops before publishing. On Windows, `.\release.ps1 -Version x.y.z -Dmg <file> [-Msi <file>] -NotesFile docs\releases\x.y.z.md` signs the manifest with a private key kept outside the repository and publishes to this repository's releases. `-DryRun` signs without publishing. To add the Windows build to a version the Mac has already released, leave out `-Dmg` and `-NotesFile`.

### Several accounts

- **Windows**: add a profile in Settings > Providers. Each profile has its own CLI home.
- **Mac**: start AgentPulse with `AGENTPULSE_PROFILE=1` (up to 99). `Mac/session.sh` has the matching sign-in commands. Profile 0 is your normal sign-in.

## Credits

Provider logos are adapted from [Lobe Icons](https://github.com/lobehub/lobe-icons) under the MIT license ([text](Assets/Lobe-LICENSE.txt)). OpenAI, Codex, ChatGPT, Anthropic and Claude are trademarks of their owners.

Release notes: [docs/releases](docs/releases).

## License

[MIT](LICENSE).
