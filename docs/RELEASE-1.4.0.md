# FK_YT 1.4.0 downloads, installation, and source

FK_YT 1.4.0 is provided in portable and machine-installed editions for Windows x64. Both package the same app and bundled playback tools, including yt-dlp 2026.11.23 and Deno 2.9.8. The app product version is 1.4.0, and the assembly and Windows file versions are 1.4.0.0. [GitHub release and patch notes](https://github.com/mobsweeper/FK_YT/releases/tag/v1.4.0)

## Release files

| Download | Contents |
| --- | --- |
| [FK_YT-1.4.0-portable.zip](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/FK_YT-1.4.0-portable.zip) | Ready-to-run Windows x64 app. Extract the whole ZIP into a new writable folder. |
| [FK_YT-1.4.0-Setup-x64.exe](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/FK_YT-1.4.0-Setup-x64.exe) | Machine-wide Windows x64 installer with English setup pages. |
| [FK_YT-1.4.0-source.zip](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/FK_YT-1.4.0-source.zip) | Matching application and worker source, build controls, dependency locks, and source and build material for the bundled yt-dlp and Deno versions. |
| [FK_YT-1.4.0-installer-source.zip](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/FK_YT-1.4.0-installer-source.zip) | Installer implementation, build instructions, input locks, and original NSIS notices. |
| [SOURCE-ACCESS.txt](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/SOURCE-ACCESS.txt) | Current public filenames and checksums for the source collections referenced inside the packages. |
| [LICENSES-SUPPLEMENT.txt](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/LICENSES-SUPPLEMENT.txt) | Supplemental third-party notices. |
| [SHA256SUMS.txt](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/SHA256SUMS.txt) | SHA-256 checksums for release assets. |

To check a download, run the applicable PowerShell command and compare the result with the corresponding entry in `SHA256SUMS.txt`.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\FK_YT-1.4.0-portable.zip'
Get-FileHash -Algorithm SHA256 -LiteralPath '.\FK_YT-1.4.0-Setup-x64.exe'
```

## Installation and data

- **Portable, recommended.** Extract the entire ZIP into a new writable folder. Run `FK_YT.exe` inside `FK_YT`. The app keeps its user data in `data/` beside the executable.
- **Installed.** Run Setup as administrator on Windows x64, build 19045 or later. Setup uses a folder directly beneath native 64-bit Program Files and defaults to `C:\Program Files\FK_YT`. When Setup closes, open **FK_YT (System)** from Start. The app runs with normal user permissions and stores data per Windows user in `%LOCALAPPDATA%\FK_YT\data`.
- Choose **Exit** from the Windows notification-area icon before upgrading, moving data, or uninstalling. For a portable upgrade, keep the old folder and copy its `data/` into the freshly extracted app folder. Uninstalling the installed app preserves per-user data. If a previously downloaded tool still takes precedence after the upgrade, select **Use bundled version** in Settings and restart FK_YT.

Keep the included `runtime/`, `worker/`, DLLs, and notices together. Setup uses NSIS 3.13 with Unicode, Modern UI 2 and zlib compression. It uses the included runtime payload and performs a SHA-256 pass on each fixed file in protected staging. [English install guide](../README.md#6-installation-and-launch) · [한국어 설치 안내](../readme_KR.md#6-설치-및-구동)

## Source and build

The app source archive contains the C# WPF app and Python workers. Build it with PowerShell 7, the pinned .NET SDK 10.0.402, and the locked NuGet inputs. The build guide describes the runtime files required for a local run. [Application build guide](BUILD-1.4.0.md)

For installer assembly, extract the installer source and follow its `docs/BUILDING.md` with the exact release inputs listed in its lock. The NSIS installer uses the portable payload and adds the installed-mode marker, installed guidance, and installer notices.

## Corresponding source

The app source ZIP includes 54 yt-dlp source and build archives under `third-party/yt-dlp-2026.11.23/` and the Deno 2.9.8 source collection under `third-party/deno-2.9.8/`. The packaged yt-dlp EXE embeds Python **3.14.10**. FK_YT's workers use Python **3.13.16**. The source collection documents the available MinGW CRT sources and the unconfirmed revision used to build the yt-dlp bootloader. The exact revision and a byte-for-byte rebuild have not been verified.

The source-access map identifies the public archive names and their SHA-256 checksums. [SOURCE-ACCESS.txt](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/SOURCE-ACCESS.txt)

For the bundled mpv, FFmpeg, and linked media libraries, use the two FK_YT-prepared media source ZIPs from v1.1.2. Download both independent archives. Extract part 1 and then part 2 into the same folder. [Media part 1](https://github.com/mobsweeper/FK_YT/releases/download/v1.1.2/FK_YT_mpv-FFmpeg-part1.zip) · [Media part 2](https://github.com/mobsweeper/FK_YT/releases/download/v1.1.2/FK_YT_mpv-FFmpeg-part2.zip) · [Media checksums](https://github.com/mobsweeper/FK_YT/releases/download/v1.1.2/SHA256SUMS.txt)

FK_YT code and documentation use MIT. Retain the original component licenses and notices that ship with the binary and source packages. Deno's applicable MPL sources are included in `notices/deno/third-party/sources/mpl/` in the runnable packages. When redistributing the binaries, keep the matching source accessible alongside them at no additional source-access fee. [MIT license](../LICENSE) · [Supplemental notices](https://github.com/mobsweeper/FK_YT/releases/download/v1.4.0/LICENSES-SUPPLEMENT.txt)


## Verification scope

The installer uses the machine-wide NSIS layout of 1.3.1. The interactive Windows 10 and Windows 11 installation, update, playback, and removal record applies to version 1.1. The 1.4.0 verification scope covers release files and local checks. Interactive installation on user machines, online YouTube playback, and signed-in account behavior remain unverified for 1.4.0. [Historical 1.1 verification record](RELEASE-1.1.md#verification-scope)
