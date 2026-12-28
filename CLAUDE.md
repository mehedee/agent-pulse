# AgentPulse

Mac app in `Mac/` (Swift), Windows app in `Windows/` (C# 5, .NET Framework 4.8). One repository, one feature plan, one version number.

## Where work runs

- **Windows**: develop, build and test on the Windows PC, with `build.ps1` and `build-msi.ps1`.
- **Mac**: develop, build and test on the Mac, with `Mac/build.sh`.
- When a feature lands on one platform, bring it to the other or write down in the release notes that it is for one platform only.

## Versions and releases

- Both platforms use the same version: `Mac/build.sh`, `Mac/main.swift`, `Windows/App.cs` (two attributes) and `Windows/Updater.cs`.
- Each version has one GitHub release, `v<version>`, with both builds and one signed `manifest.json`. Notes are in `docs/releases/<version>.md`.
- Release the Mac build first with `bash Mac/release.sh`, then add the MSI with `.\release.ps1 -Version <version> -Msi <file>`. A Windows-only manifest makes the Mac app report an update error.
- Both computers need the current signing key at `~/.agentpulse/release-signing-key.p8`. Never commit it.
