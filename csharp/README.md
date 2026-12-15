# NetTime 3.0 (C# / .NET 10 port for Windows 10 and 11)

C# rewrite of the original Delphi NetTime 2.0 network time synchronizer. It keeps the
original feature set and the tray-oriented user interface, but drops Windows 95/98/ME,
Delphi/VCL, COM, `.HLP` help and the shared-memory/event IPC of the old version.

## Features

- NTP v3 (SNTP) client, UDP 123, with the standard four-timestamp delay/offset calculation.
- RFC 868 ("traditional Unix time") client over TCP and UDP, port 37.
- Up to 5 configured time servers, each with its own protocol and port.
- Periodic synchronization with `SyncFreq`, `Retry`, `LostSync` and `WarnAdj`.
- Large-adjustment warning dialog: update the clock or shut down the NetTime service.
- Individual per-server status shown in the main window (Good / Failed / Wrong).
- Auto-configuration: reads `Servers.ini`, sends an NTP broadcast discovery, probes
  hosts concurrently and selects the best servers by time consistency and net lag.
- Server browser: country tree from `Servers.ini`, per-server test, broadcast discovery.
- Built-in time server: NTP on UDP 123 and RFC 868 on TCP/UDP 37 when "Act as a time
  server" is enabled.
- Windows service `NetTimeSvc` that keeps the clock synchronized while no user is logged on.
- Exclusive time service: stops and disables Windows Time (`w32time`) and other detected
  clock synchronization services while NetTime runs, and watches for them being restarted.
- Default time servers: Spanish stratum 1 servers from ROA (`hora.roa.es`,
  `minuto.roa.es`) first, then Cloudflare, Google and the Spanish NTP pool.
- Tray application with notification-area icon, tooltip, context menu and the classic
  main window (clock, last sync, server list, Settings, Update Now, Stop).
- Config stored as JSON in `%ProgramData%\NetTime\nettime.json`.
- Optional "show at logon" entry in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

## Projects

| Project | Output | Purpose |
|---|---|---|
| `src/NetTime.Core` | library | protocol clients, time conversion, server selection, auto-config, sync engine, time server, config store, IPC |
| `src/NetTime.Cli` | `nettime` | cross-platform CLI: `query`, `autoconfig`, `sync`, `serve` |
| `src/NetTime.Gui` | library | WinForms dialogs: Options, Find Server, Auto-Configure, About, Large Adjustment Warning |
| `src/NetTime.App` | `NetTime.exe` | tray application / main window |
| `src/NetTime.Service` | `NetTime.Service.exe` | Windows service (`UseWindowsService`) |
| `src/NetTime.ServiceConfig` | `NetTime.ServiceConfig.exe` | elevated installer/uninstaller wizard |
| `tests/NetTime.Core.Tests` | test project | unit + integration tests (local mock NTP/RFC 868 servers and named-pipe IPC) |

## Requirements

- Windows 10 (1809+) or Windows 11, x64.
- To build: .NET 10 SDK. The solution also cross-compiles from Linux with
  `EnableWindowsTargeting` set in the Windows projects.
- Optional: Inno Setup 6 (`iscc.exe` in `PATH`) to build the installer.

## Build

From a Windows PowerShell prompt:

```powershell
cd csharp
dotnet build NetTime.slnx -c Release
dotnet test tests\NetTime.Core.Tests\NetTime.Core.Tests.csproj
.\build.ps1              # tests + self-contained win-x64 publish + Inno Setup if available
```

`build.ps1` publishes three single-file self-contained executables to `csharp\publish\`:

- `publish\NetTime.App\NetTime.exe`
- `publish\NetTime.Service\NetTime.Service.exe`
- `publish\NetTime.ServiceConfig\NetTime.ServiceConfig.exe`

From Linux (compile check only):

```bash
dotnet build csharp/NetTime.slnx -c Release
dotnet test csharp/tests/NetTime.Core.Tests/NetTime.Core.Tests.csproj
```

## Install / uninstall

Recommended: run the generated installer (`installer\dist\NetTime-3.0.0-Setup.exe`).
It copies the three executables and `Servers.ini`, then runs `NetTime.ServiceConfig.exe`
elevated; the wizard saves the configuration and installs the service:

- Service name: `NetTimeSvc`
- Display name: `NetTime Network Time Synchronizer`
- Start type: automatic or demand (Options checkbox)
- Recovery: restart after 5 s, three times (best effort)
- Event log: standard .NET service logging

Manual install:

```powershell
# elevated PowerShell
sc.exe create NetTimeSvc binPath= "`"C:\Program Files\NetTime\NetTime.Service.exe`"" start= auto DisplayName= "NetTime Network Time Synchronizer"
sc.exe start NetTimeSvc
```

Manual uninstall:

```powershell
# elevated PowerShell
& "C:\Program Files\NetTime\NetTime.ServiceConfig.exe" --uninstall "C:\Program Files\NetTime"
# or: sc.exe stop NetTimeSvc ; sc.exe delete NetTimeSvc
```

The elevated wizard is only needed for service install/uninstall and changing the
service start type. The tray application and the Options dialog run as a normal user
and talk to the service through the named pipe `NetTime.IPC`. If the service is not
running, the tray falls back to an in-process sync engine (which needs administrator
rights to change the clock).

## Usage

- Launch `NetTime.exe`; the main window shows the clock, status, last sync and up to
  five server status lines. `Settings...` opens the Options dialog. `Update Now` asks
  the service for an immediate synchronization. `Stop` (only shown when connected to
  the service) stops the service and exits the application.
- Closing the main window hides it to the notification area. The tray icon menu has
  Properties, Update Now, About and Exit. Exit closes the tray application without
  stopping the service.
- `--minimized` starts hidden in the tray (used by the logon entry); `/MINIMIZED` is
  an alias for it.
- There is no splash screen at startup.

### Options

- Five server rows: hostname, protocol (NTP, RFC 868 TCP, RFC 868 UDP) and port.
  `Find...` opens the Servers.ini browser; `Auto-configure...` probes Servers.ini
  and broadcast responders and fills the best servers.
- `Sync every`, `Retry when servers are down`, `Max free run` and
  `Warn if adjustment >=` in seconds. The original validation warnings and automatic
  correction are preserved.
- `Never warn about large adjustments` sets `WarnAdj = 0`.
- `Act as a time server for other computers` starts the NTP/RFC 868 responders in
  the service (or in-process engine).
- `Show NetTime icon at logon` writes/removes the per-user Run entry.
- `Start the NetTime service automatically at boot` changes the SCM start type.

### Configuration file

`%ProgramData%\NetTime\nettime.json`:

```json
{
  "servers": [
    { "hostname": "hora.roa.es", "protocol": "Ntp", "port": 123 },
    { "hostname": "minuto.roa.es", "protocol": "Ntp", "port": 123 },
    { "hostname": "time.cloudflare.com", "protocol": "Ntp", "port": 123 },
    { "hostname": "time.google.com", "protocol": "Ntp", "port": 123 },
    { "hostname": "es.pool.ntp.org", "protocol": "Ntp", "port": 123 }
  ],
  "syncFreq": 600,
  "lostSync": 7500,
  "warnAdj": 120,
  "retry": 600,
  "server": false,
  "loadOnLogin": true,
  "serviceOnBoot": true
}
```

The legacy `HKLM\Software\Subjective Software\NetTime` registry key is not used.

## CLI

```text
nettime query <host> [--protocol ntp|rfc868-tcp|rfc868-udp] [--port N] [--timeout SEC]
nettime autoconfig [--servers-ini PATH] [--no-broadcast] [--count N] [--concurrency N]
nettime sync <host> [--protocol ...] [--port N] [--set] [--warn-adj SEC]
nettime serve [--ntp-port 123] [--rfc868-port 37]
```

`sync` is a dry run unless `--set` is passed; changing the clock on Windows requires
an elevated process and `SeSystemtimePrivilege`.

## Architecture notes

- **IPC**: duplex newline-delimited JSON over named pipe `NetTime.IPC`. The service
  serves `getStatus`, `setConfig`, `setServer`, `updateNow` and `killEverything`, and
  pushes `largeAdjust` / `exitNow` events. This replaces the old shared-memory block
  and event handles.
- **Sync engine**: one loop schedules attempts from `SyncFreq`/`Retry`, queries all
  configured servers concurrently, normalizes results to a common instant, takes the
  median server time and sets the clock. A second lightweight loop detects the
  transition to/from "synchronized" using `LostSync`.
- **Clock setting**: `SetSystemTime` (UTC) after enabling `SeSystemtimePrivilege`;
  privilege or API failures are reported in the status (`LastError`) instead of being
  silently ignored.
- **Concurrency guard**: the service/engine holds a global mutex (`Global\NetTimeServer`);
  the tray holds `Global\NetTimeUI`.
- **NTP/RFC 868 rollover**: 32-bit seconds are mapped through the NTP era rule so
  timestamps remain correct after the 2036 wrap.

## Differences from NetTime 2.0

- No Windows 95/98/ME, no `RegisterServiceProcess`, no `.HLP` help file, no Delphi
  VCL forms, no COM registration, no registry store for settings.
- Named-pipe JSON IPC instead of memory-mapped shared structure and events.
- Config in `%ProgramData%\NetTime\nettime.json` instead of
  `HKLM\Software\Subjective Software\NetTime`.
- NTP delay formula corrected: `delay = (T4 - T1) - (T3 - T2)`; the old code
  subtracted `(T2 - T3)`, adding server processing time instead of removing it.
- Retry scheduling waits `Retry` seconds after a failed attempt; the old engine used
  the last successful update as the reference and could retry every second after a
  failure when the last success was old.
- Clock privilege failures are surfaced instead of claiming synchronization.
- The GUI is similar in layout and behavior, not pixel-identical; modern Segoe UI
  fonts and layout.
- `Servers.ini` now starts with modern sections (`[EU-Spain]` with ROA and the Spanish
  pool, `[EU-Cloudflare]`, `[US-Google]`); the legacy sections remain for the
  Auto-configure and Find Server dialogs, though many of those old hosts are dead.

## Exclusive time service

While `NetTimeSvc` is running (and once during installation), `CompetingTimeServices`
stops and disables Windows Time (`w32time`) and any other detected dedicated clock
synchronization service. The tray fallback in in-process mode does not change other
services because it normally runs without administrator rights.
It checks the Service Control Manager every 10 seconds and re-stops/re-disables any
service that someone restarted or re-enabled. Detection covers known service names
(`w32time`, `vmictimesync`, `D4`, `D4Service`, `Dimension4`, `AboutTime`, `NTPClock`,
`TimeSync`, `SPTimeSync`, `AtomicClockSync`, `Tardis`, `ntp`, `ntpd`, `chronyd`,
`openntpd`) plus display names containing "time synchronization", "clock
synchronization", "time sync", "clock sync" and their Spanish equivalents. It
deliberately ignores `TimeBrokerSvc` (Time Broker), `tzautoupdate` (time-zone
updater) and NetTime itself.

The original start type of every service it disables is stored in
`%ProgramData%\NetTime\disabled-services.json`. Uninstalling NetTime restores
those services to their original start type (automatic or manual) if they are still
disabled; if someone else changed the start type, it is left alone. If you stop the
NetTime service temporarily, competing services stay disabled; restarting the
service enforces it again.

VMware Tools and VirtualBox Guest Additions are not disabled because they perform
many other jobs; turn off their time-sync option in their own settings if needed.

## Operational notes

- If "Act as a time server" is enabled, UDP 123 must be free; the same guard stops
  and disables `w32time`, which otherwise binds it.
- The service runs as LocalSystem by default so it can call `SetSystemTime`
  (`SeSystemtimePrivilege`). The tray application runs as the logged-on user and
  needs no elevation when the service is running.
- If the service is not running, `NetTime.exe` falls back to an in-process engine;
  changing the clock in that mode requires launching it elevated.

## Verification

- `dotnet build` succeeds for all projects (Windows targets cross-compiled from Linux
  with `EnableWindowsTargeting`).
- `dotnet test` runs 32 tests: time conversions (including the 2036 era), server
  selection, `Servers.ini` parsing, local NTP/RFC 868 client+server integration,
  sync-engine success/failure, named-pipe IPC request/event round trips and the
  competing-time-services logic.
- Live CLI checks from Linux: `hora.roa.es` and `minuto.roa.es` answered NTP
  (about 21–23 ms net lag) and `time.cloudflare.com` answered in 7 ms; `autoconfig`
  probed 132 hosts (61 good) and selected the five lowest-lag servers.
- Runtime validation of the Windows service, tray icon and dialogs must be done on a
  real Windows 10/11 machine; this repository was built and its portable core tested
  from Linux.

## Troubleshooting: the clock does not change

Two independent faults produced the same symptom on the mini host (15-dec-2026), and
both are fixed in this tree:

1. **The GUI ran without the privilege.** `NetTime.App.csproj` had no application
   manifest, so `NetTime.exe` was `asInvoker`: a double click gives a filtered
   (medium-integrity) token, `AdjustTokenPrivileges` returns
   `ERROR_NOT_ALL_ASSIGNED` and `SetSystemTime` is never reached. It now ships
   `app.manifest` with `requireAdministrator`, so Windows raises the UAC prompt and
   the clock is writable. Elevated sessions (an administrator SSH shell, a service)
   always worked, which is exactly why testing only from such a context hides it.
2. **The privilege call itself was malformed.** `AdjustTokenPrivileges` was declared
   with `out TOKEN_PRIVILEGES previousState, out int returnLength` while passing
   `bufferLength = 0`; the marshaller hands non-null pointers, so the call failed with
   `ERROR_INSUFFICIENT_BUFFER` (122) *even when elevated* and the clock was never set.
   The correct call passes `IntPtr.Zero` for both output parameters.

`SetSystemTimePreciseAsFileTime` is used when the build exports it; some Windows
builds (seen on 10.0.26300) no longer export it from `kernel32`/`kernelbase`, so the
code falls back to `SetSystemTime` after `EntryPointNotFoundException`.

Everything is traced to `%ProgramData%\NetTime\nettime.log` (start-up, elevation
state, loaded config, the resulting deviation and any Win32 error), because before
this the only feedback was a tooltip.

## License / attribution

Original NetTime is copyrighted by Graham Mainwaring and distributed under a
BSD-style license that requires keeping the attribution. See `LICENSE.txt` and the
About dialog.
