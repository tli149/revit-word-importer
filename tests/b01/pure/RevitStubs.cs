using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitWordImporter.Revit
{
    internal sealed class LinkFramesUnresolvedException : FrameProblemException
    {
        internal LinkFramesUnresolvedException(string detail) : base(detail, "synthetic resolution failure") { }
    }
}

namespace Autodesk.Revit.DB
{
    public enum FailureSeverity
    {
        Warning,
        Error,
        DocumentCorruption
    }

    public enum FailureProcessingResult
    {
        Continue,
        ProceedWithRollBack
    }

    public interface IFailuresPreprocessor
    {
        FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor);
    }

    public sealed class FailureHandlingOptions
    {
        public IFailuresPreprocessor Processor;
        public bool Clear;
        public void SetFailuresPreprocessor(IFailuresPreprocessor processor) { Processor = processor; }
        public void SetClearAfterRollback(bool clear) { Clear = clear; }
    }

    public enum CheckoutStatus { NotOwned, OwnedByCurrentUser, OwnedByOtherUser }

    public static class WorksharingUtils
    {
        internal static readonly List<string> Events = new List<string>();
        internal static readonly Dictionary<long, string> Owners = new Dictionary<long, string>();
        internal static Exception Fault;
        internal static void ResetForTests() { Events.Clear(); Owners.Clear(); Fault = null; }

        public static CheckoutStatus GetCheckoutStatus(Document document, ElementId id, out string owner)
        {
            Events.Add("checkout");
            document.RecordNativeAccess("GetCheckoutStatus");
            if (Fault != null) document.RaiseForTests(Fault);
            return Owners.TryGetValue(id.Value, out owner) ? CheckoutStatus.OwnedByOtherUser : CheckoutStatus.NotOwned;
        }
    }

    public static class BuiltInFailures
    {
        public static class EditingFailures
        {
            public static readonly FailureDefinitionId ReloadNoGood = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId CannotBorrowBusyContention = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId CannotEditEditingElements = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId BorrowElementsAtRisk = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId OwnElementsOutOfDate = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId OutOfDateElements = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId ReloadBeforeMakeEditable = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId OwnedByOther = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId CannotEditElements = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId ElementNotEditable = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId HaveNoPermissionToEdit = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId CannotCheckoutWorksets = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId CannotEditDeletedElements = new FailureDefinitionId(Guid.NewGuid());
            public static readonly FailureDefinitionId CannotMoveElement = new FailureDefinitionId(Guid.NewGuid());
        }
    }

    public sealed class FailureMessageAccessor
    {
        public FailureMessageAccessor(FailureSeverity severity, string description)
        {
            Severity = severity;
            Description = description;
        }

        private FailureDefinitionId _id = new FailureDefinitionId(Guid.NewGuid());
        private ICollection<ElementId> _targets = new List<ElementId>();

        public FailureMessageAccessor(FailureSeverity severity, FailureDefinitionId id, params int[] ids)
            : this(severity, (string)null)
        {
            _id = id;
            _targets = ids.Select(value => new ElementId(value)).ToList();
        }

        public FailureDefinitionId GetFailureDefinitionId() { return _id; }
        public ICollection<ElementId> GetFailingElementIds() { return _targets; }

        public FailureSeverity GetSeverity()
        {
            return Severity;
        }

        public string GetDescriptionText()
        {
            return Description;
        }

        private FailureSeverity Severity { get; set; }
        private string Description { get; set; }
    }

    public sealed class FailuresAccessor
    {
        private readonly IList<FailureMessageAccessor> _failures;
        private readonly IList<FailureMessageAccessor> _deletedWarnings = new List<FailureMessageAccessor>();

        public FailuresAccessor(IEnumerable<FailureMessageAccessor> failures)
        {
            _failures = new List<FailureMessageAccessor>(failures);
        }

        public int GetFailureMessagesCallCountForTests { get; private set; }
        public int DeleteWarningCallCountForTests { get; private set; }
        public IList<FailureMessageAccessor> DeletedWarningsForTests { get { return _deletedWarnings; } }

        public IList<FailureMessageAccessor> GetFailureMessages()
        {
            GetFailureMessagesCallCountForTests++;
            return _failures;
        }

        public void DeleteWarning(FailureMessageAccessor failure)
        {
            DeleteWarningCallCountForTests++;
            _deletedWarnings.Add(failure);
        }
    }

    public sealed class FailureDefinitionId : IEquatable<FailureDefinitionId>
    {
        public FailureDefinitionId(Guid guid)
        {
            Guid = guid;
        }

        public Guid Guid { get; private set; }

        public bool Equals(FailureDefinitionId other)
        {
            return other != null && Guid == other.Guid;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as FailureDefinitionId);
        }

        public override int GetHashCode()
        {
            return Guid.GetHashCode();
        }
    }

    public sealed class FailureDefinition
    {
        private FailureDefinition(FailureDefinitionId id, FailureSeverity severity, string message)
        {
            Id = id;
            Severity = severity;
            Message = message;
        }

        public FailureDefinitionId Id { get; private set; }
        public FailureSeverity Severity { get; private set; }
        public string Message { get; private set; }

        public static FailureDefinition CreateFailureDefinition(
            FailureDefinitionId id,
            FailureSeverity severity,
            string message)
        {
            FailureDefinition definition = new FailureDefinition(id, severity, message);
            Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry()
                .RegisterForTests(definition);
            return definition;
        }
    }

    public sealed class FailureDefinitionAccessor
    {
        internal FailureDefinitionAccessor(FailureDefinition definition)
        {
            Definition = definition;
        }

        public FailureDefinition Definition { get; private set; }
    }

    public sealed class FailureDefinitionRegistry
    {
        private readonly IDictionary<Guid, FailureDefinition> _definitions =
            new Dictionary<Guid, FailureDefinition>();

        public int RegistrationCountForTests { get; private set; }

        public FailureDefinitionAccessor FindFailureDefinition(FailureDefinitionId id)
        {
            FailureDefinition definition;
            return id != null && _definitions.TryGetValue(id.Guid, out definition)
                ? new FailureDefinitionAccessor(definition)
                : null;
        }

        internal void RegisterForTests(FailureDefinition definition)
        {
            if (_definitions.ContainsKey(definition.Id.Guid))
            {
                throw new InvalidOperationException("duplicate failure definition id");
            }

            _definitions.Add(definition.Id.Guid, definition);
            RegistrationCountForTests++;
        }

        public void RemoveForTests(FailureDefinitionId id)
        {
            if (id != null)
            {
                _definitions.Remove(id.Guid);
            }
        }

        public void ResetForTests()
        {
            _definitions.Clear();
            RegistrationCountForTests = 0;
        }
    }

    public sealed class FailureMessage
    {
        public FailureMessage(FailureDefinitionId id)
        {
            FailureDefinitionId = id;
            FailingElements = new List<ElementId>();
            AdditionalElements = new List<ElementId>();
        }

        public FailureDefinitionId FailureDefinitionId { get; private set; }
        public IList<ElementId> FailingElements { get; private set; }
        public IList<ElementId> AdditionalElements { get; private set; }

        public void SetFailingElements(ICollection<ElementId> elementIds)
        {
            FailingElements = elementIds == null
                ? new List<ElementId>()
                : new List<ElementId>(elementIds);
        }

        public FailureMessage SetAdditionalElements(ICollection<ElementId> elementIds)
        {
            AdditionalElements = elementIds == null
                ? new List<ElementId>()
                : new List<ElementId>(elementIds);
            return this;
        }
    }

    public static class UnitTypeId
    {
        public static readonly object Feet = new object();
    }

    public sealed class ForgeTypeId { public string TypeId { get; set; } }
    public sealed class Units
    {
        public FormatOptions GetFormatOptions(ForgeTypeId spec) { return new FormatOptions(null); }
    }
    public sealed class FormatOptions
    {
        public FormatOptions(FormatOptions options) { }
        public bool UseDigitGrouping { get; set; }
        public bool SuppressTrailingZeros { get; set; }
        public double Accuracy { get; set; }
        public bool CanSuppressTrailingZeros() { return false; }
        public bool CanHaveSymbol() { return false; }
        public ForgeTypeId GetSymbolTypeId() { throw new NotSupportedException(); }
        public ForgeTypeId GetUnitTypeId() { throw new NotSupportedException(); }
        public IList<ForgeTypeId> GetValidSymbols() { throw new NotSupportedException(); }
        public void SetSymbolTypeId(ForgeTypeId symbol) { throw new NotSupportedException(); }
    }
    public sealed class FormatValueOptions { public void SetFormatOptions(FormatOptions options) { } }
    public static class UnitFormatUtils
    {
        public static string Format(Units units, ForgeTypeId spec, double value, bool edit, FormatValueOptions options)
        {
            return value.ToString();
        }
        public static bool TryParse(Units units, ForgeTypeId spec, string text, out double value)
        {
            return Double.TryParse(text, out value);
        }
    }
    public static class UnitUtils
    {
        public static double ConvertFromInternalUnits(double value, ForgeTypeId unit) { throw new NotSupportedException(); }
        public static double ConvertToInternalUnits(double value, ForgeTypeId unit) { throw new NotSupportedException(); }
    }
    public static class NamingUtils { public static bool IsValidName(string name) { return true; } }
    public enum ViewFamily { Drafting }
    public sealed class ViewFamilyType : Element
    {
        public ViewFamilyType(Document document, int id) : base(document, id) { }
        public ViewFamily ViewFamily { get { return ViewFamily.Drafting; } }
    }

    public static class SpecTypeId
    {
        public static readonly object Length = new object();
        public static readonly ForgeTypeId SheetLength = new ForgeTypeId();
    }

    public sealed class Application
    {
        public string Username { get; set; }
    }

    public sealed class ElementId : IEquatable<ElementId>
    {
        public static readonly ElementId InvalidElementId = new ElementId(-1);

        public ElementId(long value) : this(checked((int)value)) { }

        public ElementId(int value)
        {
            IntegerValue = value;
        }

        public int IntegerValue { get; private set; }

        public long Value
        {
            get { return IntegerValue; }
        }

        public bool Equals(ElementId other)
        {
            return !Object.ReferenceEquals(other, null) && IntegerValue == other.IntegerValue;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as ElementId);
        }

        public override int GetHashCode()
        {
            return IntegerValue;
        }

        public static bool operator ==(ElementId left, ElementId right)
        {
            if (Object.ReferenceEquals(left, right))
            {
                return true;
            }

            if (Object.ReferenceEquals(left, null) || Object.ReferenceEquals(right, null))
            {
                return false;
            }

            return left.Equals(right);
        }

        public static bool operator !=(ElementId left, ElementId right)
        {
            return !(left == right);
        }
    }

    public sealed class FilteredElementCollector : IEnumerable<Element>
    {
        private readonly Document _document;
        public FilteredElementCollector(Document document) { _document = document; }

        private IEnumerable<Element> _elements;
        public FilteredElementCollector OfClass(Type type)
        {
            _document.RecordNativeAccess("FilteredElementCollector.OfClass");
            if (type == typeof(DataStorage)) _document.StorageScansForTests++;
            if (type == typeof(TextNote)) _document.TextScansForTests++;
            if (type == typeof(Viewport)) _document.ViewportScansForTests++;
            _elements = _document.ElementsForTests.Where(type.IsInstanceOfType);
            return this;
        }
        public IEnumerator<Element> GetEnumerator() { return _elements.GetEnumerator(); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    public sealed class ModelPath : IDisposable
    {
        public string Path;
        public bool ServerPath, CloudPath, ThrowOnCompare;
        public bool Empty { get { return String.IsNullOrEmpty(Path); } }
        public int Compare(ModelPath other)
        {
            if (ThrowOnCompare || other.ThrowOnCompare) throw new System.InvalidOperationException();
            return String.Compare(Path, other.Path, StringComparison.OrdinalIgnoreCase);
        }
        public void Dispose() { }
    }

    public static class ModelPathUtils
    {
        public static ModelPath ConvertUserVisiblePathToModelPath(string path)
        {
            if (path == "invalid") throw new ArgumentException();
            return new ModelPath { Path = path };
        }
        public static string ConvertModelPathToUserVisiblePath(ModelPath path) { return path.Path; }
    }

    public sealed class BasicFileInfo : IDisposable
    {
        public bool IsLocal, IsCentral, IsWorkshared, IsInProgress;
        public string CentralPath;
        public static BasicFileInfo Saved;
        public static int Reads, Disposals;
        public static string LastPath;
        public static bool ThrowOnExtract;
        public static BasicFileInfo Extract(string path)
        {
            Reads++;
            LastPath = path;
            if (ThrowOnExtract) throw new System.IO.IOException();
            return Saved;
        }
        public void Dispose() { Disposals++; }
    }

    public sealed class Document
    {
        public Units GetUnits() { return new Units(); }
        public Document Create { get { return this; } }
        public FamilyInstance NewFamilyInstance(XYZ point, FamilySymbol symbol, View view)
        {
            var frame = new FamilyInstance(this, 9102);
            foreach (string name in new[] { RevitWordImporter.Revit.FrameContract.WidthParameter,
                RevitWordImporter.Revit.FrameContract.HeightParameter })
                frame.SetParameterForTests(name, new Parameter(frame, StorageType.Double, 0));
            return frame;
        }
        // Corruption after a fatal regeneration failure belongs to the native
        // document, so every wrapper of the same native document shares it.
        // A poisoned document records and rejects each member access; the
        // record is written before the throw so a swallowed attempt still
        // counts.
        private static readonly ISet<Guid> PoisonedNativeDocuments = new HashSet<Guid>();
        private static readonly IList<string> PoisonAccessLog = new List<string>();
        private static readonly IList<string> CleanupAccessLog = new List<string>();
        private static readonly IList<string> PostFatalCleanupAccessLog = new List<string>();
        private static Document LastCreatedForTests;
        public static bool ThrowOnPoisonAccessForTests { get; set; }

        private const int SyntheticDefaultTypeId = 7001;

        private readonly Guid _nativeDocumentId;
        private readonly bool _throwOnEquals;
        private readonly string _title;
        private readonly Application _application;
        private readonly IDictionary<int, Element> _elements = new Dictionary<int, Element>();
        private readonly IList<FailureMessage> _postedFailures = new List<FailureMessage>();
        private readonly Queue<Exception> _regenerateOutcomes = new Queue<Exception>();
        private string _pathName;
        private bool _isValidObject;

        public Document(string username, string title)
            : this(username, title, Guid.NewGuid(), true, false)
        {
        }

        private Document(
            string username,
            string title,
            Guid nativeDocumentId,
            bool isValidObject,
            bool throwOnEquals)
        {
            _application = new Application { Username = username };
            _title = title;
            _pathName = title;
            _nativeDocumentId = nativeDocumentId;
            _isValidObject = isValidObject;
            _throwOnEquals = throwOnEquals;
            LastCreatedForTests = this;
        }

        public static int EqualsInvocationCountForTests { get; private set; }

        public static Document CreateManagedWrapper(Document source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }

            Document wrapper = new Document(
                source._application.Username,
                source._title,
                source._nativeDocumentId,
                source._isValidObject,
                false);
            wrapper.SetPathNameForTests(source._pathName);
            return wrapper;
        }

        public static Document CreateEqualsThrowingWrapper(Document source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }

            Document wrapper = new Document(
                source._application.Username,
                source._title,
                source._nativeDocumentId,
                true,
                true);
            wrapper.SetPathNameForTests(source._pathName);
            return wrapper;
        }

        public static Document CreateInvalidWrapper(Document source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }

            Document wrapper = new Document(
                source._application.Username,
                source._title,
                source._nativeDocumentId,
                false,
                false);
            wrapper.SetPathNameForTests(source._pathName);
            return wrapper;
        }

        public static void ResetIdentityCountersForTests()
        {
            EqualsInvocationCountForTests = 0;
        }

        public void InvalidateForTests()
        {
            _isValidObject = false;
        }

        public void SetPathNameForTests(string pathName)
        {
            _pathName = pathName ?? String.Empty;
        }

        public Application Application
        {
            get
            {
                RecordNativeAccess("Document.Application");
                return _application;
            }
        }

        public string Title
        {
            get
            {
                RecordNativeAccess("Document.Title");
                return _title;
            }
        }

        public string PathName
        {
            get
            {
                RecordNativeAccess("Document.PathName");
                return _pathName;
            }
        }

        public readonly Queue<bool> ValidityForTests = new Queue<bool>();
        public bool IsValidObject
        {
            get
            {
                RecordNativeAccess("Document.IsValidObject");
                return ValidityForTests.Count == 0 ? _isValidObject : ValidityForTests.Dequeue();
            }
        }

        public bool IsModifiable
        {
            get
            {
                RecordNativeAccess("Document.IsModifiable");
                return true;
            }
        }

        public const string CentralFile = @"\\server\share\Project.rvt";
        public ModelPath CentralForTests = new ModelPath { Path = CentralFile };
        public bool IsFamilyDocument { get; set; }
        public bool IsModelInCloud { get; set; }
        public bool IsDetached { get; set; }
        public bool ThrowOnCentral { get; set; }
        public int CentralReads;
        public ModelPath GetWorksharingCentralModelPath()
        {
            CentralReads++;
            if (ThrowOnCentral) throw new System.InvalidOperationException();
            return CentralForTests;
        }

        public bool IsWorkshared
        {
            get
            {
                RecordNativeAccess("Document.IsWorkshared");
                return SharedForTests;
            }
        }

        public View ActiveViewForTests { get; set; }
        public View ActiveView
        {
            get
            {
                RecordNativeAccess("Document.ActiveView");
                return ActiveViewForTests;
            }
        }

        public bool SharedForTests { get; set; }
        public int StorageScansForTests { get; set; }
        public int TextScansForTests { get; set; }
        public int ViewportScansForTests { get; set; }
        public int WritesForTests { get; set; }
        public IEnumerable<Element> ElementsForTests { get { return _elements.Values; } }

        public Element GetElement(string uniqueId)
        {
            RecordNativeAccess("Document.GetElement");
            return _elements.Values.SingleOrDefault(element => element.UniqueId == uniqueId);
        }

        public Element GetElement(ElementId id)
        {
            RecordNativeAccess("Document.GetElement");
            Element element;
            return id != null && _elements.TryGetValue(id.IntegerValue, out element)
                ? element
                : null;
        }

        public Exception PostFailureFaultForTests { get; set; }
        public IList<FailureMessage> PostedFailuresForTests
        {
            get { return new List<FailureMessage>(_postedFailures); }
        }

        public void PostFailure(FailureMessage failureMessage)
        {
            RecordNativeAccess("Document.PostFailure");
            if (PostFailureFaultForTests != null) throw PostFailureFaultForTests;
            _postedFailures.Add(failureMessage);
        }

        // The real call returns the ids it deleted; callers here ignore them.
        public ICollection<ElementId> Delete(ElementId id)
        {
            RecordNativeAccess("Document.Delete");
            if (_elements.Remove(id.IntegerValue)) WritesForTests++;
            return new List<ElementId> { id };
        }

        public ElementId GetDefaultElementTypeId(ElementTypeGroup group)
        {
            RecordNativeAccess("Document.GetDefaultElementTypeId");
            return new ElementId(SyntheticDefaultTypeId);
        }

        /// <summary>
        /// Succeeds unless a scripted outcome says otherwise.  A scripted
        /// RegenerationFailedException poisons the document before it is
        /// thrown, which models the API rule that a failed regeneration leaves
        /// the document unreadable.
        /// </summary>
        public void Regenerate()
        {
            RecordNativeAccess("Document.Regenerate");
            RegenerateCallCountForTests++;
            SyntheticCallLog.Add(SyntheticCallLog.Regenerate);
            Exception outcome = _regenerateOutcomes.Count == 0 ? null : _regenerateOutcomes.Dequeue();
            if (outcome != null)
            {
                RaiseForTests(outcome);
            }
        }

        public Guid NativeDocumentIdForTests
        {
            get { return _nativeDocumentId; }
        }

        public override bool Equals(object obj)
        {
            RecordNativeAccess("Document.Equals");
            EqualsInvocationCountForTests++;
            if (!_isValidObject || _throwOnEquals)
            {
                throw new InvalidOperationException("synthetic invalid Revit Document wrapper");
            }

            Document other = obj as Document;
            if (other == null)
            {
                return false;
            }

            if (!other._isValidObject || other._throwOnEquals)
            {
                throw new InvalidOperationException("synthetic invalid Revit Document wrapper");
            }

            return _nativeDocumentId == other._nativeDocumentId;
        }

        // Every synthetic document intentionally collides on hash code.  The
        // production session must use native Document.Equals, while title/path
        // and hash values remain adversarial collisions and invalid keys.
        public override int GetHashCode()
        {
            RecordNativeAccess("Document.GetHashCode");
            return 17;
        }

        public int RegenerateCallCountForTests { get; private set; }

        /// <summary>
        /// Queues the outcome of each later Regenerate call: null succeeds,
        /// any other value is thrown.
        /// </summary>
        public void ScriptRegenerateForTests(params Exception[] outcomes)
        {
            foreach (Exception outcome in outcomes)
            {
                _regenerateOutcomes.Enqueue(outcome);
            }
        }

        internal void AddElementForTests(Element element)
        {
            _elements[element.IdForTests.IntegerValue] = element;
        }

        public bool IsPoisonedForTests
        {
            get { return PoisonedNativeDocuments.Contains(_nativeDocumentId); }
        }

        public void PoisonForTests()
        {
            PoisonedNativeDocuments.Add(_nativeDocumentId);
        }

        /// <summary>
        /// Only for a test's explicit assumption that Revit has handed control
        /// back and a later callback may read the API again.  It is not
        /// evidence that a native document recovered.
        /// </summary>
        public void ClearPoisonForTests()
        {
            PoisonedNativeDocuments.Remove(_nativeDocumentId);
        }

        public static int PoisonAccessCountForTests
        {
            get { return PoisonAccessLog.Count; }
        }

        public static IList<string> PoisonAccessLogForTests
        {
            get { return new List<string>(PoisonAccessLog); }
        }

        public static void ResetPoisonStateForTests()
        {
            PoisonedNativeDocuments.Clear();
            PoisonAccessLog.Clear();
            CleanupAccessLog.Clear();
            PostFatalCleanupAccessLog.Clear();
            ThrowOnPoisonAccessForTests = false;
        }

        /// <summary>
        /// The one place where an injected failure becomes an exception, so a
        /// fatal regeneration failure poisons the document first no matter
        /// which collaborator raises it.
        /// </summary>
        internal void RaiseForTests(Exception fault)
        {
            if (fault is Autodesk.Revit.Exceptions.RegenerationFailedException)
            {
                PoisonForTests();
            }

            throw fault;
        }

        internal void RecordNativeAccess(string member)
        {
            if (PoisonedNativeDocuments.Contains(_nativeDocumentId))
            {
                PoisonAccessLog.Add(member);
                if (ThrowOnPoisonAccessForTests)
                {
                    throw new InvalidOperationException(
                        "synthetic access to a document after a fatal regeneration failure: " + member);
                }
            }
        }

        internal static void RecordAccessToAnyPoisonedDocumentForTests(string member)
        {
            if (PoisonedNativeDocuments.Count > 0)
            {
                PoisonAccessLog.Add(member);
                if (ThrowOnPoisonAccessForTests)
                {
                    throw new InvalidOperationException(
                        "synthetic access to a document after a fatal regeneration failure: " + member);
                }
            }
        }

        internal static void RaiseGlobalFatalForTests(Exception fault)
        {
            if (LastCreatedForTests != null)
            {
                LastCreatedForTests.PoisonForTests();
            }
            throw fault;
        }

        internal void RecordCleanupAccessForTests(string member)
        {
            CleanupAccessLog.Add(member);
            if (PoisonedNativeDocuments.Contains(_nativeDocumentId))
            {
                PostFatalCleanupAccessLog.Add(member);
            }
        }

        public static int CleanupAccessCountForTests
        {
            get { return CleanupAccessLog.Count; }
        }

        public static IList<string> PostFatalCleanupAccessLogForTests
        {
            get { return new List<string>(PostFatalCleanupAccessLog); }
        }
    }

    public enum UndoOperation
    {
        Unknown,
        TransactionCommitted,
        TransactionRolledBack,
        TransactionGroupRolledBack,
        TransactionUndone,
        TransactionRedone
    }

    public enum TransactionStatus
    {
        Uninitialized,
        Started,
        Committed,
        RolledBack,
        Pending,
        Error,
        Proceed
    }

    /// <summary>
    /// Top-level transaction stand-in for TransactionCommit.  Commit returns
    /// the scripted status, Committed unless a test queued another one.
    /// RollBack returns RolledBack unless a test scripted another status or a
    /// fault; like the API it is legal only while the status is Started.
    /// </summary>
    public sealed class Transaction : IDisposable
    {
        internal static readonly Queue<FailureMessageAccessor[]> FailuresForTests = new Queue<FailureMessageAccessor[]>();
        private FailureHandlingOptions _options;
        public FailureHandlingOptions GetFailureHandlingOptions()
        {
            if (_status != TransactionStatus.Started || _options != null) throw new InvalidOperationException();
            return new FailureHandlingOptions();
        }
        public void SetFailureHandlingOptions(FailureHandlingOptions options)
        {
            if (!options.Clear || options.Processor == null) throw new InvalidOperationException();
            _options = options;
            WorksharingUtils.Events.Add("configured");
        }

        private sealed class ScriptedCommit
        {
            public TransactionStatus? Status { get; set; }
            public Exception Fault { get; set; }
        }

        private static readonly Queue<ScriptedCommit> CommitOutcomes = new Queue<ScriptedCommit>();

        // One entry per later RollBack call: a fault is thrown, otherwise the
        // status is returned (null stands for the normal RolledBack).
        private sealed class ScriptedRollBack
        {
            public TransactionStatus? Status { get; set; }

            public Exception Fault { get; set; }
        }

        private static readonly Queue<ScriptedRollBack> RollBackOutcomes = new Queue<ScriptedRollBack>();
        private static readonly Queue<Exception> GetStatusFaults = new Queue<Exception>();
        private static readonly Queue<Exception> StartFaults = new Queue<Exception>();
        private static readonly Queue<Exception> DisposeFaults = new Queue<Exception>();

        private TransactionStatus _status = TransactionStatus.Uninitialized;
        private readonly Document _document;

        // Transactions that were started, so a test can see that none was
        // opened after Revit did not confirm a commit.
        public static int StartCountForTests { get; private set; }

        // RollBack calls, counted before the API's Started rule is applied.
        public static int RollBackCountForTests { get; private set; }
        public static int GetStatusCountForTests { get; private set; }

        public Transaction(Document document, string name)
        {
            if (document == null)
            {
                throw new ArgumentNullException("document");
            }
            _document = document;
        }

        /// <summary>
        /// Queues the status of each later Commit call: null commits, any
        /// other value is returned instead.
        /// </summary>
        public static void ScriptCommitStatusesForTests(params TransactionStatus?[] statuses)
        {
            foreach (TransactionStatus? status in statuses)
            {
                CommitOutcomes.Enqueue(new ScriptedCommit { Status = status });
            }
        }

        /// <summary>
        /// Queues the status each later RollBack call returns (and leaves the
        /// transaction in): null is the normal RolledBack.
        /// </summary>
        public static void ScriptRollBackStatusesForTests(params TransactionStatus?[] statuses)
        {
            foreach (TransactionStatus? status in statuses)
            {
                RollBackOutcomes.Enqueue(new ScriptedRollBack { Status = status });
            }
        }

        /// <summary>
        /// Queues the outcome of each later RollBack call: null succeeds, any
        /// other value is thrown before the status changes, so the transaction
        /// is still Started and its changes are still in the model.
        /// </summary>
        public static void ScriptRollBackFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults)
            {
                RollBackOutcomes.Enqueue(new ScriptedRollBack { Fault = fault });
            }
        }

        /// <summary>
        /// Queues the outcome of each later GetStatus call: null answers
        /// normally, any other value is thrown.
        /// </summary>
        public static void ScriptGetStatusFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults)
            {
                GetStatusFaults.Enqueue(fault);
            }
        }

        public static void ScriptStartFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) { StartFaults.Enqueue(fault); }
        }

        public static void ScriptCommitFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) { CommitOutcomes.Enqueue(new ScriptedCommit { Fault = fault }); }
        }

        public static void ScriptDisposeFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) { DisposeFaults.Enqueue(fault); }
        }

        public static void ResetForTests()
        {
            FailuresForTests.Clear();
            WorksharingUtils.ResetForTests();
            CommitOutcomes.Clear();
            RollBackOutcomes.Clear();
            GetStatusFaults.Clear();
            StartFaults.Clear();
            DisposeFaults.Clear();
            StartCountForTests = 0;
            RollBackCountForTests = 0;
            GetStatusCountForTests = 0;
        }

        public TransactionStatus Start()
        {
            _document.RecordNativeAccess("Transaction.Start");
            StartCountForTests++;
            Exception fault = StartFaults.Count == 0 ? null : StartFaults.Dequeue();
            if (fault != null) { _document.RaiseForTests(fault); }
            _status = TransactionStatus.Started;
            return _status;
        }

        // Revit runs updaters before Commit returns.
        public static Action DuringCommitForTests;

        public TransactionStatus Commit()
        {
            _document.RecordNativeAccess("Transaction.Commit");
            if (DuringCommitForTests != null) DuringCommitForTests();
            TransactionStatus automatic = PreprocessForTests() ? TransactionStatus.RolledBack : TransactionStatus.Committed;
            ScriptedCommit scripted = CommitOutcomes.Count == 0 ? null : CommitOutcomes.Dequeue();
            if (scripted != null && scripted.Fault != null) { _document.RaiseForTests(scripted.Fault); }
            _status = scripted == null || !scripted.Status.HasValue ? automatic : scripted.Status.Value;
            WorksharingUtils.Events.Add("commit " + _status);
            if (_options != null && _status == TransactionStatus.Pending) _document.PoisonForTests();
            return _status;
        }

        // Revit runs the preprocessor at the end of a transaction, whether it commits or rolls back.
        private bool PreprocessForTests()
        {
            if (FailuresForTests.Count == 0) return false;
            var messages = FailuresForTests.Dequeue();
            if (messages == null || _options == null) return false;
            FailureProcessingResult result = _options.Processor.PreprocessFailures(new FailuresAccessor(messages));
            WorksharingUtils.Events.Add(result.ToString());
            return result == FailureProcessingResult.ProceedWithRollBack;
        }

        // Like the Revit API, RollBack is legal only while the status is
        // Started, and the returned status is what the caller must check.
        public TransactionStatus RollBack()
        {
            _document.RecordCleanupAccessForTests("Transaction.RollBack");
            RollBackCountForTests++;
            if (_status != TransactionStatus.Started)
            {
                throw new InvalidOperationException(
                    "synthetic Transaction.RollBack called while the status is " + _status);
            }

            ScriptedRollBack scripted = RollBackOutcomes.Count == 0 ? null : RollBackOutcomes.Dequeue();
            if (scripted != null && scripted.Fault != null)
            {
                _document.RaiseForTests(scripted.Fault);
            }

            PreprocessForTests();
            _status = scripted != null && scripted.Status.HasValue
                ? scripted.Status.Value
                : TransactionStatus.RolledBack;
            WorksharingUtils.Events.Add("rollback " + _status);
            if (_options != null && _status != TransactionStatus.RolledBack) _document.PoisonForTests();
            return _status;
        }

        // Like Revit, disposing a transaction that is still Started rolls it
        // back; any other status is left as Commit reported it.
        public void Dispose()
        {
            _document.RecordCleanupAccessForTests("Transaction.Dispose");
            Exception fault = DisposeFaults.Count == 0 ? null : DisposeFaults.Dequeue();
            if (fault != null) { _document.RaiseForTests(fault); }
            if (_status == TransactionStatus.Started)
            {
                _status = TransactionStatus.RolledBack;
            }
        }

        public TransactionStatus GetStatus()
        {
            _document.RecordNativeAccess("Transaction.GetStatus");
            GetStatusCountForTests++;
            Exception fault = GetStatusFaults.Count == 0 ? null : GetStatusFaults.Dequeue();
            if (fault != null)
            {
                _document.RaiseForTests(fault);
            }

            return _status;
        }
    }

    public sealed class SubTransaction
    {
        private sealed class ScriptedCommit
        {
            public TransactionStatus? Status { get; set; }
            public Exception Fault { get; set; }
        }

        public static bool ThrowOnStartForTests { get; set; }

        public static bool ThrowOnCommitForTests { get; set; }

        // RollBack is the one call a fatal-regeneration cleanup may still make,
        // so it is counted separately from every other member access.  A null
        // entry is a RollBack that succeeds and returns RolledBack.
        private sealed class ScriptedRollBack
        {
            public Exception Fault { get; set; }

            // True when the fault is raised before the stub restores its state
            // or changes its status, as a RollBack that fails early would.
            public bool BeforeAnyChange { get; set; }

            // The status RollBack returns instead of RolledBack.
            public TransactionStatus? Status { get; set; }
        }

        private static readonly Queue<ScriptedRollBack> RollBackOutcomes = new Queue<ScriptedRollBack>();
        private static readonly Queue<Exception> StartFaults = new Queue<Exception>();
        private static readonly Queue<ScriptedCommit> CommitOutcomes = new Queue<ScriptedCommit>();

        public static int CreatedCountForTests { get; private set; }

        // Commit calls that returned Committed.
        public static int CommitCountForTests { get; private set; }

        public static int RollBackCountForTests { get; private set; }

        public static int RollBackAfterPoisonCountForTests { get; private set; }
        public static int GetStatusCountForTests { get; private set; }

        /// <summary>
        /// Queues the status of each later Commit call: null commits, any
        /// other value is returned instead.  A RolledBack status also restores
        /// the storage state, as Revit's failure handling would have.
        /// </summary>
        public static void ScriptCommitStatusesForTests(params TransactionStatus?[] statuses)
        {
            foreach (TransactionStatus? status in statuses)
            {
                CommitOutcomes.Enqueue(new ScriptedCommit { Status = status });
            }
        }

        public static void ScriptCommitFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) { CommitOutcomes.Enqueue(new ScriptedCommit { Fault = fault }); }
        }

        /// <summary>
        /// Queues the outcome of each later RollBack call: null succeeds, any
        /// other value is thrown after the stub restored its storage state and
        /// set its status to RolledBack.
        /// </summary>
        public static void ScriptRollBackFaultsForTests(params Exception[] faults)
        {
            EnqueueRollBackFaults(faults, false);
        }

        /// <summary>
        /// Like <see cref="ScriptRollBackFaultsForTests"/>, but a fault is
        /// thrown before anything is restored and before the status changes, so
        /// the SubTransaction is still Started and its changes are still in the
        /// model when RollBack fails.
        /// </summary>
        public static void ScriptRollBackFaultsBeforeAnyChangeForTests(params Exception[] faults)
        {
            EnqueueRollBackFaults(faults, true);
        }

        private static void EnqueueRollBackFaults(Exception[] faults, bool beforeAnyChange)
        {
            foreach (Exception fault in faults)
            {
                RollBackOutcomes.Enqueue(fault == null
                    ? null
                    : new ScriptedRollBack { Fault = fault, BeforeAnyChange = beforeAnyChange });
            }
        }

        /// <summary>
        /// Queues the status each later RollBack call returns: null is the
        /// normal RolledBack.  Any other status models a rollback that Revit
        /// did not finish (for example Pending while failure handling is
        /// delayed): the changes are not restored and the status becomes the
        /// returned one.
        /// </summary>
        public static void ScriptRollBackStatusesForTests(params TransactionStatus?[] statuses)
        {
            foreach (TransactionStatus? status in statuses)
            {
                RollBackOutcomes.Enqueue(status == null ? null : new ScriptedRollBack { Status = status });
            }
        }

        /// <summary>
        /// Queues the outcome of each later Start call: null succeeds, any
        /// other value is thrown before the subtransaction counts as started.
        /// </summary>
        public static void ScriptStartFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults)
            {
                StartFaults.Enqueue(fault);
            }
        }

        public static void ResetCountersForTests()
        {
            RollBackOutcomes.Clear();
            StartFaults.Clear();
            CommitOutcomes.Clear();
            ThrowOnStartForTests = false;
            ThrowOnCommitForTests = false;
            CreatedCountForTests = 0;
            CommitCountForTests = 0;
            RollBackCountForTests = 0;
            RollBackAfterPoisonCountForTests = 0;
            GetStatusCountForTests = 0;
        }

        private readonly Document _document;
        private TransactionStatus _status = TransactionStatus.Uninitialized;
        private readonly IDictionary<DataStorage, IDictionary<Guid, ExtensibleStorage.Entity>> _snapshots =
            new Dictionary<DataStorage, IDictionary<Guid, ExtensibleStorage.Entity>>();
        private readonly IDictionary<DataStorage, int> _writeCounts =
            new Dictionary<DataStorage, int>();

        public SubTransaction(Document document)
        {
            if (document == null)
            {
                throw new ArgumentNullException("document");
            }

            _document = document;
            CreatedCountForTests++;
        }

        public void Start()
        {
            _document.RecordNativeAccess("SubTransaction.Start");
            Exception fault = StartFaults.Count == 0 ? null : StartFaults.Dequeue();
            if (fault != null)
            {
                _document.RaiseForTests(fault);
            }

            if (ThrowOnStartForTests)
            {
                throw new InvalidOperationException("synthetic nested receipt transaction start failure");
            }

            foreach (DataStorage storage in DataStorage.AllForTests)
            {
                _snapshots[storage] = storage.CaptureState();
                _writeCounts[storage] = storage.WriteCount;
            }

            _status = TransactionStatus.Started;
            SyntheticCallLog.Add(SyntheticCallLog.SubTransactionStart);
        }

        // A status query reads the document, so a poisoned document rejects it
        // and counts it; the updater must never ask after a fatal failure.
        public TransactionStatus GetStatus()
        {
            _document.RecordNativeAccess("SubTransaction.GetStatus");
            GetStatusCountForTests++;
            return _status;
        }

        public TransactionStatus Commit()
        {
            _document.RecordNativeAccess("SubTransaction.Commit");
            if (_status != TransactionStatus.Started)
            {
                throw new InvalidOperationException("synthetic nested receipt transaction was not started");
            }

            if (ThrowOnCommitForTests)
            {
                throw new InvalidOperationException("synthetic nested receipt transaction commit failure");
            }

            ScriptedCommit scripted = CommitOutcomes.Count == 0 ? null : CommitOutcomes.Dequeue();
            if (scripted != null && scripted.Fault != null) { _document.RaiseForTests(scripted.Fault); }
            _status = scripted == null || !scripted.Status.HasValue ? TransactionStatus.Committed : scripted.Status.Value;
            if (_status == TransactionStatus.RolledBack)
            {
                RestoreSnapshots();
            }
            else if (_status == TransactionStatus.Committed)
            {
                CommitCountForTests++;
                SyntheticCallLog.Add(SyntheticCallLog.SubTransactionCommit);
            }

            return _status;
        }

        // Like the Revit API, RollBack is legal only while the status is
        // Started, and the returned status is what the caller must check.  The
        // call is counted before it is refused, so a test sees an attempt that
        // the real API would have rejected with an exception.
        public TransactionStatus RollBack()
        {
            _document.RecordCleanupAccessForTests("SubTransaction.RollBack");
            RollBackCountForTests++;
            if (_document.IsPoisonedForTests)
            {
                RollBackAfterPoisonCountForTests++;
            }

            SyntheticCallLog.Add(SyntheticCallLog.SubTransactionRollBack);
            if (_status != TransactionStatus.Started)
            {
                throw new InvalidOperationException(
                    "synthetic SubTransaction.RollBack called while the status is " + _status);
            }

            ScriptedRollBack scripted = RollBackOutcomes.Count == 0 ? null : RollBackOutcomes.Dequeue();
            if (scripted != null && scripted.BeforeAnyChange)
            {
                _document.RaiseForTests(scripted.Fault);
            }

            if (scripted != null && scripted.Status.HasValue && scripted.Status.Value != TransactionStatus.RolledBack)
            {
                // Revit reports a rollback it has not finished: nothing is
                // restored, so the changes are still in the model.
                _status = scripted.Status.Value;
                return _status;
            }

            RestoreSnapshots();
            _status = TransactionStatus.RolledBack;
            if (scripted != null && scripted.Fault != null)
            {
                _document.RaiseForTests(scripted.Fault);
            }

            return _status;
        }

        private void RestoreSnapshots()
        {
            foreach (KeyValuePair<DataStorage, IDictionary<Guid, ExtensibleStorage.Entity>> snapshot in _snapshots)
            {
                snapshot.Key.RestoreState(snapshot.Value);
                snapshot.Key.RestoreWriteCount(_writeCounts[snapshot.Key]);
            }
        }
    }

    /// <summary>
    /// Ordered record of the calls the reflow tests want to compare, shared by
    /// the Revit stubs and the same-name product stand-ins.
    /// </summary>
    internal static class SyntheticCallLog
    {
        public const string Regenerate = "document.regenerate";
        public const string SubTransactionStart = "subtransaction.start";
        public const string SubTransactionCommit = "subtransaction.commit";
        public const string SubTransactionRollBack = "subtransaction.rollback";
        public const string StorageWrite = "storage.write";
        public const string LinkUpsert = "link.upsert";
        public const string ProjectMerge = "project-index.merge";
        public const string LinkIndexSave = "link-index.save";

        private static readonly List<string> Entries = new List<string>();

        public static void Add(string entry)
        {
            Entries.Add(entry);
        }

        public static List<string> Snapshot()
        {
            return new List<string>(Entries);
        }

        public static void Reset()
        {
            Entries.Clear();
        }
    }

    public sealed class TransactionGroup : IDisposable
    {
        private sealed class GroupOutcome
        {
            public TransactionStatus? Status { get; set; }
            public Exception Fault { get; set; }
        }

        private static readonly Queue<GroupOutcome> AssimilateOutcomes = new Queue<GroupOutcome>();
        private static readonly Queue<GroupOutcome> RollBackOutcomes = new Queue<GroupOutcome>();
        private static readonly Queue<Exception> DisposeOutcomes = new Queue<Exception>();
        private readonly Document _document;

        public static int AssimilateCountForTests { get; private set; }
        public static int RollBackCountForTests { get; private set; }
        public static int DisposeCountForTests { get; private set; }

        public static int Starts;
        public TransactionStatus Start() { Starts++; return TransactionStatus.Started; }

        public TransactionGroup(Document document, string name)
        {
            _document = document;
        }

        public static void ScriptAssimilateOutcomesForTests(params TransactionStatus?[] statuses)
        {
            foreach (TransactionStatus? status in statuses)
                AssimilateOutcomes.Enqueue(new GroupOutcome { Status = status });
        }

        public static void ScriptRollBackOutcomesForTests(params TransactionStatus?[] statuses)
        {
            foreach (TransactionStatus? status in statuses)
                RollBackOutcomes.Enqueue(new GroupOutcome { Status = status });
        }

        public static void ScriptAssimilateFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) AssimilateOutcomes.Enqueue(new GroupOutcome { Fault = fault });
        }

        public static void ScriptRollBackFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) RollBackOutcomes.Enqueue(new GroupOutcome { Fault = fault });
        }

        public static void ScriptDisposeFaultsForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) DisposeOutcomes.Enqueue(fault);
        }

        public static void ResetForTests()
        {
            AssimilateOutcomes.Clear(); RollBackOutcomes.Clear(); DisposeOutcomes.Clear();
            Starts = 0; AssimilateCountForTests = 0; RollBackCountForTests = 0; DisposeCountForTests = 0;
        }

        public TransactionStatus Assimilate()
        {
            _document.RecordNativeAccess("TransactionGroup.Assimilate");
            AssimilateCountForTests++;
            WorksharingUtils.Events.Add("assimilate");
            GroupOutcome outcome = AssimilateOutcomes.Count == 0 ? null : AssimilateOutcomes.Dequeue();
            if (outcome != null && outcome.Fault != null) _document.RaiseForTests(outcome.Fault);
            return outcome == null || !outcome.Status.HasValue ? TransactionStatus.Committed : outcome.Status.Value;
        }

        public TransactionStatus RollBack()
        {
            _document.RecordCleanupAccessForTests("TransactionGroup.RollBack");
            RollBackCountForTests++;
            WorksharingUtils.Events.Add("group rollback");
            GroupOutcome outcome = RollBackOutcomes.Count == 0 ? null : RollBackOutcomes.Dequeue();
            if (outcome != null && outcome.Fault != null) _document.RaiseForTests(outcome.Fault);
            return outcome == null || !outcome.Status.HasValue ? TransactionStatus.RolledBack : outcome.Status.Value;
        }

        public void Dispose()
        {
            _document.RecordCleanupAccessForTests("TransactionGroup.Dispose");
            DisposeCountForTests++;
            Exception fault = DisposeOutcomes.Count == 0 ? null : DisposeOutcomes.Dequeue();
            if (fault != null) _document.RaiseForTests(fault);
        }
    }

    public sealed class DataStorage : Element
    {
        private static readonly IList<DataStorage> AllStorages = new List<DataStorage>();
        private readonly IDictionary<Guid, ExtensibleStorage.Entity> _entities =
            new Dictionary<Guid, ExtensibleStorage.Entity>();
        private static readonly Queue<Exception> FatalSetEntityOutcomes = new Queue<Exception>();

        private static int _nextId = 50000;
        private readonly Document _owner;

        public static DataStorage Create(Document document)
        {
            DataStorage storage = new DataStorage(document, ++_nextId);
            document.AddElementForTests(storage);
            document.WritesForTests++;
            return storage;
        }

        private DataStorage(Document document, int id) : base(document, id)
        {
            _owner = document;
            AllStorages.Add(this);
        }

        public DataStorage(int elementId, string uniqueId) : this(null, elementId)
        {
            UniqueId = uniqueId;
        }

        internal static IList<DataStorage> AllForTests
        {
            get { return new List<DataStorage>(AllStorages); }
        }

        public static void ScriptFatalSetEntityOutcomesForTests(params Exception[] faults)
        {
            foreach (Exception fault in faults) { FatalSetEntityOutcomes.Enqueue(fault); }
        }

        public static void ResetForTests()
        {
            FatalSetEntityOutcomes.Clear();
        }

        public bool ThrowOnSet { get; set; }

        public int WriteCount { get; private set; }

        public override ExtensibleStorage.Entity GetEntity(ExtensibleStorage.Schema schema)
        {
            ExtensibleStorage.Entity entity;
            if (schema != null && _entities.TryGetValue(schema.GUID, out entity))
            {
                return entity.Clone();
            }

            return new ExtensibleStorage.Entity(schema);
        }

        public override void SetEntity(ExtensibleStorage.Entity entity)
        {
            Document.RecordAccessToAnyPoisonedDocumentForTests("DataStorage.SetEntity");
            Exception fatal = FatalSetEntityOutcomes.Count == 0 ? null : FatalSetEntityOutcomes.Dequeue();
            if (fatal != null) { Document.RaiseGlobalFatalForTests(fatal); }
            if (ThrowOnSet)
            {
                throw new InvalidOperationException("synthetic DataStorage write failure");
            }

            if (entity == null || entity.Schema == null)
            {
                throw new ArgumentException("A valid entity is required.");
            }

            _entities[entity.Schema.GUID] = entity.Clone();
            if (_owner != null) _owner.WritesForTests++;
            WriteCount++;
            SyntheticCallLog.Add(SyntheticCallLog.StorageWrite);
        }

        public ExtensibleStorage.Entity Snapshot(Guid schemaGuid)
        {
            ExtensibleStorage.Entity entity;
            return _entities.TryGetValue(schemaGuid, out entity) ? entity.Clone() : null;
        }

        public void RestoreSnapshot(Guid schemaGuid, ExtensibleStorage.Entity entity)
        {
            if (entity == null)
            {
                _entities.Remove(schemaGuid);
            }
            else
            {
                _entities[schemaGuid] = entity.Clone();
            }
        }

        internal IDictionary<Guid, ExtensibleStorage.Entity> CaptureState()
        {
            IDictionary<Guid, ExtensibleStorage.Entity> copy =
                new Dictionary<Guid, ExtensibleStorage.Entity>();
            foreach (KeyValuePair<Guid, ExtensibleStorage.Entity> item in _entities)
            {
                copy[item.Key] = item.Value.Clone();
            }

            return copy;
        }

        internal void RestoreState(IDictionary<Guid, ExtensibleStorage.Entity> state)
        {
            _entities.Clear();
            if (state == null)
            {
                return;
            }

            foreach (KeyValuePair<Guid, ExtensibleStorage.Entity> item in state)
            {
                _entities[item.Key] = item.Value.Clone();
            }
        }

        internal void RestoreWriteCount(int count)
        {
            WriteCount = count;
        }
    }

    public enum ChangePriority
    {
        Annotations
    }

    public sealed class AddInId
    {
        private readonly Guid _guid;

        public AddInId(Guid guid)
        {
            _guid = guid;
        }

        public Guid GetGUID()
        {
            return _guid;
        }
    }

    public sealed class UpdaterId
    {
        private readonly AddInId _addInId;
        private readonly Guid _guid;

        public UpdaterId(AddInId addInId, Guid guid)
        {
            _addInId = addInId;
            _guid = guid;
        }

        public AddInId GetAddInId()
        {
            return _addInId;
        }

        public Guid GetGUID()
        {
            return _guid;
        }
    }

    public interface IUpdater
    {
        void Execute(UpdaterData data);

        string GetAdditionalInformation();

        ChangePriority GetChangePriority();

        UpdaterId GetUpdaterId();

        string GetUpdaterName();
    }

    public sealed class UpdaterData
    {
        private readonly Document _document;
        private readonly ICollection<ElementId> _modifiedElementIds;

        public UpdaterData(Document document, ICollection<ElementId> modifiedElementIds)
        {
            _document = document;
            _modifiedElementIds = modifiedElementIds ?? new List<ElementId>();
        }

        public Document GetDocument()
        {
            return _document;
        }

        public int ModifiedReads;
        public ICollection<ElementId> GetModifiedElementIds()
        {
            ModifiedReads++;
            return _modifiedElementIds;
        }
    }

    public enum StorageType
    {
        None,
        Integer,
        Double,
        String,
        ElementId
    }

    public enum ElementTypeGroup
    {
        TextNoteType
    }

    public sealed class XYZ
    {
        public static readonly XYZ Zero = new XYZ(0, 0, 0);
        public XYZ(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double X { get; private set; }

        public double Y { get; private set; }

        public double Z { get; private set; }
    }

    public class Location
    {
    }

    public sealed class LocationPoint : Location
    {
        public XYZ Point { get; set; }
    }

    /// <summary>
    /// Every member that stands for a native read or write records an access
    /// through the owning Document, so a wrapper touched after a fatal
    /// regeneration failure is counted exactly like the Document itself.
    /// </summary>
    public class Element
    {
        private readonly Document _document;
        private readonly ElementId _id;
        private readonly IDictionary<string, Parameter> _parameters =
            new Dictionary<string, Parameter>(StringComparer.Ordinal);
        private ElementId _typeId = ElementId.InvalidElementId;
        private Location _location;
        private string _name = String.Empty;

        public Document Document { get { return _document; } }

        protected Element(Document document, int id)
        {
            _document = document;
            _id = new ElementId(id);
            UniqueId = "uid-" + id;
        }

        public ElementId Id
        {
            get { return Read("Element.Id", _id); }
        }
        private string _uniqueId;
        public string UniqueId
        {
            get { return Read("Element.UniqueId", _uniqueId); }
            set { _uniqueId = value; }
        }
        public ElementId OwnerViewId { get; set; }
        public bool DeleteEntity(ExtensibleStorage.Schema schema)
        {
            _document.WritesForTests++;
            return _entities.Remove(schema.GUID);
        }

        private readonly IDictionary<Guid, ExtensibleStorage.Entity> _entities =
            new Dictionary<Guid, ExtensibleStorage.Entity>();
        public virtual ExtensibleStorage.Entity GetEntity(ExtensibleStorage.Schema schema)
        {
            NativeAccess("Element.GetEntity");
            ExtensibleStorage.Entity entity;
            return schema != null && _entities.TryGetValue(schema.GUID, out entity)
                ? entity.Clone()
                : new ExtensibleStorage.Entity(schema);
        }

        public virtual void SetEntity(ExtensibleStorage.Entity entity)
        {
            NativeAccess("Element.SetEntity");
            if (entity == null || entity.Schema == null)
            {
                throw new ArgumentException("A valid entity is required.");
            }

            _document.WritesForTests++;
            _entities[entity.Schema.GUID] = entity.Clone();
        }

        public string Name
        {
            get { return Read("Element.Name", _name); }
            set { _name = value; }
        }

        public Location Location
        {
            get { return Read("Element.Location", _location); }
        }

        public ElementId GetTypeId()
        {
            return Read("Element.GetTypeId", _typeId);
        }

        public Parameter LookupParameter(string name)
        {
            NativeAccess("Element.LookupParameter");
            Parameter parameter;
            return name != null && _parameters.TryGetValue(name, out parameter) ? parameter : null;
        }

        // Test fixtures identify and fill an element without being counted as
        // a native read of it.
        internal ElementId IdForTests
        {
            get { return _id; }
        }

        internal void SetNameForTests(string name)
        {
            _name = name;
        }

        internal void SetTypeIdForTests(ElementId typeId)
        {
            _typeId = typeId;
        }

        internal void SetLocationForTests(Location location)
        {
            _location = location;
        }

        internal void SetParameterForTests(string name, Parameter parameter)
        {
            _parameters[name] = parameter;
        }

        internal void NativeAccess(string member)
        {
            if (_document == null) Document.RecordAccessToAnyPoisonedDocumentForTests(member);
            else _document.RecordNativeAccess(member);
        }

        protected T Read<T>(string member, T value)
        {
            NativeAccess(member);
            return value;
        }
    }

    public sealed class ViewDrafting : View
    {
        public static ViewDrafting Create(Document document, ElementId type) { return new ViewDrafting(document, 9101, 1); }
        public ViewDrafting(Document document, int id, int scale) : base(document, id, scale) { }
    }

    public sealed class Outline
    {
        public XYZ MinimumPoint = new XYZ(0, 0, 0);
        public XYZ MaximumPoint = new XYZ(2, 2, 0);
    }

    public sealed class BoundingBoxXYZ
    {
        public XYZ Min { get; set; }
        public XYZ Max { get; set; }
    }

    public sealed class Transform
    {
        public XYZ BasisX = new XYZ(1, 0, 0);
        public XYZ BasisY = new XYZ(0, 1, 0);
    }

    public enum BuiltInParameter
    {
        TEXT_FONT, TEXT_SIZE, TEXT_WIDTH_SCALE, TEXT_STYLE_BOLD, TEXT_STYLE_ITALIC,
        TEXT_STYLE_UNDERLINE, TEXT_TAB_SIZE, TEXT_DIST_TO_LINE, TEXT_BOX_VISIBILITY
    }

    public sealed class Parameter
    {
        public Parameter Definition { get { return this; } }
        public object GetDataType() { return SpecTypeId.Length; }
        public bool Set(string value) { StringForTests = value; return true; }
        private readonly Element _owner;
        private readonly StorageType _storageType;
        private double _value;
        private int _setCount;

        public Parameter(Element owner, StorageType storageType, double value)
        {
            _owner = owner;
            _storageType = storageType;
            _value = value;
            HasValue = true;
            SetReturnsTrueForTests = true;
        }

        public ElementId Id { get; set; }
        public bool HasValue { get; set; }
        public int AsInteger() { return (int)_value; }
        public string StringForTests { get; set; }
        public string AsString() { return StringForTests; }
        public ElementId AsElementId() { return new ElementId((int)_value); }

        public bool IsReadOnlyForTests { get; set; }

        public bool SetReturnsTrueForTests { get; set; }

        public double? ReadBackOverrideAfterSetForTests { get; set; }

        public int SetCountForTests { get; private set; }

        public bool IsReadOnly
        {
            get
            {
                _owner.NativeAccess("Parameter.IsReadOnly");
                return IsReadOnlyForTests;
            }
        }

        public StorageType StorageType
        {
            get
            {
                _owner.NativeAccess("Parameter.StorageType");
                return _storageType;
            }
        }

        public double AsDouble()
        {
            _owner.NativeAccess("Parameter.AsDouble");
            return _setCount > 0 && ReadBackOverrideAfterSetForTests.HasValue
                ? ReadBackOverrideAfterSetForTests.Value
                : _value;
        }

        public bool Set(double value)
        {
            _owner.NativeAccess("Parameter.Set");
            SetCountForTests++;
            if (!SetReturnsTrueForTests)
            {
                return false;
            }

            _value = value;
            _setCount++;
            return true;
        }

        public void SetValueForTests(double value)
        {
            _value = value;
        }

        public double ValueForTests
        {
            get { return _value; }
        }
    }

    public sealed class Family : Element
    {
        public Family(Document document, int id)
            : base(document, id)
        {
        }
    }

    public sealed class FamilySymbol : Element
    {
        private readonly Family _family;

        public bool IsActive { get; private set; }
        public void Activate() { IsActive = true; }
        public FamilySymbol(Document document, int id, Family family)
            : base(document, id)
        {
            _family = family;
        }

        public Family Family
        {
            get { return Read("FamilySymbol.Family", _family); }
        }
    }

    public sealed class FamilyInstance : Element
    {
        private FamilySymbol _symbol;

        public FamilyInstance(Document document, int id)
            : base(document, id)
        {
        }

        public FamilySymbol Symbol
        {
            get { return Read("FamilyInstance.Symbol", _symbol); }
        }

        internal void SetSymbolForTests(FamilySymbol symbol)
        {
            _symbol = symbol;
        }

        public Transform GetTransform() { return new Transform(); }
        public bool Mirrored { get; set; }
    }

    public class View : Element
    {
        private int _scale;

        public View(Document document, int id, int scale)
            : base(document, id)
        {
            _scale = scale;
        }

        public int Scale
        {
            get { return Read("View.Scale", _scale); }
            set { _scale = value; }
        }
    }

    public sealed class ViewSheet : View
    {
        private readonly string _sheetNumber;

        public ViewSheet(Document document, int id, string sheetNumber)
            : base(document, id, 1)
        {
            _sheetNumber = sheetNumber;
        }

        public string SheetNumber
        {
            get { return Read("ViewSheet.SheetNumber", _sheetNumber); }
        }
    }

    // Present so the real LinkLifecycleService compiles: it only asks which
    // sheet a viewport is on.
    public sealed class Viewport : Element
    {
        public static bool CanAddViewToSheet(Document document, ElementId sheet, ElementId view) { return true; }
        public static Viewport Create(Document document, ElementId sheet, ElementId view, XYZ point)
        {
            return new Viewport(document, 9103, sheet) { ViewId = view };
        }
        public void SetBoxCenter(XYZ center) { }
        public ElementId ViewId { get; set; }
        public Outline GetBoxOutline() { return new Outline(); }
        public XYZ GetBoxCenter() { return new XYZ(1, 1, 0); }
        private readonly ElementId _sheetId;

        public Viewport(Document document, int id, ElementId sheetId)
            : base(document, id)
        {
            _sheetId = sheetId;
        }

        public ElementId SheetId
        {
            get { return Read("Viewport.SheetId", _sheetId); }
        }
    }

    // Compile-only: the signature of IExternalCommand.Execute names it.
    public sealed class ElementSet
    {
    }

    public sealed class TextNoteType : Element
    {
        public IEnumerable<Parameter> Parameters { get { return _builtIns.Values; } }
        public TextNoteType Duplicate(string name) { throw new NotSupportedException(); }
        private readonly Dictionary<BuiltInParameter, Parameter> _builtIns = new Dictionary<BuiltInParameter, Parameter>();

        public void SetForTests(BuiltInParameter key, Parameter value)
        {
            value.Id = new ElementId((int)key);
            _builtIns[key] = value;
        }

        public Parameter get_Parameter(BuiltInParameter key)
        {
            Parameter value;
            return _builtIns.TryGetValue(key, out value) ? value : null;
        }

        public TextNoteType(Document document, int id)
            : base(document, id)
        {
        }
    }

    public sealed class TextNote : Element
    {
        private double _width;
        private XYZ _coord;
        private string _text = String.Empty;
        public double Height { get; set; }

        public TextNote(Document document, int id)
            : base(document, id)
        {
        }

        public double Width
        {
            get { return Read("TextNote.Width", _width); }
            set
            {
                NativeAccess("TextNote.Width");
                _width = value;
            }
        }

        public XYZ Coord
        {
            get { return Read("TextNote.Coord", _coord); }
            set
            {
                NativeAccess("TextNote.Coord");
                _coord = value;
            }
        }

        public string Text
        {
            get { return Read("TextNote.Text", _text); }
            set
            {
                NativeAccess("TextNote.Text");
                _text = value;
            }
        }

        public static double GetMinimumAllowedWidth(Document document, ElementId typeId)
        {
            document.RecordNativeAccess("TextNote.GetMinimumAllowedWidth");
            return 0.0;
        }

        public static double GetMaximumAllowedWidth(Document document, ElementId typeId)
        {
            document.RecordNativeAccess("TextNote.GetMaximumAllowedWidth");
            return Double.MaxValue;
        }
    }
}

namespace Autodesk.Revit.ApplicationServices
{
    public static class Application
    {
        private static readonly Autodesk.Revit.DB.FailureDefinitionRegistry FailureRegistry =
            new Autodesk.Revit.DB.FailureDefinitionRegistry();

        public static Autodesk.Revit.DB.FailureDefinitionRegistry GetFailureDefinitionRegistry()
        {
            return FailureRegistry;
        }
    }
}

namespace Autodesk.Revit.Attributes
{
    public enum TransactionMode
    {
        Manual
    }

    // Compile-only: the real command classes carry this attribute.
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class TransactionAttribute : Attribute
    {
        public TransactionAttribute(TransactionMode mode)
        {
            Mode = mode;
        }

        public TransactionMode Mode { get; private set; }
    }
}

namespace Autodesk.Revit.UI
{
    public enum TaskDialogResult
    {
        None,
        Ok
    }

    public enum Result
    {
        Succeeded,
        Failed,
        Cancelled
    }

    // The next four types exist only so the real command classes in
    // RefreshCommands.cs compile.  No case runs a command; the cases
    // call the service and the result mapping that those classes share.
    public interface IExternalCommand
    {
        Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements);
    }

    public sealed class ExternalCommandData
    {
        public UIApplication Application { get; set; }
    }

    public sealed class UIApplication
    {
        public UIDocument ActiveUIDocument { get; set; }
    }

    public sealed class UIDocument
    {
        public Autodesk.Revit.DB.View ActiveView { get; set; }
        public UIDocument Selection { get { return this; } }
        public Autodesk.Revit.DB.XYZ PickPoint(string prompt) { return new Autodesk.Revit.DB.XYZ(0, 2, 0); }
        public Autodesk.Revit.DB.Document Document { get; set; }
    }

    /// <summary>
    /// Counts Show calls instead of displaying anything, so a test can assert
    /// that no dialog was raised.  The last text is kept so a test can read
    /// what the user would have been told.
    /// </summary>
    public sealed class TaskDialog
    {
        public static int ShowCountForTests { get; private set; }

        public static readonly IList<TaskDialogRecord> ShownDialogsForTests =
            new List<TaskDialogRecord>();

        public static string LastMainInstructionForTests { get; private set; }

        public static string LastMainContentForTests { get; private set; }

        public static string LastExpandedContentForTests { get; private set; }

        public static void ResetShowCountForTests()
        {
            ShowCountForTests = 0;
            LastMainInstructionForTests = null;
            LastMainContentForTests = null;
            LastExpandedContentForTests = null;
        }

        public TaskDialog(string title)
        {
            Title = title;
        }

        public string Title { get; private set; }

        public string MainInstruction { get; set; }

        public string MainContent { get; set; }

        public string ExpandedContent { get; set; }

        public bool TitleAutoPrefix { get; set; }

        public TaskDialogResult Show()
        {
            ShowCountForTests++;
            LastMainInstructionForTests = MainInstruction;
            LastMainContentForTests = MainContent;
            LastExpandedContentForTests = ExpandedContent;
            ShownDialogsForTests.Add(new TaskDialogRecord(
                Title,
                MainInstruction,
                MainContent,
                ExpandedContent));
            return TaskDialogResult.Ok;
        }
    }

    public sealed class TaskDialogRecord
    {
        public TaskDialogRecord(
            string title,
            string mainInstruction,
            string mainContent,
            string expandedContent)
        {
            Title = title;
            MainInstruction = mainInstruction;
            MainContent = mainContent;
            ExpandedContent = expandedContent;
        }

        public string Title { get; private set; }

        public string MainInstruction { get; private set; }

        public string MainContent { get; private set; }

        public string ExpandedContent { get; private set; }
    }
}

namespace Autodesk.Revit.Exceptions
{
    public sealed class OperationCanceledException : Exception { }

    public class InvalidOperationException : System.InvalidOperationException
    {
        public InvalidOperationException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// Stands for the Revit API's fatal regeneration failure.  Only a typed
    /// catch can tell it apart from an ordinary failure, which is exactly what
    /// the updater's handling depends on.
    /// </summary>
    public class RegenerationFailedException : Exception
    {
        public RegenerationFailedException(string message)
            : base(message)
        {
        }
    }
}

namespace Autodesk.Revit.DB.ExtensibleStorage
{
    public enum AccessLevel
    {
        Public, Vendor
    }

    public enum ContainerType
    {
        Simple,
        Array
    }

    public sealed class Field
    {
        internal Field(string name, Type valueType, ContainerType containerType)
        {
            Name = name;
            ValueType = valueType;
            ContainerType = containerType;
        }

        public string Name { get; private set; }
        public string FieldName { get { return Name; } }

        public Type ValueType { get; private set; }

        public ContainerType ContainerType { get; private set; }

        public Field SetSpec(object spec)
        {
            return this;
        }
    }

    public sealed class Schema
    {
        private static readonly IDictionary<Guid, Schema> Registry =
            new Dictionary<Guid, Schema>();
        private readonly IList<Field> _fields;

        internal Schema(Guid guid, string schemaName, IList<Field> fields)
        {
            GUID = guid;
            SchemaName = schemaName;
            _fields = new List<Field>(fields);
        }

        public Guid GUID { get; private set; }

        public string SchemaName { get; private set; }
        public AccessLevel ReadAccessLevel { get; internal set; }
        public AccessLevel WriteAccessLevel { get; internal set; }
        public bool ReadAccessGranted() { return ReadAccessLevel == AccessLevel.Public; }
        public bool WriteAccessGranted() { return WriteAccessLevel == AccessLevel.Public; }

        public IList<Field> ListFields()
        {
            return new List<Field>(_fields);
        }

        public Field GetField(string name)
        {
            foreach (Field field in _fields)
            {
                if (String.Equals(field.Name, name, StringComparison.Ordinal))
                {
                    return field;
                }
            }

            return null;
        }

        public static Schema Lookup(Guid guid)
        {
            Schema schema;
            return Registry.TryGetValue(guid, out schema) ? schema : null;
        }

        public static void RegisterForTests(Schema schema)
        {
            if (schema == null)
            {
                throw new ArgumentNullException("schema");
            }

            Registry[schema.GUID] = schema;
        }

        public static void ResetForTests()
        {
            Registry.Clear();
        }

        internal static void Register(Schema schema)
        {
            RegisterForTests(schema);
        }
    }

    public sealed class SchemaBuilder
    {
        private readonly Guid _guid;
        private string _name;
        private readonly IList<Field> _fields = new List<Field>();
        private AccessLevel _read;
        private AccessLevel _write;

        public SchemaBuilder(Guid guid)
        {
            _guid = guid;
        }

        public void SetSchemaName(string name)
        {
            _name = name;
        }

        public void SetReadAccessLevel(AccessLevel level)
        {
            _read = level;
        }

        public void SetWriteAccessLevel(AccessLevel level)
        {
            _write = level;
        }

        public void SetDocumentation(string documentation)
        {
        }

        public Field AddSimpleField(string name, Type valueType)
        {
            Field field = new Field(name, valueType, ContainerType.Simple);
            _fields.Add(field);
            return field;
        }

        public Field AddArrayField(string name, Type valueType)
        {
            Field field = new Field(name, valueType, ContainerType.Array);
            _fields.Add(field);
            return field;
        }

        public Schema Finish()
        {
            Schema schema = new Schema(_guid, _name, _fields);
            schema.ReadAccessLevel = _read;
            schema.WriteAccessLevel = _write;
            Schema.Register(schema);
            return schema;
        }
    }

    public sealed class Entity
    {
        private readonly IDictionary<string, object> _values =
            new Dictionary<string, object>(StringComparer.Ordinal);

        public Entity(Schema schema)
        {
            Schema = schema;
        }

        public Schema Schema { get; private set; }

        public bool IsValid()
        {
            return Schema != null && _values.Count > 0;
        }

        public void Set<T>(Field field, T value)
        {
            if (field == null)
            {
                throw new ArgumentNullException("field");
            }

            _values[field.Name] = CloneValue(value);
        }

        public void Set<T>(Field field, T value, object unit)
        {
            Set(field, value);
        }

        public T Get<T>(Field field)
        {
            if (field == null)
            {
                throw new ArgumentNullException("field");
            }

            object value;
            if (!_values.TryGetValue(field.Name, out value))
            {
                throw new InvalidOperationException("Synthetic entity field is absent: " + field.Name);
            }

            return (T)CloneValue(value);
        }

        public T Get<T>(Field field, object unit)
        {
            return Get<T>(field);
        }

        public Entity Clone()
        {
            Entity clone = new Entity(Schema);
            foreach (KeyValuePair<string, object> item in _values)
            {
                clone._values[item.Key] = CloneValue(item.Value);
            }

            return clone;
        }

        private static object CloneValue(object value)
        {
            IList<Autodesk.Revit.DB.ElementId> ids = value as IList<Autodesk.Revit.DB.ElementId>;
            if (ids != null) return new List<Autodesk.Revit.DB.ElementId>(ids);
            IList<string> strings = value as IList<string>;
            return strings == null ? value : new List<string>(strings);
        }
    }
}

namespace Autodesk.Revit.DB.Events
{
    public enum RevitAPIEventStatus
    {
        Succeeded,
        Cancelled,
        Failed
    }

    public sealed class DocumentChangedEventArgs
    {
        private readonly Autodesk.Revit.DB.Document _document;
        private readonly ICollection<Autodesk.Revit.DB.ElementId> _modified;

        public DocumentChangedEventArgs(
            Autodesk.Revit.DB.Document document,
            Autodesk.Revit.DB.UndoOperation operation,
            ICollection<Autodesk.Revit.DB.ElementId> modified)
        {
            _document = document;
            Operation = operation;
            _modified = modified ?? new List<Autodesk.Revit.DB.ElementId>();
        }

        public Autodesk.Revit.DB.UndoOperation Operation { get; private set; }

        public Autodesk.Revit.DB.Document GetDocument()
        {
            return _document;
        }

        public ICollection<Autodesk.Revit.DB.ElementId> GetModifiedElementIds()
        {
            return _modified;
        }
    }
}
