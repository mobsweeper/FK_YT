# Building FK_YT 1.4.2 on Windows x64

The ready-to-run Windows x64 portable ZIP includes the application runtime, Python workers, media tools, and notices. Extract the whole ZIP into a new writable folder and open `FK_YT/FK_YT.exe`. [Release files and corresponding source](RELEASE-1.4.2.md)

## Build the application

Extract `FK_YT-1.4.2-source.zip` to a short writable path.
In PowerShell 7, change to the extracted folder containing `src`, `scripts`
and `dependencies.lock.json`. The SDK bootstrap downloads the pinned
Windows x64 .NET SDK 10.0.402. The publish command needs access to the
NuGet packages and runtime packs selected by the project and
`src/FkYouTube/packages.lock.json`, either locally or from a package feed.

```powershell
pwsh -NoProfile -File .\scripts\Bootstrap.ps1 -Component Dotnet
if ($LASTEXITCODE) { throw 'SDK bootstrap failed' }
.\tools\dotnet\dotnet.exe publish .\src\FkYouTube\FkYouTube.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:RestoreLockedMode=true -p:RuntimeFrameworkVersion=10.0.13 `
  -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false `
  -p:ContinuousIntegrationBuild=true `
  -o .\dist\app-1.4.2
if ($LASTEXITCODE) { throw 'Publish failed' }
```

For an offline build, use a clean snapshot of `src/`, a local package
cache, a NuGet config with package sources cleared, and
`-p:NuGetAudit=false` for that offline operation. The example allows normal
NuGet restores and auditing. Keep locked restore enabled. If restore fails,
check the SDK version, package availability and lock file before retrying.
The intended CLR assembly version and Windows file version are both 1.4.2.0.
The product version is 1.4.2.

## Run a development copy

The published folder contains the WPF application and .NET runtime. It also
needs the separate media tools, worker runtime, worker scripts and associated
files from the matching portable ZIP. For a local development run, start
with a **second, freshly extracted** copy of the matching portable release.
Replace `FK_YT.dll`, `FK_YT.exe`, `FK_YT.deps.json` and
`FK_YT.runtimeconfig.json` there with the files from `dist/app-1.4.2/`.
Keep the full `worker/` directory from this source collection alongside them.
Leave `runtime/`, `notices/`, other DLLs and the localization folders intact.
If other published binaries differ, review the dependency changes before
mixing the two builds. A locally modified copy has different integrity
records. The distributed checksums describe only the original ZIPs.

## Release package layout

The portable package carries the app publish, 11 production workers, and the matching media tool binaries, notices, and source references. The source ZIP includes the app and worker source, version-specific yt-dlp and Deno source collections, and build controls. Each app ZIP includes a `file-manifest.json` with entry paths, lengths, and SHA-256 values. The portable `distribution-provenance.json` identifies the build and matching source archive. See `SOURCE-ACCESS.txt` and `THIRD-PARTY-NOTICES.txt` for the source map and its verification limits.

The full runtime bootstrap scripts describe historical supplier builds of
mpv and FFmpeg. Their binaries differ from those shipped in 1.4.2.
`scripts/Publish.ps1` validates those bootstrap inputs, and
`scripts/Package.py` targets the historical 1.1.2 release. Use the application
build above for 1.4.2. The source ZIP includes the version-specific
third-party source collections under `third-party/`. The unchanged mpv and
FFmpeg source archives are identified separately in the portable notices.
No byte-identical rebuild of external components is claimed.

## Installer

Extract the matching installer source ZIP and use its `docs/BUILDING.md` and pinned inputs. The NSIS installer packages the portable payload with the installed-mode marker, installed guidance, and NSIS notices. The marker selects the per-user `%LOCALAPPDATA%\FK_YT\data` directory.
