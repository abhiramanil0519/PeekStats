# Building and releasing SystemWatch

Use Windows x64 with Windows PowerShell, .NET Framework 4.8, Windows Installer, MakeCab and the .NET 10 x64 runtime. Start in the repository root.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Verify.ps1
~~~

Build.ps1 verifies the hashes of bundled libraries and creates dist/SystemWatch-Setup-x64.exe and dist/SHA256.txt. These are unsigned when built locally. Verify.ps1 extracts the embedded MSI and cabinet, compares all 11 files to their inputs, checks installation paths, runs the CPU helper and tests the layout, hotkey cycle, IPC and frame statistics. Non-elevated sensor tests may report dashes. Test install, reboot, shortcut and uninstall on a clean machine before publishing.

## First release

1. Enable MFA on GitHub, review the project and make the repository public. Protect main and restrict who can change build scripts, workflows and release settings.
2. In Actions choose **Build SystemWatch**, then **Run workflow** on main with **unsigned-draft**. GitHub creates a draft with the installer and checksum. Review and test both, then publish the release. Keep the unsigned notice visible.
3. Apply at https://signpath.org/apply with the public repository, release URL and code signing policy. Review https://signpath.org/terms first. A release alone does not guarantee approval. SignPath also assesses maintenance and reputation.

## After Foundation approval

Use MFA for both systems. Follow the Foundation's instructions to connect its GitHub App and trusted build integration to this repository. Limit signing to the reviewed workflow on protected main. Configure the submitter with permission to request signing only. Keep approval with the maintainer.

Add the Actions secret SIGNPATH_API_TOKEN and the Actions variables SIGNPATH_ORGANIZATION_ID, SIGNPATH_PROJECT_SLUG and SIGNPATH_POLICY_SLUG in repository settings. Never put credentials in Git. Configure three ZIP artifact configurations in SignPath. Match these exact slugs and paths at the root of each uploaded archive.

| Slug | Sign only | Before the next step |
| --- | --- | --- |
| binaries | SystemWatch.exe and CpuProbe.dll | Replace locally built files with the two signed files |
| msi | SystemWatch.msi | Embed the signed MSI in setup |
| setup | SystemWatch-Setup-x64.exe | Compute the final SHA-256 checksum |

Enforce product metadata SystemWatch for all artifacts, matching the Windows product name in src/Version.cs and Package.ps1. Use a single release version across the requests. Restrict each configuration to its exact allowlist. Leave vendor DLLs untouched. Require timestamping, trusted build provenance and manual approval for each request. See https://docs.signpath.io/trusted-build-systems/github for the GitHub action.

For the next release, bump the version in src/Version.cs, Package.ps1 and src/Setup.cs. Generate a new MSI product GUID and update its matching constant in Setup.cs. Preserve the upgrade code and existing component IDs. Use a new version for the signed release so the unsigned release stays intact. Replace the pending attribution in README.md after approval.

Run **signed-draft** on main, review each request in SignPath, and verify that the returned installer and its contents match the reviewed commit. The workflow fails on an invalid or missing timestamped signature. Draft creation never publishes a release automatically.

## Third-party inputs

The three vendored DLLs come from Libre Hardware Monitor 0.9.6 for .NET 10. System.Management.dll is the Windows runtime assembly at runtimes/win/lib/net10.0. Hashes are pinned in Build.ps1. When updating, verify provenance, update Notices.txt and the license files, then review the new hashes.
