# Building

Needs Visual Studio 2022 Build Tools with the C++ workload, CMake, the .NET 10 SDK, and
Inno Setup 6.3 or newer.

```powershell
.\build.ps1 -Manager
```

Output: `out\MW3Mod.dll` and `out\manager\`. The runtime alone is `.\build.ps1`. `out\` is
build output only; normal users install from GitHub Releases.

To build the installer, run:

```powershell
.\build-setup.ps1
```

It builds the runtime, publishes a self-contained manager (no .NET runtime needed on the
target machine), stages the ReShade assets, and writes `out\MW3ModSetup.exe` plus
`out\MW3ModSetup.exe.sha256`. The setup installs to
`C:\Program Files\Hybred Tools\MW3 Mod Manager` and adds an uninstaller. Upload both files
to the GitHub release so the in-app updater can verify the download.

The setup carries the manager, runtime, ReShade assets, `LICENSE`, and
`THIRD-PARTY-NOTICES.md`. Release builds always check `xHybred/MW3-MM`; only Debug builds
can use `MW3MOD_UPDATE_REPO` to point at another repository.
