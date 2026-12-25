# Local Roblox Manager

A Windows desktop account manager for organizing your Roblox accounts, launching multiple clients, arranging their windows, and managing per-account automation and resource settings.

**Current version: 0.6.1 · Windows 10/11 x64 · .NET 10 / WPF · MIT license**

This repository contains the application source and documentation. Generated executables, DLLs, bundled tool archives, account data, demo windows and local verification projects are excluded.

## Download

**[Download v0.6.1 for Windows x64](https://github.com/gnipfeGIT/LocalRobloxManager/releases/download/v0.6.1/LocalRobloxManager-0.6.1-Windows-x64.exe)**

The ready-to-run download is a single self-contained EXE. You do not need to build the source or install the .NET SDK. Roblox Player and WebView2 Runtime are still required. This build is unsigned.

The release EXE includes optional BES 1.7.10 with its supplied source and license. Source builds use a separately installed BES executable. See the [release notes and SHA-256 checksum](https://github.com/gnipfeGIT/LocalRobloxManager/releases/tag/v0.6.1), or browse [all releases](https://github.com/gnipfeGIT/LocalRobloxManager/releases).

## Features

| Feature | What it does |
| --- | --- |
| Account management | Sign in, refresh sessions, assign nicknames and groups, search, and select accounts in bulk. |
| Local session protection | Stores session cookies using Windows DPAPI for the current Windows user. Roblox passwords are not stored by the manager. |
| Launch queue | Launch selected accounts with a configurable delay and cancel a pending queue. Already-launched clients remain running. |
| Game and server joining | Accepts Place IDs, Roblox game links, server Job IDs, and supported private-server invite/share links. |
| Follow a player | Join using an exact Roblox username or a saved account's username, subject to Roblox permissions and availability. |
| Multiple-client compatibility | Optional compatibility mode for simultaneous clients; availability depends on the Roblox client version. |
| Window manager | Live thumbnails, account labels for tracked clients, private RAM/CPU/uptime, monitor selection, show/minimize, selection across pages and card ordering. |
| Compact tiling | Auto grid, side-by-side, stacked and cascade layouts; supports small windows for 12+ clients, verifies actual bounds, and provides arrangement undo. |
| Auto reconnect | Per-account recovery for supported network disconnects and optional client exits, with delays, retry limits and backoff. |
| Camera anti-AFK | Per-account camera zoom in/out, configurable intervals, idle-aware foreground mode and best-effort background mode. |
| Performance profiles | Per-account experimental FPS launch targets, resident RAM limits, optional BES CPU reduction and protected-main handling. |

There is no manager API server, Discord RPC/integration, telemetry, password storage, automatic app updater or automatic administrator elevation. Roblox's web services are still used for sign-in, session validation and joining games.

## Requirements

- Windows 10 or Windows 11, x64.
- Roblox Player installed with its normal launch protocol handler.
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) for the sign-in window.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build the application. The self-contained published EXE includes the .NET runtime.
- Optional for source builds: a separately installed [Battle Encoder Shirase (BES)](https://mion.yosei.fi/BES/) for CPU reduction. The release EXE includes it.

## Build from source

Clone the repository and build on Windows:

```powershell
git clone https://github.com/gnipfeGIT/LocalRobloxManager.git
cd LocalRobloxManager
.\build.ps1
```

The build restores locked NuGet dependencies and publishes a self-contained, single-file production application to:

```text
artifacts/SingleFile/LocalRobloxManager.exe
```

No local verification project or demo files are required. The output directory is ignored by Git. Native runtime components may extract into Windows' normal cache when the application starts; WebView2 Runtime is installed separately.

For a different output location:

```powershell
.\build-single-file.ps1 -OutputDirectory C:\Builds\LocalRobloxManager
```

For a framework-dependent development build:

```powershell
dotnet build .\LocalRobloxManager\LocalRobloxManager.csproj -c Release
```

The application does not bundle BES in this source-only checkout. To enable CPU reduction, open **Performance → Choose BES.exe…** and select your separately installed copy. Other features do not require BES. See [build details](SINGLEFILE.md).

## Getting started

1. Open the downloaded or built application and choose **Add account**.
2. Sign in through Roblox's sign-in page and choose **Save signed-in account**. Complete any Roblox verification yourself.
3. Use **Edit details** to organize accounts into groups and assign nicknames.
4. Select accounts, enter a game/private-server link or choose **Follow player**, then choose **Launch selected**.
5. Open **Window manager** to view and arrange running clients.
6. Configure resource settings in **Performance** and optional reconnect/camera behavior in **Automation**.

**Upgrading:** close the previous manager and open the new build. Saved accounts and preferences use the same local data folder. Relaunch accounts through the new manager to establish account tracking and apply resource/automation settings. The Window manager can arrange existing Roblox windows immediately.

## Tiling 12+ windows

Open **Window manager**, select the clients to arrange, choose the monitor, keep **Compact sizing** enabled, select **Auto grid**, and choose **Tile selected**.

The layout uses the monitor's work area, excluding the taskbar. Compact placement can request sizes below Roblox's normal drag-resize minimum without editing FastFlags or the Roblox installation. A live client accepted outer sizes down to **64 × 64 pixels** during development; this is a confirmed size, not a guaranteed minimum for every client version. Small windows can make the game UI difficult to use.

After placing windows, the manager checks their actual outer bounds. If a window refuses its tile or disappears, it reports the failure and attempts to restore the previous layout for the selection. **Undo arrangement** also restores prior compact sizes. Normal mouse resizing can reapply Roblox's minimum; tile again to reapply a compact layout.

All selected cards count, including cards on other pages. Uncheck your main account's card if its window should stay where it is. See [window controls](WINDOWS.md).

## Automation

Auto reconnect and camera anti-AFK are **off by default** and are configured per account through **Automation → Save & resume**. Bulk changes skip protected main accounts. The sidebar's **Pause automation** button pauses new automated reconnects and camera actions.

Reconnect uses tracked process identities and supported native network-disconnect signals. It keeps the original launch destination in memory for the current manager session and uses bounded retries. Private-server/follow permissions, expired sessions, security challenges, kicks and intentional leaves can require manual intervention; reconnect does not bypass them.

Camera anti-AFK sends a zoom-in/zoom-out pair. Foreground mode waits for PC idle time and can briefly move focus/cursor; background mode may be ignored by Roblox. Idle prevention is best effort and may depend on the game. See [automation settings](AUTOMATION.md).

## Performance limitations

- **FPS:** profiles are saved per account, but launch targets temporarily stage Roblox's shared settings file. Independent FPS behavior between live clients remains experimental and is not guaranteed.
- **RAM:** the limit covers total resident working-set memory, including shared pages. It is not a hard cap on private committed memory or VRAM. Windows/Roblox may reject or replace the policy; check the account's status. Low limits can cause paging and stutter.
- **CPU:** BES requests reduce available process CPU time rather than setting a percentage of the whole computer's CPU. Check BES to confirm actual throttling.
- **Protected main:** excludes that account from bulk profile changes and prevents RAM/CPU limits while protection is enabled.

Performance controls apply to clients launched and positively tracked by this manager session. RAM/BES limits are cleared on normal manager exit. See [performance details](PERFORMANCE.md).

## Privacy and account data

Application data is stored under:

```text
%LocalAppData%\LocalRobloxManager\
```

Session values in `accounts.json` are encrypted with Windows DPAPI for the current user. Account names, groups and other non-secret metadata remain readable. Windows reinstallations or moving the file to another Windows identity can make protected sessions unreadable.

The manager holds decrypted session values and short-lived launch tickets in memory when needed. Its sign-in browser uses a separate private profile with password saving disabled. It does not read credentials from your normal browser. Imported session cookies are credentials: never publish them or include them in issues, screenshots or commits.

Removing an account from the manager removes its local record; revoke a Roblox session through Roblox's own account controls. Read [SECURITY.md](SECURITY.md) before reporting an account or security issue.

## Source layout

```text
LocalRobloxManager/       WPF UI, sign-in browser, process/window controls
LocalRobloxManager.Core/  Account storage, joining, settings and automation policies
ThirdPartyNotices/        Dependency notices and licenses
build.ps1                Default production build entry point
build-single-file.ps1    Self-contained single-EXE publishing
```

Dependency lockfiles and publish profiles are committed. Binaries, installers, archives, shortcuts (`.lnk`/`.ink`), build output, local data and development verification files are ignored.

## Documentation

- [Joining public/private servers and following players](JOINING.md)
- [Window manager and compact tiling](WINDOWS.md)
- [FPS, RAM and optional BES settings](PERFORMANCE.md)
- [Reconnect and camera anti-AFK](AUTOMATION.md)
- [Building the single-file app](SINGLEFILE.md)

## License

Application source is provided under the [MIT license](LICENSE). Microsoft dependencies have their own terms; see [ThirdPartyNotices](ThirdPartyNotices/). BES is a separate optional GPL-licensed application and is not committed in this repository.

Not affiliated with Roblox Corporation. Use accounts you own and follow the rules of Roblox and the experiences you join.
