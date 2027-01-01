# Changelog

## 1.6.0 (Pilot)

The first public version. Earlier versions were not published.

New since 1.5.1:

- You can use Word Importer in your own local copy of a central model on a
  shared folder. You can link Word files, place text frames, update and rebuild
  text, and change the text style. Read
  [Workshared models](deployment/RWP_V1_1_USER_GUIDE.md#workshared-models)
  before your team starts.
- If someone else is working on the same text, that text stays as it was and the
  message says who it is, when Revit can tell.

If you upgrade from 1.5.1, your links, frames, and text styles stay as they are.
If you upgrade from 1.4.0 or earlier, see
[Update and rebuild](deployment/RWP_V1_1_USER_GUIDE.md#update-and-rebuild).

Known issues:

- When you export a sheet to PDF from Revit, the space before bold, italic, or
  underlined words can be missing.
- In a workshared model, closing without saving after `Rebuild Word Text` can
  leave the old text borrowed under your name.

Read [Known issues](README.md#known-issues) for what to do.
