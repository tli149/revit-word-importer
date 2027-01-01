# Word Importer — Revit 2024 Installation

This package contains Word Importer 1.6.0 for Autodesk Revit 2024.

## Requirements

- Windows with Autodesk Revit 2024 installed.
- A model that isn't workshared, or your own local copy of a central model on a shared folder. Models on Revit Server or in the cloud can only be viewed.
- Revit must be closed during installation or uninstallation.

## Install

1. Copy the ZIP to the computer where you use Revit.
2. Extract the entire ZIP to a normal local folder. Do not run the installer from inside the ZIP preview.
3. Open PowerShell in the extracted `RWP-v1.6.0-Revit2024` folder.
4. Run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-RWP-v1.1.ps1
   ```

5. Start Revit 2024.
6. Word Importer isn't digitally signed, so Revit asks before it loads it. Check that the name is `Word Importer` and that the location is under `%LOCALAPPDATA%\RWP\RevitWordImporter\v1.6.0`. Then choose `Always Load`, or `Load Once` to be asked again next time.
7. Confirm one `Word Importer` tab appears with the `Place`, `Update`, and `Manage` panels.

The default installation locations are:

- Product files: `%LOCALAPPDATA%\RWP\RevitWordImporter\v1.6.0`
- Revit manifest: `%APPDATA%\Autodesk\Revit\Addins\2024\RevitWordImporter.v1.1.addin`
- Runtime evidence: `%LOCALAPPDATA%\RWP\RevitWordImporter\v1.6.0\deployment\generated`

If Revit 2024 is installed in a non-default folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-RWP-v1.1.ps1 `
  -Revit2024InstallDir 'D:\Autodesk\Revit 2024'
```

## First-start check

1. Open or create a test model that isn't workshared.
2. Open a sheet.
3. On the `Word Importer` tab, confirm `Link Word File` and `Place Text Frame` in `Place`; `Update Word Text` and `Update Changed on Sheet` in `Update`, with `Rebuild Word Text` in its slide-out; and `Text Style` and `Manage Links` in `Manage`, with `Frame Report` in its slide-out.
4. Link a small Word file, place one text frame, and confirm that Place draws the text.
5. Open `Manage Links` and confirm the file appears with its status and assigned frame.

## Workshared models

You can use Word Importer in your own local copy of a central model on a shared folder. Some actions aren't available there, and other workshared models can only be viewed. Read `Workshared models` in `RWP_V1_1_USER_GUIDE.md` before your team starts.

Install the same version for everyone who changes Word Importer text in the model.

## Upgrade and manifest cleanup

The installer backs up and turns off the Revit manifests of older Word Importer versions and test builds before it writes the new one. Other vendors' Revit add-ins are not changed.

Backups use a unique directory and include original paths and SHA-256 values. Files of other versions are preserved. If an RWP registration exists in the all-users Addins directory or another installation target, resolve that conflict before proceeding; the installer stops instead of loading two product versions. The installer also refuses an installation directory that already holds another version's product DLL or files that aren't Word Importer's. Use a fresh directory for this version if existing files have different bytes.

## Return to an earlier version

1. Close Revit. Preserve this version's files, model copies, and evidence.
2. Use the earlier version's own package that was kept. Do not rebuild it from this package or from a saved manifest.
3. Verify that package's ZIP against the SHA-256 published with it (for example its `.sha256.txt` sidecar or its release record). Stop if it differs.
4. Extract that ZIP into a separate folder.
5. Run `Install-RWP-v1.1.ps1` from that extracted package. Do not use this package's installer.
6. Confirm exactly one active product manifest points to that package's DLL. Record the manifest path, Assembly value, and DLL hash. Do not start Revit while another Word Importer manifest is still active.
7. Start Revit and confirm that version's ribbon and recognition of existing Style / Frame / Link data. Also open a copy of a model edited by this version and confirm those objects are recognized.
8. If that version can only view workshared models, its list leaves out frames that were added while a model was workshared. Don't use it to update a model that was detached without its worksets: the text in those frames would be deleted.

## Uninstall

To remove the Revit manifest but preserve local files and evidence:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Uninstall-RWP-v1.1.ps1
```

To also remove the installed product files and local evidence:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Uninstall-RWP-v1.1.ps1 -RemoveInstalledFiles
```

`-RemoveInstalledFiles` removes only the folder that this version's installer recorded as its installation directory. It refuses the folder that holds all installed versions (and any folder above it), a folder without this version's installation record and DLL, a folder that contains another version's product DLL anywhere inside it, and a folder that is, contains, or sits below a link or junction. When it refuses, it changes nothing, and the Revit manifest stays in place.
