# Word Importer for Revit 2024

Write your general notes in Word. Put them on a Revit sheet. When the Word file
changes, update the sheet with one click.

> **This is a pilot (1.6.0).** It's a personal project with no guaranteed
> support. Keep backups, and try it on a copy of your model first.

## What it looks like

**Your Word file**

<img src="images/general-notes-in-word.png" width="640" alt="General notes in a Word file, with numbered and lettered lists and some bold, italic, and underlined words.">

**The same notes on a Revit sheet**

<img src="images/general-notes-on-sheet.png" width="640" alt="The same notes as Revit text in Arial. The numbers, letters, bold, italic, and underline are the same as in Word.">

**The whole sheet**

<img src="images/whole-sheet.png" width="640" alt="An A1 Revit sheet with a title block. The notes are at the top left, with no frame around them and no view title below.">

Here, the text frame and the view title are hidden.
[See how to hide them](#show-only-the-text).

## What you can do

- **Keep your lists.** Numbers, letters, bullets, and levels come from Word.
- **Keep your emphasis.** Bold, italic, and underline come from Word too.
- **Use your own text style.** Choose the font, size, and spacing in Revit.
- **Split long text.** Text that doesn't fit continues in the next frame.
- **See every link in one list.** `Manage Links` shows which files need an update.

Word Importer never changes your Word file.

## Check that it fits your work

- You need **Revit 2024** and a **`.docx`** file.
- Tables, pictures, headers, footers, and footnotes are left out.
- Text in text boxes and content controls can be missing or come out wrong. An
  automatic table of contents is a content control.
- You won't see a warning about what was left out. **Compare the sheet with the
  Word file before you issue it.**
- Edit the text in Word, not in Revit. Changes you make in Revit are replaced.

Does your team share a central model? Read [Workshared models](#workshared-models)
first.

## Install

1. Open [Releases](../../releases). Under **Assets**, download
   `RWP-v1.6.0-Revit2024.zip`.
2. Close Revit.
3. Extract the whole ZIP to a folder on your computer.
4. In the extracted folder, open PowerShell and run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-RWP-v1.1.ps1
   ```

5. Start Revit. It asks about an add-in that isn't digitally signed. Check that
   the name is `Word Importer`, then choose `Always Load` or `Load Once`.

You now have a `Word Importer` tab. You don't need administrator rights.

Some file names say `v1.1`. That's the product line, not the version.

<details>
<summary>Check your download</summary>

Run this, then compare the result with `SHA256SUMS.txt` in the same release:

```powershell
Get-FileHash .\RWP-v1.6.0-Revit2024.zip -Algorithm SHA256
```

</details>

To upgrade or uninstall, see the
[installation guide](deployment/RWP_V1_1_INSTALL_README.md).

## Put your first Word file on a sheet

1. Open a sheet.
2. Click `Link Word File` and choose your file.
3. Click `Place Text Frame`, then click where the top-left corner should go.

Your notes appear in a text frame, like this:

<img src="images/text-frame.png" width="320" alt="A text frame on a sheet. The notes wrap to the width of the frame, and the view title is below it.">

**When the Word file changes,** save it and click `Update Changed on Sheet`.

**To resize the frame,** open the drafting view named after your Word file. Then
select the frame and drag its handles.

### Show only the text

To hide the frame:

1. Open the drafting view named after your Word file.
2. Right-click the frame and choose `Hide in View > Elements`.

To hide the view title:

1. On the sheet, select the view.
2. In Properties, change its type to `No Title`. If your project doesn't have
   that type, duplicate one and set `Show Title` to `No`.

You can still update the text after this. The
[user guide](deployment/RWP_V1_1_USER_GUIDE.md) covers every button.

## Workshared models

| Where you work | What you can do |
|---|---|
| Your own local copy of a central model on a shared folder | Link, place, and update. Some `Manage Links` actions are off. After you resize a frame, click `Update Word Text`. |
| The central model itself | View only |
| Revit Server or a cloud model | View only |

**Not tested yet:** two people working at the same time over a shared folder. We
tested on two computers, but carried the model between them on a USB drive.

Before your team starts, read
[Workshared models](deployment/RWP_V1_1_USER_GUIDE.md#workshared-models) in the
user guide.

## Known issues

- **Spaces can disappear in a PDF.** When you export a sheet to PDF from Revit,
  the space before bold, italic, or underlined words can be missing. The sheet
  in Revit looks right. Check the PDF before you issue it. So far, we've checked
  this on one computer.
- **Text can stay borrowed in a workshared model.** This can happen if you use
  `Rebuild Word Text` and close without saving, even if you choose to
  relinquish. Others may then be unable to update that text. After you rebuild,
  synchronize and relinquish before you close. We've seen this once and don't
  know the cause yet.

The user guide lists [more limitations](deployment/RWP_V1_1_USER_GUIDE.md#known-limitations).

## Get help or take part

- **Found a bug or have an idea?** [Open an issue](../../issues). Use a small
  made-up example, not client or project files.
- **Found a security problem?** Report it privately. See [SECURITY.md](SECURITY.md).
- **Want to build it or change the code?** See [CONTRIBUTING.md](CONTRIBUTING.md).

## License and trademarks

Word Importer is released under the [MIT License](LICENSE). It includes the Open
XML SDK; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Autodesk and Revit are registered trademarks or trademarks of Autodesk, Inc.,
and/or its subsidiaries and/or affiliates in the USA and/or other countries.
Microsoft and Word are trademarks of the Microsoft group of companies. This
project is independent. It is not affiliated with, sponsored by, or endorsed by
Autodesk or Microsoft.
