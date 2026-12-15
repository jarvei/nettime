# NetTime

C#/.NET 10 port of the NetTime network time synchronizer (service + tray UI + CLI).

The original Delphi NetTime 2.0 sources no longer live in this tree. They are still
available in the git history (up to commit `3786b1c`) and upstream at
[bhutanio/nettime](https://github.com/bhutanio/nettime). Attribution to Graham
Mainwaring is kept in the About dialog and in `csharp/LICENSE.txt`.

All code, assets and build scripts are under [`csharp/`](csharp/README.md).

```bash
cd csharp
powershell -ExecutionPolicy Bypass -File build.ps1   # tests + publish + installer
```

Layout:

- `csharp/src/NetTime.Core` — sync engine, NTP/RFC 868 clients, config, IPC
- `csharp/src/NetTime.App` — tray UI entry point
- `csharp/src/NetTime.Gui` — windows, dialogs, resources
- `csharp/src/NetTime.Cli` — `nettime` command line
- `csharp/src/NetTime.Service` — Windows service
- `csharp/src/NetTime.ServiceConfig` — service installer/configurator
- `csharp/tests/NetTime.Core.Tests` — unit tests
- `csharp/assets` — icons, logo images and the default `Servers.ini`
- `csharp/installer` — Inno Setup script
