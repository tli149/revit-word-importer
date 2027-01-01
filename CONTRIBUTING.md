# Contributing

Bug reports, questions, and ideas are welcome as issues. For a code change,
please open an issue first so we can agree on it. Pull requests that weren't
discussed may be closed.

Don't upload client or project files to issues or pull requests. This includes
`.rvt` and `.docx` files, screenshots of project content, folder paths, and user
names. See [SECURITY.md](SECURITY.md) for security problems.

## How this repository is published

Development happens in a private repository. Each release is published here as
one snapshot, so the history here has one commit for each release. Some tests
and tools stay in the private repository because they use real project files. An
accepted change is added there first and appears here with the next release.

## What you need

- Windows with Windows PowerShell 5.1
- Autodesk Revit 2024. The build uses `RevitAPI.dll` and `RevitAPIUI.dll` from
  your installation; they are not included here.
- .NET Framework 4.8 (part of Windows)
- The NuGet packages `DocumentFormat.OpenXml` 3.5.1 and
  `DocumentFormat.OpenXml.Framework` 3.5.1 in your local NuGet folder
  (`%USERPROFILE%\.nuget\packages`)

If you have a .NET SDK, this puts both packages in the NuGet folder. Run it in
an empty folder outside this repository:

```powershell
dotnet new classlib
dotnet add package DocumentFormat.OpenXml --version 3.5.1
```

## Build and test

Run these in the repository folder:

```powershell
# Tests that don't need Revit to be running
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Run-B01-EvidenceTests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Run-V11-Phase1-PureTests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Run-V11-Phase3-PureTests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Run-V11-Phase4-PureTests.ps1

# Build the add-in and make the installation ZIP
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Build-V11-Release.ps1
```

The ZIP is written to a new folder under `deployment\generated`. The last lines
of the build show its full path. If Revit 2024 is in another
folder, add `-Revit2024InstallDir 'D:\Autodesk\Revit 2024'`.

## Where things are

| Folder | Contents |
|---|---|
| `src/RevitWordImporter/Docx` | Reads the Word file |
| `src/RevitWordImporter/Core` | Rules that don't depend on Revit |
| `src/RevitWordImporter/Revit` | Ribbon buttons, windows, and changes to the model |
| `build` | Version number and the list of source files in the add-in |
| `tools` | Build and test scripts |
| `deployment` | Installer and guides |
| `tests` | Tests and the text frame family |

Some file names and comments use `RWP` (the project's working name), `v1.1` (the
product line), or phase numbers. They are kept so that existing models and
installations keep working.
