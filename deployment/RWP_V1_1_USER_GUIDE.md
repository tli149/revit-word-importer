# Word Importer User Guide

Product: Word Importer

Host: Autodesk Revit 2024  
Models you can change: models that aren't workshared, and your own local copy of a central model on a shared folder. See `Workshared models`. Models on Revit Server or in the cloud can only be viewed.

## Install

1. Close Revit 2024.
2. Extract the complete `RWP-v1.6.0-Revit2024.zip` package to a local folder.
3. Open PowerShell in the extracted package folder and run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-RWP-v1.1.ps1
   ```

4. Start Revit and confirm the `Word Importer` tab has the `Place`, `Update`, and `Manage` panels.
5. Word Importer isn't digitally signed, so Revit asks before it loads it. Check the name and that the location is under `%LOCALAPPDATA%\RWP\RevitWordImporter\v1.6.0`. Then choose `Always Load`, or `Load Once` to be asked again next time.

See `RWP_V1_1_INSTALL_README.md` for custom Revit paths, first-start validation, and uninstall instructions.

## Ribbon

Word Importer has its own `Word Importer` tab with three panels:

- `Place`: `Link Word File` and `Place Text Frame`.
- `Update`: `Update Word Text` and `Update Changed on Sheet`. Open the panel's slide-out (the arrow at the bottom of the panel) for `Rebuild Word Text`.
- `Manage`: `Text Style` and `Manage Links`. Open the panel's slide-out for `Frame Report`.

If Revit cannot add another tab, the same buttons appear in one `Word Importer` panel on the Add-Ins tab instead.

## Core workflow

1. Open a sheet.
2. Click `Link Word File` and select a Word file (.docx). This links the file to the active sheet. Nothing is placed yet.
3. Click `Place Text Frame`. If the sheet has more than one linked Word file, choose the file. The frame is placed and filled with the text in one step.
4. If the text does not fit, place another frame. The text continues into it.
   A note such as `TEXT INCOMPLETE - 3 paragraphs did not fit` stays under the last frame until all of the text fits.
5. Edit and save the Word file.
6. Click `Update Changed on Sheet` to update every Word file on the active sheet whose file or frames have changed.

Word Importer reads the ordinary paragraphs of the Word file. Tables, pictures, headers, footers, and footnotes are left out. Text in content controls (including an automatic table of contents) and text boxes isn't supported: it can be missing or come out wrong. The note about text that did not fit doesn't count what was left out, so compare the sheet with the Word file before you issue it.

Resizing a frame updates the text of that Word file automatically. In a workshared model it doesn't: use `Update Word Text` when you finish changing the frame.

## Update and rebuild

- `Update Word Text` updates one Word file on the active sheet, chosen from a list, if the file or its frames have changed.
- `Update Changed on Sheet` does the same for every Word file on the active sheet. It is not project-wide.
- Both compare the Word file and the frames with the last update. They do not look at the text on the sheet, except the note that says some text did not fit, so nothing is redrawn when nothing has changed.
- `Rebuild Word Text` redraws one Word file even if nothing has changed. Use it when the text on the sheet looks wrong but Update says nothing has changed, for example after the text was edited or deleted by hand, or on a computer with different fonts.
- If a Word file is missing, changing while it is read, or unreadable, it is reported and its text on the sheet is left as it was. Other Word files may still update.
- The result names each Word file as updated, unchanged, or not updated with the reason and what to do. If paragraphs did not fit, it says how many, even when nothing has changed.
- After upgrading from 1.4.0 or earlier, run `Update Changed on Sheet` once for each sheet that has linked Word files. You can also do this in `Manage Links` without opening each sheet. You don't need to link files, place frames, or set the text style again. If some text does not fit, a note then appears under the last frame. If you upgrade from 1.3.3 or earlier, bold, italic, and underline from Word also appear. Bold text is wider, so some text may move to the next line or frame. Frames are not moved or resized.

## Manage Links

`Manage Links` shows every linked Word file, its status, and its frames.

- The `By Sheet` tab lists the Word files on the chosen sheet. The `By Word File` tab lists the sheets of the chosen Word file.
- The table shows the file (or sheet), `Status`, `Frames`, `Style`, and `Last updated`. Status sums up the link in a few words, for example `Up to date`, `3 paragraphs did not fit`, `Word file changed - update needed`, `Word file not found`, or `No frame yet - place a frame`.
- Select a row to see its details: the Word file path, file access, changes since the last update, drawing rules, frames and layout, the last update check (except in workshared models), the last successful update, the style, the frame and text note counts, and the link and frame IDs.

Actions on the selected row:

- `Update` and `Update Changed on Sheet` run the same updates as the ribbon buttons. `Update Changed on Sheet` uses the sheet of the selected row.
- `Move Frame to Another Link` moves one frame of the selected link to another Word file on the same sheet. The text in the frame changes to the other file.
- `Use Empty Frame` adds an empty frame on the sheet to the selected link and fills it with text.
- `Delete Link` removes the selected link and the text Word Importer placed for it, after you confirm. Its frames stay on the sheet as empty frames and can be used for another Word file.
- `Convert Old Frame` and `Use Old Frame` appear only when the sheet has frames from Word Importer 1.0. `Convert Old Frame` turns one into an empty frame. `Use Old Frame` turns one into a frame of the selected link and fills it with text. Other text notes are not changed.
- `Export Report` saves a report of all links and frames, for troubleshooting, and shows where it was saved.

Each change closes Manage Links, shows the result, and opens Manage Links again. If Revit didn't confirm whether a change was saved, Manage Links stays closed; check the model and its Undo list before you continue. On the `By Word File` tab, only `Update`, `Update Changed on Sheet`, `Delete Link`, and `Export Report` are available; moving frames and using empty or old frames are on the `By Sheet` tab. Buttons that do not fit the selection are unavailable. In your own local copy of a workshared model, only `Update`, `Update Changed on Sheet`, and `Export Report` are available on both tabs. In other workshared models you can only look at the links and use `Export Report`. See `Workshared models`.

## Text Style

`Text Style` changes the font, size, and spacing used for one linked Word file, then redraws its text.

- Choose a `Text type` from the project's text types (the same list Revit shows when you place text). Its font, text size, and width factor are used. Word Importer does not change your text types; it keeps its own copy. If no text type matches the current style, the list starts with `Custom (...)`, which keeps the current values.
- `Space between paragraphs` sets the gap between paragraphs. `Indent per level` sets how far each list level moves to the right. The indents in the Word file decide the level, not the distance.
- Sizes are shown and typed in the project's units, with the unit symbol and without trailing zeros.
- Select `Show advanced settings` to set `Font`, `Text size`, and `Width factor` yourself when no text type fits, and for `Gap after bullet or number`, `Frame margin`, and `Bottom safety margin`.
- Choose the font from the fonts installed on this computer. A font that is not installed is shown as `(not installed)` and must be changed before you apply. If Word Importer can't read the list of installed fonts, type the font name.
- `Apply` redraws the text and keeps the window open; the result is shown at the bottom of the window. `Apply and Close` redraws the text and closes the window. `Close` closes it without applying. Changes you already applied stay.
- If a value is not valid, the dialog names the field and moves to it.
- If Revit doesn't allow a value (for example a very small or very large text size), Revit undoes the change and the window stays open. The message names the field and, when Word Importer can find one, a value on that side that Revit accepts with this font (for example `Use 0.231 mm or more.`). If Revit can't confirm that it undid the change, the window closes and the message says so.
- Bold, italic, and underline come from Word. To change them, edit the Word file, then update. If the text type itself is bold, all of the text is bold. Other Word formatting, such as font, text size, and color, is not used.

## Frame Report

`Frame Report`, on the `Manage` panel's slide-out, shows a technical report of all text frames, for troubleshooting. It changes nothing.

## Frame size and text

Text starts at the frame's drawn top-left corner, inside the frame margin, and fills the frame's drawn width and height. If a frame is too short for one line, it receives no text. Text continues in the next frame of the same Word file. If some text still does not fit, a note under the last frame says how many paragraphs did not fit. It shows even when the frame is hidden, and it prints. To fix it, unhide the frame and enlarge it, or place another frame. The note goes away when all the text fits. A paragraph is never split between frames, so a long paragraph needs a frame tall enough for all of it.

Use frames as they are placed, without rotating or mirroring them. In a rotated frame the text stays horizontal and fills the upright rectangle around the frame. If you mirror a frame, Word Importer can stop recognizing it, and it gets no text. Delete it and place a new one.

To keep frame lines off the sheet, hide the frames in their drafting view. Use `Hide in View > Elements` or `Hide in View > Category`. Word Importer still updates the text. After you hide or show frames, Manage Links may show `Update needed`. If it does, use `Update Word Text` once. The text stays where it is. To resize a hidden frame, unhide it first. Turn on `Reveal Hidden Elements`, select the frame, and use `Unhide in View`.

Word files are independent: working on one Word file does not redraw, change, or delete the text of another. The exception is `Move Frame to Another Link`, which redraws both Word files involved. You can link any number of Word files. Word Importer is tested with two Word files on one sheet.

In a model that isn't workshared, Word Importer updates the text automatically when you resize or move a frame. If that update fails, Revit shows a Word Importer warning. Use `Show` in the warning to find the frame.

- `Word Importer couldn't update the text to match the frame. The frame is back to its previous size.`
- `Word Importer couldn't update the text to match the frame. Some frames may not be back to their previous size. Check the frames and their text on the sheet before you continue.`

## Workshared models

Work in your own local copy of the central model. The central model must be a file on a shared folder.

You can link Word files, place text frames, update or rebuild text, and change the text style. In `Manage Links`, you can see every link and use `Update`, `Update Changed on Sheet`, and `Export Report`.

These are not available in workshared models:

- `Move Frame to Another Link`, `Use Empty Frame`, `Delete Link`, `Convert Old Frame`, and `Use Old Frame`.
- Text that follows the frame. When you resize or move a frame, its text stays as it was. Revit reminds you the first time you change a frame after you open the model. When you finish, use `Update Word Text`.

In these models you can only use `Manage Links` and `Frame Report` to look at the links and frames:

- The central model itself, opened directly.
- A detached model that keeps its worksets. A detached model without worksets works like a model that isn't workshared.
- Any model on Revit Server or in the cloud.

If you copied the central model yourself and kept its file name, save your copy once before you use Word Importer.

### Before your team starts

- Keep the Word files where everyone can open them with the same path. `Z:\Specs\Spec.docx` and `\\server\Specs\Spec.docx` count as two different files, even when they lead to the same one.
- Install the same version of Word Importer for everyone who changes its text in the model.
- Let one person place the first text frame in the model and synchronize it. Then the others use `Reload Latest` and start.

### Work on the same model

1. When you finish, use `Synchronize with Central` and relinquish what you borrowed.
2. The others use `Reload Latest`. They can then see your text and change it.

- Changes that others haven't synchronized don't appear in your model, and Word Importer can't tell you about them.
- If someone else is working on the same text, that text stays as it was. The message says who it is, when Revit can tell. Ask them to synchronize and relinquish it. Then use `Reload Latest` and try again.
- Linking a new Word file also borrows the sheet. Until you synchronize and relinquish it, others can't link a Word file to that sheet.

### Before you issue sheets

Use `Reload Latest`, then `Update Changed on Sheet` on each sheet that has linked Word files. After a frame or a Word file changes, the text and the note about text that did not fit stay as they were until someone updates them.

### Earlier versions of Word Importer

Some earlier versions can only view workshared models. The text stays on the sheets, but those versions don't list frames that were added while the model was workshared.

If you detach a model and discard its worksets, don't update its text with one of those versions. The text in the added frames would be deleted. Use this version or a later one.

## Known limitations

- Typing a new `RWP_Height` in Properties changes the frame from its top edge; the bottom edge stays.
- When you drag the bottom handle, Revit moves the frame to keep its top edge. If the automatic update after such a drag fails for another reason, only the frame's width and height are restored, so the frame can stay moved; use Undo.

## Evidence and diagnostics

Word Importer keeps evidence files of its operations under `deployment\generated` in the installed version folder, by default:

`%LOCALAPPDATA%\RWP\RevitWordImporter\v1.6.0\deployment\generated`

Result dialogs no longer show these file paths. If an evidence file can't be written, the dialog says so and shows the intended path in its details; a change that was saved stays saved. `Export Report` in Manage Links and `Frame Report` show where they saved their reports. Use `Export Report` to save a report when troubleshooting link and frame state. Reports can contain Word file paths, sheet names, and Revit user names. Remove them before you share a report.
