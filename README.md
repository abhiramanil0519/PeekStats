# PeekStats

PeekStats is the home of **SystemWatch**, a Windows x64 monitor with two compact overlays. Check SSD temperature and wear, then bring up CPU and GPU readings, memory usage, FPS and 1% lows without switching windows.

[Releases](https://github.com/abhiramanil0519/PeekStats/releases) | [Build and signing](docs/RELEASE.md) | [MIT license](LICENSE)

## Install

1. On Windows 10 or 11 x64, download **SystemWatch-Setup-x64.exe** from a published release. Check the release notes for signing status.
2. Run setup and approve the Windows administrator prompt. The installer adds an automatic SystemWatch service and starts a hidden overlay at sign-in.
3. Press **Ctrl + Shift + Alt + ;** to show the SSD panel. Press again for both panels, then again to hide them. On a non-US keyboard use the OEM_1 key.

![SystemWatch setup window](docs/setup.png)

To remove the service and overlay, uninstall SystemWatch in **Settings > Apps**. The installer preserves separately installed drivers and runtimes. If a previous standalone SystemWatch service already exists, remove it with its original uninstaller before switching editions.

## What the readings mean

- The SSD panel reads the Windows drive and displays whole-percent wear reported by NVMe firmware. A third line appears for health alerts or an unavailable drive.
- CPU temperature, clock, power and voltage appear in yellow. GPU temperature, VRAM, power and voltage appear in magenta. Windows supplies memory and processor usage.
- The GPU panel targets a single NVIDIA GPU. Foreground FPS requires the supported NVIDIA FrameView PresentMon executable. FPS uses a quarter-second window. The 1% low uses up to ten seconds of frame intervals and needs at least 100 frames.
- Some CPU readings require the [.NET 10 runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0) and [PawnIO](https://pawnio.eu/). The installer links to missing prerequisites. The sensor library is bundled.
- A dash means a reading is unavailable. Firmware, storage controllers, graphics drivers and exclusive fullscreen modes can limit what the overlay shows.

## Code signing policy

The initial build is **unsigned**. The project has not yet applied for SignPath Foundation signing. Treat a release as signed only when its release notes say so and Windows verifies the signature. The planned attribution for approved releases is "Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)."

[abhiramanil0519](https://github.com/abhiramanil0519) is the maintainer, committer, reviewer and release approver. Outside contributions require maintainer review. Each signing request requires manual approval. Signing covers only the monitor, helper, MSI and setup executable built from this repository. Third-party libraries retain their original licenses and signatures.

**Privacy.** SystemWatch processes readings locally. It does not upload telemetry. Opening a prerequisite link in setup takes you to the selected provider in your browser. The local service shares readings with signed-in users on the same PC.

## License

Original project code is available under the [MIT license](LICENSE). See [third-party notices](Notices.txt) for bundled dependencies.
