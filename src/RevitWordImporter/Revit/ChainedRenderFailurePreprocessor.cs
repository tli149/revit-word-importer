using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Editing = Autodesk.Revit.DB.BuiltInFailures.EditingFailures;

namespace RevitWordImporter.Revit
{
    internal enum EditRefusal { None, Owned, Stale, Unknown }

    internal sealed class ChainedRenderFailurePreprocessor : IFailuresPreprocessor
    {
        private readonly IList<string> _deletedWarnings = new List<string>();
        private readonly bool _deleteWarnings;
        private readonly Dictionary<Guid, HashSet<long?>> _errors = new Dictionary<Guid, HashSet<long?>>();
        private bool _critical;

        public ChainedRenderFailurePreprocessor(bool deleteWarnings)
        {
            _deleteWarnings = deleteWarnings;
        }

        public IList<string> DeletedWarnings { get { return _deletedWarnings; } }
        internal EditRefusal Refusal { get; private set; }
        internal string Owner { get; private set; }
        internal bool SheetOnly { get; private set; }
        internal bool HasErrors { get { return _errors.Count != 0; } }
        internal bool FatalRegeneration { get; private set; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            bool sawError = false;
            foreach (FailureMessageAccessor failure in failuresAccessor.GetFailureMessages())
            {
                FailureSeverity severity = failure.GetSeverity();
                if (severity == FailureSeverity.Warning)
                {
                    if (_deleteWarnings)
                    {
                        _deletedWarnings.Add(failure.GetDescriptionText());
                        failuresAccessor.DeleteWarning(failure);
                    }
                    continue;
                }

                if (severity == FailureSeverity.Error) sawError = true;
                else _critical = true;
                Guid id = failure.GetFailureDefinitionId().Guid;
                HashSet<long?> targets;
                if (!_errors.TryGetValue(id, out targets))
                    _errors.Add(id, targets = new HashSet<long?>());
                ICollection<ElementId> elements = failure.GetFailingElementIds();
                if (elements.Count == 0) targets.Add(null);
                foreach (ElementId element in elements) targets.Add(element.Value);
            }
            return sawError && !_critical ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }

        internal string WithDiagnostics(string detail)
        {
            return !HasErrors ? detail : detail + Environment.NewLine + String.Join(Environment.NewLine,
                _errors.Select(entry => entry.Key.ToString("D") + " [" + String.Join(", ",
                    entry.Value.Select(id => id.HasValue ? id.Value.ToString(CultureInfo.InvariantCulture) : String.Empty)) + "]"));
        }

        // Null means unlisted: only a target that someone else owns can make it a refusal.
        private static EditRefusal? Kind(Guid id)
        {
            if (id == Editing.ReloadNoGood.Guid || id == Editing.CannotBorrowBusyContention.Guid ||
                id == Editing.CannotEditEditingElements.Guid || id == Editing.BorrowElementsAtRisk.Guid)
                return EditRefusal.None;
            if (id == Editing.OwnElementsOutOfDate.Guid || id == Editing.OutOfDateElements.Guid ||
                id == Editing.ReloadBeforeMakeEditable.Guid || id == Editing.CannotEditDeletedElements.Guid)
                return EditRefusal.Stale;
            if (id == Editing.OwnedByOther.Guid || id == Editing.CannotEditElements.Guid) return EditRefusal.Owned;
            if (id == Editing.ElementNotEditable.Guid || id == Editing.HaveNoPermissionToEdit.Guid ||
                id == Editing.CannotCheckoutWorksets.Guid) return EditRefusal.Unknown;
            return null;
        }

        internal static EditRefusal Classify(ISet<EditRefusal?> kinds, bool allOther, IEnumerable<string> owners,
            string currentUser, out string owner)
        {
            owner = null;
            if (kinds.Count == 0 || kinds.Contains(EditRefusal.None) || (kinds.Contains(null) && !allOther))
                return EditRefusal.None;
            if (kinds.Count > 1) return EditRefusal.Unknown;
            if (kinds.Contains(EditRefusal.Stale)) return EditRefusal.Stale;
            if (!allOther || String.IsNullOrWhiteSpace(currentUser)) return EditRefusal.Unknown;
            string[] names = owners.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (names.Length != 1 || String.IsNullOrWhiteSpace(names[0]) ||
                String.Equals(currentUser.Trim(), names[0], StringComparison.OrdinalIgnoreCase))
                return EditRefusal.Unknown;
            owner = names[0];
            return EditRefusal.Owned;
        }

        internal void AfterRollback(Document document, ElementId sheetId)
        {
            if (_critical || !HasErrors) return;
            HashSet<EditRefusal?> kinds = new HashSet<EditRefusal?>();
            List<string> owners = new List<string>();
            string currentUser = null;
            bool allOther = false;
            try
            {
                foreach (Guid id in _errors.Keys) kinds.Add(Kind(id));
                if (kinds.Contains(EditRefusal.None)) return;
                var targets = new HashSet<long?>(_errors.Values.SelectMany(values => values));
                SheetOnly = sheetId != null && targets.Count == 1 && targets.Contains(sheetId.Value);
                if ((!kinds.Contains(EditRefusal.Stale) || kinds.Contains(null)) && !targets.Contains(null))
                {
                    foreach (long? target in targets)
                    {
                        ElementId id = new ElementId(target.Value);
                        string name;
                        if (document.GetElement(id) == null ||
                            WorksharingUtils.GetCheckoutStatus(document, id, out name) != CheckoutStatus.OwnedByOtherUser)
                            break;
                        owners.Add(name == null ? null : name.Trim());
                    }
                    allOther = owners.Count == targets.Count;
                    if (allOther) currentUser = document.Application.Username;
                }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                FatalRegeneration = true;
                return;
            }
            catch (Exception)
            {
                // A missing advisory cannot establish ownership or hide the original failure.
                if (kinds.Count == 0) return;
                allOther = false;
            }
            string owner;
            Refusal = Classify(kinds, allOther, owners, currentUser, out owner);
            Owner = owner;
        }
    }
}
