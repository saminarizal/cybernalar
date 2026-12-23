# Installing CyberNalar on Windows

**Requirements:** Windows 11 x64 (recommended) or a Windows 10 x64 edition that .NET 10 still supports. No administrator rights needed.

> **Important:** the CyberNalar 0.1.0-rc.2 installer **is not signed with an Authenticode certificate**. Windows SmartScreen shows "Windows protected your PC". On Windows 11 with **Smart App Control** turned on, unsigned files can be blocked entirely; in that case this installer cannot be used. Install only after you have verified the checksum.

## Installing
1. Verify the downloaded file in PowerShell: `Get-FileHash .\CyberNalar-<version>-win-x64-setup.exe -Algorithm SHA256`, then compare it with `SHA256SUMS.txt` from the release page.
2. Run the installer. If SmartScreen appears, click **More info**, then **Run anyway** (only after the checksum matches).
3. Follow the wizard. "Create a desktop shortcut" is selected by default. The app is installed for your account in `%LOCALAPPDATA%\Programs\CyberNalar` and appears in the Start menu.

Silent install (for IT administrators): `CyberNalar-<version>-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /CURRENTUSER /TASKS=desktopicon`.

## First use
The app shows a welcome screen, then helps you create a workspace. App data, preferences, logs, and local crash reports are in `%LOCALAPPDATA%\CyberNalar\`. The analysis engine (Python) is included; you do not need to install Python. AI analysis needs a local model (for example Ollama) installed separately.

## Updating
Run the installer of the new version; the old installation is replaced and your data stays. Create a workspace backup from the app before updating.

## Removing
Settings > Apps > Installed apps > CyberNalar > Uninstall. The uninstaller asks whether the data in `%LOCALAPPDATA%\CyberNalar` should be deleted too (default: **no**). Workspaces in other folders are not touched. A silent uninstall keeps the data unless `/DELETEUSERDATA` is given.
