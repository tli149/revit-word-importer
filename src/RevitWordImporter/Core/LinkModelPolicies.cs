using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RevitWordImporter.Core
{
    public enum LinkSelectionKind
    {
        None = 0,
        Automatic = 1,
        Required = 2
    }

    public static class LinkModelPolicies
    {
        public static IList<T> MergeDistinct<T>(IEnumerable<T> oldValues, IEnumerable<T> newValues, IEqualityComparer<T> comparer)
        {
            return (oldValues ?? Enumerable.Empty<T>()).Concat(newValues ?? Enumerable.Empty<T>())
                .Distinct(comparer ?? EqualityComparer<T>.Default).ToList();
        }

        public static IList<T> SelectUnique<T>(IEnumerable<T> candidates, IEqualityComparer<T> comparer)
        {
            IList<T> values = (candidates ?? Enumerable.Empty<T>()).Distinct(comparer ?? EqualityComparer<T>.Default).ToList();
            return values.Count == 1 ? values : new List<T>();
        }

        public static bool CanUseLegacyElementId(bool hasLinkIndex, bool hasManagedFrames, bool hasGeneratedText, bool validExpectedKind, bool candidateIsUnique)
        {
            return !hasLinkIndex && !hasManagedFrames && !hasGeneratedText && validExpectedKind && candidateIsUnique;
        }

        public static IList<string> ResolveIndexedFrameUids(IEnumerable<string> projectUids, IEnumerable<string> linkUids, ISet<string> liveUids, IDictionary<string, Guid> currentOwners, Guid linkGuid)
        {
            IEnumerable<string> candidates = MergeDistinct(projectUids, linkUids, StringComparer.Ordinal);
            return candidates.Where(uid => liveUids != null && liveUids.Contains(uid) && currentOwners != null &&
                currentOwners.ContainsKey(uid) && currentOwners[uid] == linkGuid).OrderBy(uid => uid, StringComparer.Ordinal).ToList();
        }

        public static bool HasDuplicateFrameIdentity(IEnumerable<Guid> identities)
        {
            IList<Guid> values = (identities ?? Enumerable.Empty<Guid>()).ToList();
            return values.Count != values.Distinct().Count();
        }

        public static bool HasExactlyOneCandidate(int candidateCount)
        {
            return candidateCount == 1;
        }

        public static bool CanReuseTextType(bool isWorkshared, bool hasForeignOrUnidentifiedText)
        {
            return !isWorkshared || !hasForeignOrUnidentifiedText;
        }

        public static IList<string> SortOrdinal(IEnumerable<string> values)
        {
            return (values ?? Enumerable.Empty<string>()).OrderBy(item => item, StringComparer.Ordinal).ToList();
        }

        public static bool LinkIndexMatches(IEnumerable<string> currentFrameUids, IEnumerable<string> savedFrameUids, string currentTextTypeUid, string savedTextTypeUid, string currentSheetUid, string savedSheetUid)
        {
            return (currentFrameUids ?? Enumerable.Empty<string>()).OrderBy(item => item, StringComparer.Ordinal)
                    .SequenceEqual((savedFrameUids ?? Enumerable.Empty<string>()).OrderBy(item => item, StringComparer.Ordinal), StringComparer.Ordinal) &&
                String.Equals(currentTextTypeUid ?? String.Empty, savedTextTypeUid ?? String.Empty, StringComparison.Ordinal) &&
                String.Equals(currentSheetUid ?? String.Empty, savedSheetUid ?? String.Empty, StringComparison.Ordinal);
        }

        public static string CanonicalSourcePath(string sourcePath)
        {
            if (String.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("A source path is required.", "sourcePath");
            }

            return Path.GetFullPath(sourcePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static string PathSheetKey(string sourcePath, long sheetId)
        {
            return CanonicalSourcePath(sourcePath).ToUpperInvariant() + "|" + sheetId;
        }

        public static LinkSelectionKind ClassifySelectionCount(int linkCount)
        {
            if (linkCount < 0)
            {
                throw new ArgumentOutOfRangeException("linkCount");
            }

            if (linkCount == 0)
            {
                return LinkSelectionKind.None;
            }

            return linkCount == 1 ? LinkSelectionKind.Automatic : LinkSelectionKind.Required;
        }

        public static int NextLinkLocalFlowOrder(IEnumerable<int> existingOrders)
        {
            if (existingOrders == null)
            {
                return 0;
            }

            IList<int> values = existingOrders.ToList();
            return values.Count == 0 ? 0 : values.Max() + 1;
        }

        public static string ComputeLayoutInputSha256(IEnumerable<string> canonicalParts)
        {
            string canonical = String.Join("|", canonicalParts ?? Enumerable.Empty<string>());
            using (SHA256 sha = SHA256.Create())
            {
                return String.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical)).Select(item => item.ToString("x2")));
            }
        }
    }
}
