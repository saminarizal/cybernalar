# Installing CyberNalar on macOS

**Requirements:** macOS 15 (Sequoia) or later on a Mac with Apple Silicon (M-series chip). Intel Macs are not supported yet. Check in Apple menu > About This Mac: the Chip line must say Apple M.

> **Important:** CyberNalar 0.1.0-rc.2 **is not signed with a Developer ID and is not notarized by Apple**. The package has only an ad-hoc signature. macOS refuses to open it the first time. Install only after you have verified the checksum (see `verify.md` / the Downloads page).

## Installing
1. Verify the downloaded file: `shasum -a 256 CyberNalar-<version>-macos-arm64.dmg`, then compare it with `SHA256SUMS.txt` from the release page.
2. Open the DMG and drag **CyberNalar** to the **Applications** folder.
3. Open CyberNalar from Applications. macOS shows a warning that the app cannot be verified; close the warning.
4. Open **System Settings > Privacy & Security**, scroll down, click **Open Anyway** for CyberNalar, then click **Open** in the next warning. This step is needed once; after that the app opens as usual.

Step 4 follows Apple's guide "Open apps safely on your Mac" (support.apple.com/102445). If your Mac is managed by an organization, an MDM policy may forbid this exception.

## First use
The app shows a welcome screen, then helps you create a workspace. All data is stored on your Mac:
- app data, preferences, logs, and local crash reports: `~/Library/Application Support/CyberNalar/`
- workspaces: in the default folder above or in a folder you choose.

The analysis engine (Python) is included in the app; you do not need to install Python. AI analysis needs a local model (for example Ollama) that you install yourself.

## Removing
1. Quit CyberNalar, then drag `CyberNalar.app` from Applications to the Trash.
2. Your data is **not** deleted. To delete it as well (this cannot be undone; make a backup first if needed), delete the folder `~/Library/Application Support/CyberNalar/` and any other workspace folders you created.
