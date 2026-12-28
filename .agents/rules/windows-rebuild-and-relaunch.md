---
trigger: always_on
description: Automatically stop a running Windows InfiniteSky.App instance before building/copying a new Windows build, then relaunch it.
---

# Windows Rebuild & Relaunch Workflow

Whenever you have built or are about to build a new Windows version of `InfiniteSky.App` (`net10.0-windows10.0.19041.0`) and `InfiniteSky.App.exe` is already running on Windows:

1. **Stop the running instance** cleanly before copying/building so `InfiniteSky.Core.dll` / `InfiniteSky.App.exe` are not file-locked (`MSB3021` / `MSB3027`):
   ```powershell
   Stop-Process -Name "InfiniteSky.App" -Force -ErrorAction SilentlyContinue
   ```
2. **Build / copy the new Windows build** (e.g., `dotnet build src\InfiniteSky.App\InfiniteSky.App.csproj -f net10.0-windows10.0.19041.0`).
3. **Launch the newly built Windows app** so the user can immediately test the new build:
   ```powershell
   Start-Process "src\InfiniteSky.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\InfiniteSky.App.exe"
   ```
   *(If building `Release`, launch from the corresponding `bin\Release\net10.0-windows10.0.19041.0\win-x64\InfiniteSky.App.exe` path.)*
