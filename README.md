# Word Importer for Revit 2024

Word Importer puts the text of a Word file on a Revit sheet and keeps the two
linked. Write your general notes or specifications in Word, place them on a
sheet as native Revit text, and update the sheet when the Word file changes.

<img src="images/general-notes-on-sheet.png" width="440" alt="Part of a Revit sheet: a text frame filled with general notes from a Word file. The numbered and lettered lists, bold, italic, and underlined words are kept.">

> **Status: Pilot (1.6.0).** Works with **Autodesk Revit 2024 only**. This is a
> personal project maintained in spare time, with no guaranteed support. Try it
> on a copy of your model first, keep backups, and check the sheets before you
> save, synchronize, or issue them.

## What it does

- **Link a Word file to a sheet.** Choose a `.docx` file. Word Importer only
  reads it and never changes it.
- **Place text frames.** The text fills the frame. If it doesn't fit, place
  another frame and the text continues there. If some text still doesn't fit, a
  note under the last frame says how many paragraphs are left out.
- **Update with one click.** Edit and save the Word file, then update one file
  or every changed file on the sheet.
- **Keep numbering and emphasis.** Numbered, lettered, and bulleted lists keep
  their labels and levels; you set the indent for each level in Revit. Bold,
  italic, and underline come from Word.
- **Choose the text style in Revit.** Font, size, and spacing are set for each
  linked file, starting from one of your project's text types.
- **See every link in one list.** `Manage Links` shows each file, its status,
  and its frames.

The result is ordinary Revit text, so you can print it and export it like any
other text on a sheet.

### What it doesn't do

- Tables are left out, along with all the text in them.
- Pictures, headers, footers, and footnotes don't appear on the sheet.
- Text in content controls (including an automatic table of contents) and text
  boxes isn't supported. It can be missing or come out wrong.
- Word Importer doesn't tell you on the sheet what it left out. The note about
  text that doesn't fit counts only the paragraphs it read. Compare the sheet
  with the Word file before you issue it.
- Font, text size, and color from Word aren't used. Unusual number formats can
  change to plain numbers.
- `.doc` files can't be linked. Save them as `.docx` first.
- Changes you make to the text in Revit don't go back to Word. They are
  replaced the next time the text is redrawn.

## Models you can use it in

| Model | What you can do |
|---|---|
| Not workshared | Everything |
| Your own local copy of a central model on a shared folder | Link, place, update, rebuild, and change the text style. Some `Manage Links` actions aren't available, and text doesn't follow a frame when you resize it. |
| The central model opened directly, or a detached model that keeps its worksets | View links and frames only |
| Revit Server or cloud models | View links and frames only |

Read [Workshared models](deployment/RWP_V1_1_USER_GUIDE.md#workshared-models)
before your team starts.

**Not tested yet:** two people working in the same model at the same time over a
shared folder. Workshared models were tested on two computers, but the model was
carried between them on a USB drive. Start with a copy of your central model.

## Install

1. Go to [Releases](../../releases) and download `RWP-v1.6.0-Revit2024.zip` from
   **Assets**. The green **Code** button gives you the source code, not the
   add-in.
2. Close Revit.
3. Extract the whole ZIP to a normal folder on your computer.
4. Open PowerShell in the extracted `RWP-v1.6.0-Revit2024` folder and run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-RWP-v1.1.ps1
   ```

5. Start Revit 2024. Word Importer isn't digitally signed, so Revit asks before
   it loads it. Check that the name is `Word Importer`, then choose
   `Always Load` or `Load Once`.
6. Open the `Word Importer` tab.

You don't need administrator rights. The installer copies files only to your own
user folders. File names still say `v1.1`; that is the name of the product line,
not the version you installed.

To check the download, compare its SHA-256 with `SHA256SUMS.txt` in the same
release:

```powershell
Get-FileHash .\RWP-v1.6.0-Revit2024.zip -Algorithm SHA256
```

For other Revit folders, upgrading, and uninstalling, see the
[installation guide](deployment/RWP_V1_1_INSTALL_README.md).

## Start using it

1. Open a sheet.
2. Click `Link Word File` and choose a `.docx` file.
3. Click `Place Text Frame`. The frame is placed and filled with the text.
4. Edit and save the Word file.
5. Click `Update Changed on Sheet`.

The [user guide](deployment/RWP_V1_1_USER_GUIDE.md) covers every button.

## Known issues

- **Text can stay borrowed after you close without saving.** In a workshared
  model, if you use `Rebuild Word Text` and then close without saving, the old
  text can stay borrowed under your name in the central model, even if you
  choose to relinquish it. Others may then be unable to update that text. This
  was seen once in testing, and the cause isn't known yet. After you rebuild
  text, synchronize and relinquish before you close the model.
- See [Known limitations](deployment/RWP_V1_1_USER_GUIDE.md#known-limitations)
  in the user guide for the rest.

## Feedback

- **Bugs and ideas:** [open an issue](../../issues). Please don't attach client
  or project files. Describe the problem with a small made-up example instead.
- **Security problems:** report them privately. See [SECURITY.md](SECURITY.md).
- **Code changes:** see [CONTRIBUTING.md](CONTRIBUTING.md).

## Build from source

[CONTRIBUTING.md](CONTRIBUTING.md) lists what you need and the commands to run.

## License and trademarks

Word Importer is released under the [MIT License](LICENSE). It includes the Open
XML SDK; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Autodesk and Revit are registered trademarks or trademarks of Autodesk, Inc.,
and/or its subsidiaries and/or affiliates in the USA and/or other countries.
Microsoft and Word are trademarks of the Microsoft group of companies. This
project is independent. It is not affiliated with, sponsored by, or endorsed by
Autodesk or Microsoft.
