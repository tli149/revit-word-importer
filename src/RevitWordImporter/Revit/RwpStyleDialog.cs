using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    internal enum StyleParameterField
    {
        TextSize,
        WidthFactor,
        Font
    }

    internal enum StyleParameterBoundDirection
    {
        None,
        Minimum,
        Maximum
    }

    internal static class StyleParameterText
    {
        internal static string Name(StyleParameterField field)
        {
            switch (field)
            {
                case StyleParameterField.TextSize: return "Text size";
                case StyleParameterField.WidthFactor: return "Width factor";
                default: return "Font";
            }
        }

        internal static string RejectionSentence(
            StyleParameterField field,
            StyleParameterBoundDirection direction,
            string boundText)
        {
            if (field == StyleParameterField.Font || direction == StyleParameterBoundDirection.None || String.IsNullOrEmpty(boundText))
            {
                return "Revit doesn't allow this " + Name(field) + ".";
            }
            if (field == StyleParameterField.TextSize)
            {
                return "Revit doesn't allow this " + Name(field) + " with this font. Use " + boundText +
                    (direction == StyleParameterBoundDirection.Minimum ? " or more." : " or less.");
            }
            return "Revit doesn't allow this " + Name(field) + ". Use " + boundText +
                (direction == StyleParameterBoundDirection.Minimum ? " or more." : " or less.");
        }
    }

    internal sealed class StyleApplyOutcome
    {
        public Autodesk.Revit.UI.Result Result { get; set; }
        public string CommandMessage { get; set; }
        public string Heading { get; set; }
        public string NextStep { get; set; }
        public string Details { get; set; }
        public bool Committed { get; set; }
        public RwpStylePreset AppliedStyle { get; set; }
        public string StatusLine { get; set; }
        public StyleParameterField? RejectedField { get; set; }
        public StyleParameterBoundDirection BoundDirection { get; set; }
        public string BoundText { get; set; }
    }

    internal sealed class RwpTextTypeChoice
    {
        public ElementId Id { get; set; }
        public string Name { get; set; }
        public string FontName { get; set; }
        public double TextSizeFeet { get; set; }
        public double WidthFactor { get; set; }
        public override string ToString()
        {
            return Name;
        }
    }

    internal sealed class RwpStyleEditRequest
    {
        public string PresetName { get; set; }
        public ElementId BaseTextTypeId { get; set; }
        public string FontName { get; set; }
        public double TextSizeFeet { get; set; }
        public double WidthFactor { get; set; }
        public double IndentStepFeet { get; set; }
        public double LabelGapFeet { get; set; }
        public double FramePaddingFeet { get; set; }
        public double ParagraphSpacingFeet { get; set; }
        public double OverflowSafetyFeet { get; set; }
    }

    /// <summary>Compact modal editor for the project-persisted Phase 5 preset.</summary>
    internal sealed class RwpStyleDialog : System.Windows.Forms.Form
    {
        private const double TextTypeLengthMatchToleranceFeet = 0.00000001;
        private const double TextTypeWidthMatchTolerance = 0.000001;
        // Window sizes in multiples of the font height. Revit's DPI setting scales the font but not
        // pixel sizes, so a fixed pixel width leaves too little room for the value column on scaled screens.
        private const int DefaultWidthInFontHeights = 60;
        private const int MinimumWidthInFontHeights = 40;
        private const int MinimumHeightInFontHeights = 16;
        private readonly Units _units;
        private readonly TextBox _presetName = new TextBox();
        private readonly ComboBox _baseTextType = new ComboBox();
        private readonly ComboBox _fontList = new ComboBox();
        private readonly TextBox _fontText = new TextBox();
        private readonly TextBox _textSize = new TextBox();
        private readonly TextBox _widthFactor = new TextBox();
        private readonly TextBox _indentStep = new TextBox();
        private readonly TextBox _labelGap = new TextBox();
        private readonly TextBox _framePadding = new TextBox();
        private readonly TextBox _paragraphSpacing = new TextBox();
        private readonly TextBox _overflowSafety = new TextBox();
        private readonly CheckBox _advanced = new CheckBox();
        private readonly Label _fontFailure = new Label();
        private readonly Label _notice = new Label();
        private readonly Label _status = new Label();
        private readonly Button _apply = new Button();
        private readonly Button _applyAndClose = new Button();
        private readonly Button _close = new Button();
        private readonly double[] _originalValues = new double[6];
        private readonly TextBox[] _lengthFields = new TextBox[6];
        private double _originalWidthFactor;
        private string _originalWidthFactorText;
        private readonly TableLayoutPanel _layout = new TableLayoutPanel();
        private bool _fontListAvailable;
        private readonly Func<RwpStyleEditRequest, StyleApplyOutcome> _applyRequest;
        private bool _anyCommitted;
        private int _row;
        // The height last set to match the content. A different current height means the user resized the window.
        private int _fittedHeight;

        public RwpStyleEditRequest Request { get; private set; }
        public bool AnyCommitted { get { return _anyCommitted; } }

        public RwpStyleDialog(IList<RwpTextTypeChoice> textTypes, RwpTextTypeChoice currentType, RwpStylePreset current, Units units, Func<RwpStyleEditRequest, StyleApplyOutcome> applyRequest = null)
        {
            if (textTypes == null || currentType == null || current == null || units == null)
            {
                throw new ArgumentException("A current style, project units and at least one Text Note type are required.");
            }

            _units = units;
            _applyRequest = applyRequest;
            Text = "Word Importer - Text Style";
            System.Drawing.Rectangle workingArea = Screen.FromControl(this).WorkingArea;
            MinimumSize = new System.Drawing.Size(
                Math.Min(workingArea.Width, Font.Height * MinimumWidthInFontHeights),
                Math.Min(workingArea.Height, Font.Height * MinimumHeightInFontHeights));
            Width = Math.Min(workingArea.Width, Font.Height * DefaultWidthInFontHeights);
            _fittedHeight = Height;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterScreen;

            _layout.Dock = DockStyle.Top;
            _layout.ColumnCount = 2;
            _layout.Padding = new Padding(12);
            _layout.AutoSize = true;
            _layout.ClientSizeChanged += delegate { FitStatusWidth(); };
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // The panel scrolls, not the table: a scrolling table can show a needless horizontal scroll bar.
            System.Windows.Forms.Panel scrollArea = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scrollArea.Controls.Add(_layout);
            Controls.Add(scrollArea);

            AddEditorRow("Style name", _presetName);
            AddEditorRow("Text type", _baseTextType);
            AddDescription("The font, text size and width factor come from this Revit text type. Change them in the advanced settings only if no text type fits.");
            ConfigureFonts(currentType);
            _fontFailure.AutoSize = true;
            _fontFailure.Text = "Word Importer couldn't read the list of installed fonts. Type the font name.";
            _fontFailure.Tag = "advanced";
            _fontFailure.Visible = false;
            AddLengthRow("Space between paragraphs", _paragraphSpacing, 1);
            AddLengthRow("Indent per level", _indentStep, 2);

            _advanced.Text = "Show advanced settings";
            _advanced.AutoSize = true;
            _advanced.CheckedChanged += AdvancedChanged;
            AddFullRow(_advanced);
            AddAdvancedEditorRow(StyleParameterText.Name(StyleParameterField.Font), _fontList, _fontText);
            AddFullRow(_fontFailure);
            AddAdvancedLengthRow(StyleParameterText.Name(StyleParameterField.TextSize), _textSize, 0, null);
            AddAdvancedNumericRow(StyleParameterText.Name(StyleParameterField.WidthFactor), _widthFactor, "Makes letters narrower (less than 1) or wider (more than 1).");
            AddAdvancedLengthRow("Gap after bullet or number", _labelGap, 3, null);
            AddAdvancedLengthRow("Frame margin", _framePadding, 4, "Space between the frame edge and the text.");
            AddAdvancedLengthRow("Bottom safety margin", _overflowSafety, 5, "Extra space kept at the bottom of each frame so the last line is not cut off.");

            _notice.AutoSize = true;
            UpdateNotice();
            AddFullRow(_notice);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Fill;
            _apply.Text = "Apply";
            _apply.AutoSize = true;
            _apply.Click += ApplyClicked;
            _applyAndClose.Text = "Apply and Close";
            _applyAndClose.AutoSize = true;
            _applyAndClose.Click += ApplyClicked;
            _close.Text = "Close";
            _close.AutoSize = true;
            _close.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(_close);
            buttons.Controls.Add(_applyAndClose);
            buttons.Controls.Add(_apply);
            AddFullRow(buttons);
            _status.AutoSize = true;
            _status.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _status.AutoEllipsis = false;
            _status.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            AddFullRow(_status);
            AcceptButton = _apply;
            CancelButton = _close;

            _baseTextType.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (RwpTextTypeChoice choice in textTypes.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                _baseTextType.Items.Add(choice);
            }
            RwpTextTypeChoice selected = textTypes.FirstOrDefault(item => MatchesCurrentStyle(item, currentType));
            if (selected == null)
            {
                selected = new RwpTextTypeChoice
                {
                    Id = currentType.Id,
                    Name = "Custom (" + currentType.FontName + ", " + FormatSheetLength(units, currentType.TextSizeFeet) + ")",
                    FontName = currentType.FontName,
                    TextSizeFeet = currentType.TextSizeFeet,
                    WidthFactor = currentType.WidthFactor
                };
                _baseTextType.Items.Insert(0, selected);
            }
            _baseTextType.SelectedIndex = _baseTextType.Items.Cast<RwpTextTypeChoice>().ToList().FindIndex(item => item.Id == selected.Id);
            _baseTextType.SelectedIndexChanged += BaseTextTypeChanged;

            _presetName.Text = String.IsNullOrWhiteSpace(current.PresetName) ? "RWP Style" : current.PresetName;
            SetLength(0, currentType.TextSizeFeet);
            SetWidthFactor(currentType.WidthFactor);
            SetLength(1, current.ParagraphSpacingFeet);
            SetLength(2, current.IndentStepFeet);
            SetLength(3, current.LabelGapFeet);
            SetLength(4, current.FramePaddingFeet);
            SetLength(5, current.OverflowSafetyFeet);
            _advanced.Checked = false;
            AdvancedChanged(this, EventArgs.Empty);
            ResizeToContent();
            UpdateApplyEnabled();
            TrackFieldChanges();
        }

        private void ConfigureFonts(RwpTextTypeChoice currentType)
        {
            IList<string> fonts = RwpFontAvailability.GetInstalledFonts(out _fontListAvailable);
            _fontList.DropDownStyle = ComboBoxStyle.DropDownList;
            _fontList.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _fontText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _fontText.Visible = !_fontListAvailable;
            _fontList.Visible = _fontListAvailable;
            _fontFailure.Visible = !_fontListAvailable;
            if (_fontListAvailable)
            {
                foreach (string font in fonts)
                {
                    _fontList.Items.Add(font);
                }
                SetSelectedFont(currentType.FontName, true);
                _fontList.SelectedIndexChanged += delegate { UpdateApplyEnabled(); };
            }
            else
            {
                SetSelectedFont(currentType.FontName, true);
            }
        }

        private int FindFont(string name)
        {
            for (int index = 0; index < _fontList.Items.Count; index++)
            {
                string listedFont = Convert.ToString(_fontList.Items[index]);
                if (String.Equals(listedFont, name, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(listedFont, name + " (not installed)", StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }
            return -1;
        }

        private void AddEditorRow(string label, System.Windows.Forms.Control editor, System.Windows.Forms.Control alternate = null)
        {
            _layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, _row);
            if (alternate == null)
            {
                editor.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                _layout.Controls.Add(editor, 1, _row);
                _layout.SetColumnSpan(editor, 1);
            }
            else
            {
                _layout.Controls.Add(editor, 1, _row);
                _layout.Controls.Add(alternate, 1, _row);
            }
            _row++;
        }

        private void AddAdvancedEditorRow(string label, System.Windows.Forms.Control editor, System.Windows.Forms.Control alternate = null)
        {
            int firstControl = _layout.Controls.Count;
            AddEditorRow(label, editor, alternate);
            for (int index = firstControl; index < _layout.Controls.Count; index++)
            {
                _layout.Controls[index].Tag = "advanced";
                _layout.Controls[index].Visible = false;
            }
        }

        private void AddLengthRow(string label, TextBox field, int index, bool advanced = false)
        {
            _lengthFields[index] = field;
            Label name = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Tag = advanced ? "advanced" : null };
            name.Visible = !advanced;
            _layout.Controls.Add(name, 0, _row);
            field.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            field.Tag = advanced ? "advanced" : null;
            field.Visible = !advanced;
            _layout.Controls.Add(field, 1, _row);
            _row++;
        }

        private void AddAdvancedLengthRow(string label, TextBox field, int index, string description)
        {
            AddLengthRow(label, field, index, true);
            if (description != null)
            {
                AddDescription(description, true);
            }
        }

        private void AddAdvancedNumericRow(string label, TextBox field, string description)
        {
            int before = _layout.Controls.Count;
            AddEditorRow(label, field);
            _layout.Controls[before].Tag = "advanced";
            _layout.Controls[before].Visible = false;
            field.Tag = "advanced";
            field.Visible = false;
            if (description != null)
            {
                AddDescription(description, true);
            }
        }

        private void AddDescription(string text, bool advanced = false)
        {
            Label description = new Label { Text = text, AutoSize = true, ForeColor = System.Drawing.SystemColors.GrayText, Tag = advanced ? "advanced" : null };
            _layout.Controls.Add(description, 1, _row++);
            _layout.SetColumnSpan(description, 1);
        }

        private void AddFullRow(System.Windows.Forms.Control control)
        {
            _layout.Controls.Add(control, 0, _row);
            _layout.SetColumnSpan(control, 2);
            _row++;
        }

        private string FormatLength(double feet)
        {
            return FormatSheetLength(_units, feet);
        }

        internal static string FormatSheetLength(Units units, double feet)
        {
            FormatOptions current = units.GetFormatOptions(SpecTypeId.SheetLength);
            FormatOptions formatting = new FormatOptions(current);
            formatting.UseDigitGrouping = false;
            if (formatting.CanSuppressTrailingZeros())
            {
                formatting.SuppressTrailingZeros = true;
            }
            if (formatting.CanHaveSymbol() && String.IsNullOrEmpty(formatting.GetSymbolTypeId().TypeId))
            {
                IList<ForgeTypeId> symbols = formatting.GetValidSymbols();
                foreach (ForgeTypeId symbol in symbols)
                {
                    if (!String.IsNullOrEmpty(symbol.TypeId))
                    {
                        formatting.SetSymbolTypeId(symbol);
                        break;
                    }
                }
            }
            FormatValueOptions valueOptions = new FormatValueOptions();
            valueOptions.SetFormatOptions(formatting);
            return UnitFormatUtils.Format(units, SpecTypeId.SheetLength, feet, false, valueOptions);
        }

        private void SetLength(int index, double value)
        {
            _originalValues[index] = value;
            _lengthFields[index].Text = FormatLength(value);
        }

        private void SetWidthFactor(double value)
        {
            _originalWidthFactor = value;
            _originalWidthFactorText = value.ToString("0.###", CultureInfo.CurrentCulture);
            _widthFactor.Text = _originalWidthFactorText;
        }

        private void SetSelectedFont(string fontName, bool markMissing)
        {
            if (_fontListAvailable)
            {
                int index = FindFont(fontName);
                if (index < 0)
                {
                    _fontList.Items.Insert(0, markMissing ? fontName + " (not installed)" : fontName);
                    index = 0;
                }
                _fontList.SelectedIndex = index;
            }
            else
            {
                _fontText.Text = fontName;
            }
        }

        private static bool MatchesCurrentStyle(RwpTextTypeChoice type, RwpTextTypeChoice currentType)
        {
            return String.Equals(type.FontName, currentType.FontName, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(type.TextSizeFeet - currentType.TextSizeFeet) <= TextTypeLengthMatchToleranceFeet &&
                Math.Abs(type.WidthFactor - currentType.WidthFactor) <= TextTypeWidthMatchTolerance;
        }

        private void BaseTextTypeChanged(object sender, EventArgs eventArgs)
        {
            RwpTextTypeChoice choice = _baseTextType.SelectedItem as RwpTextTypeChoice;
            if (choice == null)
            {
                return;
            }
            SetSelectedFont(choice.FontName, true);
            SetLength(0, choice.TextSizeFeet);
            SetWidthFactor(choice.WidthFactor);
            UpdateApplyEnabled();
            ClearStatus();
        }

        private void AdvancedChanged(object sender, EventArgs eventArgs)
        {
            foreach (System.Windows.Forms.Control control in _layout.Controls)
            {
                if (control.Tag as string == "advanced")
                {
                    control.Visible = _advanced.Checked;
                }
            }
            _fontList.Visible = _advanced.Checked && _fontListAvailable;
            _fontText.Visible = _advanced.Checked && !_fontListAvailable;
            _fontFailure.Visible = _advanced.Checked && !_fontListAvailable;
            ResizeToContent();
        }

        private void ResizeToContent()
        {
            FitStatusWidth();
            _layout.PerformLayout();
            // Keep a margin for the Revit taskbar and window borders.
            int maxHeight = Screen.FromControl(this).WorkingArea.Height - 40;
            int contentHeight = _layout.GetPreferredSize(new System.Drawing.Size(_layout.ClientSize.Width, 0)).Height;
            int fittedHeight = Math.Min(maxHeight, contentHeight + (Height - ClientSize.Height));
            if (Height != _fittedHeight)
            {
                // Keep the height the user chose, but still make room for content that would be hidden.
                Height = Math.Max(Height, fittedHeight);
                return;
            }
            Height = fittedHeight;
            _fittedHeight = Height;
        }

        private void FitStatusWidth()
        {
            _status.MaximumSize = new System.Drawing.Size(Math.Max(1, _layout.ClientSize.Width - _layout.Padding.Horizontal), 0);
        }

        private void UpdateNotice()
        {
            _notice.Text = _fontListAvailable
                ? "Word formatting is not imported. Only fonts installed on this computer can be used. Sizes use this project's units."
                : "Word formatting is not imported. Sizes use this project's units.";
        }

        private string SelectedFont()
        {
            return _fontListAvailable ? Convert.ToString(_fontList.SelectedItem) : _fontText.Text;
        }

        private void UpdateApplyEnabled()
        {
            string font = SelectedFont();
            bool enabled = !_fontListAvailable || (font != null && !font.EndsWith(" (not installed)", StringComparison.Ordinal));
            _apply.Enabled = enabled;
            _applyAndClose.Enabled = enabled;
            ClearStatus();
        }

        private void TrackFieldChanges()
        {
            _presetName.TextChanged += delegate { ClearStatus(); };
            _fontText.TextChanged += delegate { ClearStatus(); UpdateApplyEnabled(); };
            _textSize.TextChanged += delegate { ClearStatus(); };
            _widthFactor.TextChanged += delegate { ClearStatus(); };
            _paragraphSpacing.TextChanged += delegate { ClearStatus(); };
            _indentStep.TextChanged += delegate { ClearStatus(); };
            _labelGap.TextChanged += delegate { ClearStatus(); };
            _framePadding.TextChanged += delegate { ClearStatus(); };
            _overflowSafety.TextChanged += delegate { ClearStatus(); };
            _baseTextType.SelectedIndexChanged += delegate { ClearStatus(); };
        }

        private void ClearStatus()
        {
            if (_status.Text.Length == 0)
            {
                return;
            }
            _status.Text = String.Empty;
            ResizeToContent();
        }

        private bool TryLength(int index, out double value)
        {
            string text = _lengthFields[index].Text;
            if (String.Equals(text, FormatLength(_originalValues[index]), StringComparison.Ordinal))
            {
                value = _originalValues[index];
                return true;
            }
            return UnitFormatUtils.TryParse(_units, SpecTypeId.SheetLength, text, out value);
        }

        private bool ValidateLength(int index, string name, bool strictlyPositive, out double value)
        {
            if (!TryLength(index, out value))
            {
                MessageBox.Show(this, "Enter " + name + " as a length, for example " + FormatLength(1.0 / 12.0) + ".", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (index == 0 || index >= 3) { _advanced.Checked = true; }
                _lengthFields[index].Focus();
                return false;
            }
            if (strictlyPositive ? value <= 0.0 : value < 0.0)
            {
                MessageBox.Show(this, strictlyPositive ? name + " must be greater than 0." : name + " can't be negative.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (index == 0 || index >= 3) { _advanced.Checked = true; }
                _lengthFields[index].Focus();
                return false;
            }
            return true;
        }

        private void ApplyClicked(object sender, EventArgs eventArgs)
        {
            RwpTextTypeChoice choice = _baseTextType.SelectedItem as RwpTextTypeChoice;
            if (choice == null)
            {
                return;
            }
            if (String.IsNullOrWhiteSpace(_presetName.Text))
            {
                MessageBox.Show(this, "Enter a style name.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _presetName.Focus();
                return;
            }
            string font = SelectedFont();
            if (String.IsNullOrWhiteSpace(font) || (_fontListAvailable && font.EndsWith(" (not installed)", StringComparison.Ordinal)))
            {
                MessageBox.Show(this, "Choose a font.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _advanced.Checked = true;
                (_fontListAvailable ? (System.Windows.Forms.Control)_fontList : _fontText).Focus();
                return;
            }
            double textSize, widthFactor, paragraphSpacing, indentStep, labelGap, framePadding, overflowSafety;
            if (!ValidateLength(0, StyleParameterText.Name(StyleParameterField.TextSize), true, out textSize))
            {
                return;
            }
            if (!ValidateLength(1, "Space between paragraphs", false, out paragraphSpacing))
            {
                return;
            }
            if (!ValidateLength(2, "Indent per level", false, out indentStep))
            {
                return;
            }
            if (String.Equals(_widthFactor.Text, _originalWidthFactorText, StringComparison.Ordinal))
            {
                widthFactor = _originalWidthFactor;
            }
            else if (!TryDouble(_widthFactor.Text, out widthFactor))
            {
                MessageBox.Show(this, StyleParameterText.Name(StyleParameterField.WidthFactor) + " must be greater than 0.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _advanced.Checked = true;
                _widthFactor.Focus();
                return;
            }
            if (widthFactor <= 0.0)
            {
                MessageBox.Show(this, StyleParameterText.Name(StyleParameterField.WidthFactor) + " must be greater than 0.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _advanced.Checked = true;
                _widthFactor.Focus();
                return;
            }
            if (!ValidateLength(3, "Gap after bullet or number", false, out labelGap))
            {
                return;
            }
            if (!ValidateLength(4, "Frame margin", false, out framePadding))
            {
                return;
            }
            if (!ValidateLength(5, "Bottom safety margin", false, out overflowSafety))
            {
                return;
            }

            Request = new RwpStyleEditRequest
            {
                PresetName = _presetName.Text.Trim(), BaseTextTypeId = choice.Id, FontName = font.Trim(),
                TextSizeFeet = textSize, WidthFactor = widthFactor, ParagraphSpacingFeet = paragraphSpacing,
                IndentStepFeet = indentStep, LabelGapFeet = labelGap, FramePaddingFeet = framePadding,
                OverflowSafetyFeet = overflowSafety
            };
            if (_applyRequest == null)
            {
                return;
            }

            StyleApplyOutcome outcome = _applyRequest(Request);
            if (outcome == null)
            {
                return;
            }
            if (outcome.RejectedField.HasValue)
            {
                StyleParameterField rejectedField = outcome.RejectedField.Value;
                MessageBox.Show(this,
                    StyleParameterText.RejectionSentence(rejectedField, outcome.BoundDirection, outcome.BoundText),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                FocusRejectedField(rejectedField);
                return;
            }

            if (outcome.Committed)
            {
                _anyCommitted = true;
                _presetName.Text = Request.PresetName;
                SetSelectedFont(Request.FontName, false);
                SetLength(0, Request.TextSizeFeet);
                SetWidthFactor(Request.WidthFactor);
                SetLength(1, Request.ParagraphSpacingFeet);
                SetLength(2, Request.IndentStepFeet);
                SetLength(3, Request.LabelGapFeet);
                SetLength(4, Request.FramePaddingFeet);
                SetLength(5, Request.OverflowSafetyFeet);
            }
            if (sender == _apply && outcome.Committed && outcome.Result == Autodesk.Revit.UI.Result.Succeeded)
            {
                _status.Text = outcome.StatusLine;
                ResizeToContent();
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void FocusRejectedField(StyleParameterField field)
        {
            if (field == StyleParameterField.TextSize)
            {
                _advanced.Checked = true;
                _textSize.Focus();
            }
            else if (field == StyleParameterField.WidthFactor)
            {
                _advanced.Checked = true;
                _widthFactor.Focus();
            }
            else
            {
                _advanced.Checked = true;
                (_fontListAvailable ? (System.Windows.Forms.Control)_fontList : _fontText).Focus();
            }
        }

        private static bool TryDouble(string text, out double value)
        {
            return Double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
