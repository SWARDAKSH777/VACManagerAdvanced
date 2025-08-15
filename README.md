# AppSpecificVACManager (Advanced)

This repository produces a single-file EXE for Windows (x64) that:
- Lets you map executables to pre-installed virtual audio devices (e.g., Voicemeeter Potato virtual inputs).
- Runs in the system tray with logs.
- Persists mappings under `%LOCALAPPDATA%\AppSpecificVACManager\config.json`.

## How to get a ready-to-run EXE

### Option A — Use GitHub Actions (recommended if you don't want to build locally)
1. Create a new GitHub repository and push this project.
2. The repository already contains a GitHub Actions workflow (`.github/workflows/publish.yml`) that will build and publish an artifact.
3. After the workflow runs, download the artifact (single EXE) from the Actions run.

### Option B — Build locally (Visual Studio)
1. Install .NET 8 SDK and Visual Studio 2022/2023.
2. Open the `.sln` in Visual Studio, restore NuGet packages.
3. Build > Publish > Folder, target `win-x64`, Configuration `Release`, Single File, Self-contained.

### Option C — dotnet CLI
```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## Voicemeeter Potato
Install Voicemeeter Potato first (https://vb-audio.com/Voicemeeter/potato.htm) and restart Windows. Then run the EXE and refresh devices.

## Notes & troubleshooting
- This app calls an undocumented COM interface (`IPolicyConfig`) to set per-process preferred audio endpoint. It works on many Windows systems but may require running the EXE as Administrator.
- If a target app doesn't accept routing, try restarting the app after assigning the device.
- Logs are stored in `%LOCALAPPDATA%\AppSpecificVACManager\app.log`.

