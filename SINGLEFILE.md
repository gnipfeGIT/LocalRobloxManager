# Build a single-file application

Install the .NET 10 SDK on Windows and run `build.ps1` from the repository root. `global.json` selects .NET 10 with feature-band roll-forward; dependencies are pinned by committed NuGet lockfiles.

The build restores only the application and Core projects, then publishes a self-contained Release build for `win-x64` using `Properties/PublishProfiles/SingleFile.pubxml`. It checks that the chosen output directory contains exactly one file, `LocalRobloxManager.exe`.

The EXE includes the .NET runtime and app dependencies. Native components can extract to Windows' normal cache at runtime. The WebView2 browser runtime is installed separately. Debug symbols, reference XML, local verification projects and demo windows are excluded.

The repository does not include executables, DLLs, installers, shortcuts or binary archives. BES is an optional external tool selected through the Performance dialog; it is not required for compilation or for the other features.

Custom output:

```powershell
.\build-single-file.ps1 -OutputDirectory C:\Builds\LocalRobloxManager
```

Use an empty output directory. Build output is ignored by Git. Do not copy account data, session cookies or sign-in browser profiles into the source tree. Published builds are unsigned unless you sign them separately.
