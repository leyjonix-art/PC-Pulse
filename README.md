# PC-Pulse

PC-Pulse is a Windows hardware monitor that lets you check your PC's live stats from your phone. Open Diviia Monitor on your PC, scan the QR code, and view the dashboard in your mobile browser on the same local network.

[Türkçe kullanım kılavuzu](KULLANIM.md) · [Releases](https://github.com/leyjonix-art/PC-Pulse/releases)

## What you can see

- CPU, GPU, and memory usage, plus temperatures and clock speeds where your hardware exposes them.
- Hardware and storage details, live graphs, and six dashboard themes.
- Power readings when sensors are available. Estimated values are labeled and can be adjusted in the dashboard.

## Getting started

1. On a Windows 10 22H2 or Windows 11 x64 PC, download a Windows setup or portable package when one is available under [Releases](https://github.com/leyjonix-art/PC-Pulse/releases). For the portable package, extract the whole folder and open `RiseMonitor.exe`.
2. Start Diviia Monitor and approve the Windows administrator prompt. The app uses this access to read hardware sensors and can prepare the bundled PawnIO driver if needed.
3. Connect your phone to the same trusted network as the PC and scan the QR code shown in the desktop window. On the PC, you can also use **Tarayıcıda aç** (**Open in browser**).

The dashboard runs over HTTP on your local network. The QR link contains a session key. Keep the link and the QR code private.

## Build from source

Use Windows x64 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), version 10.0.400 or a newer patch in the 10.0.4xx SDK series. The first restore needs access to NuGet.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The script restores locked dependencies, builds the solution, runs the core and integration checks, and creates a self-contained Windows x64 build. Open `publish/RiseMonitor/RiseMonitor.exe` from the output directory. The repository is named PC-Pulse. The Windows app is branded Diviia Monitor and retains the `RiseMonitor` executable and project names.

To also build the setup and portable packages, pass `-InnoCompiler` with the path to Inno Setup's `ISCC.exe`. The packages and SHA-256 checksums are written to `dist/`.

## Source and licenses

- [`src/`](src) contains the Windows launcher, hardware monitoring code, dashboard, and tests.
- [`installer/`](installer) contains the Inno Setup script.
- [`third-party-source/`](third-party-source) contains source snapshots for bundled dependencies.

The original PC-Pulse code is available under the [MIT License](LICENSE). Vendored code, the PawnIO driver, and the Anton font retain their upstream terms. See the [third-party notices](src/RiseMonitor.App/THIRD-PARTY-NOTICES.txt) and [bundled license texts](src/RiseMonitor.App/LICENSES) for details.
