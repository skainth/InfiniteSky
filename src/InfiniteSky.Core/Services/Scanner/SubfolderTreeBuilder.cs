using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Scanner;

/// <summary>
/// Pure helper that converts discovered subfolder paths and track counts into a
/// sorted hierarchical tree for the native Breadcrumb Drill-Down pickers on
/// Windows (WinUI 3 Flyout) and Android (Material 3 BottomSheetDialog).
/// </summary>
public static class SubfolderTreeBuilder
{
    public static SubfolderTreeNode Build(
        SubfolderDiscoveryResult discovery,
        IReadOnlyCollection<SourceFolderConfig> configuredSources,
        string? activeSourceFolderFilter = null)
    {
        var pathComparer = GetPathComparer();
        var root = new SubfolderTreeNode
        {
            Name = "All",
            FullPath = null,
            RelativePath = string.Empty,
            DirectTrackCount = 0,
            TotalTrackCount = discovery.TotalTrackCount
        };

        if (discovery.Subfolders.Count == 0)
            return root;

        var normalizedActiveFilter = !string.IsNullOrWhiteSpace(activeSourceFolderFilter)
            ? TrimTrailingSeparators(activeSourceFolderFilter)
            : null;

        // Determine distinct owning source roots for discovered subfolders
        var distinctRoots = new List<string>();
        var seenRoots = new HashSet<string>(pathComparer);
        foreach (var sub in discovery.Subfolders)
        {
            var owner = normalizedActiveFilter ?? ResolveOwningRoot(sub.FolderPath, sub.SourceFolderPath, configuredSources);
            if (!string.IsNullOrWhiteSpace(owner))
            {
                var trimmed = TrimTrailingSeparators(owner);
                if (seenRoots.Add(trimmed))
                    distinctRoots.Add(trimmed);
            }
        }

        bool useMultiRootNodes = normalizedActiveFilter == null && distinctRoots.Count > 1;
        var rootDisplayLabels = useMultiRootNodes
            ? BuildDisambiguatedRootLabels(distinctRoots)
            : new Dictionary<string, string>(pathComparer);

        foreach (var sub in discovery.Subfolders)
        {
            var trimmedFolder = TrimTrailingSeparators(sub.FolderPath);
            var owner = normalizedActiveFilter ?? ResolveOwningRoot(trimmedFolder, sub.SourceFolderPath, configuredSources);
            var trimmedOwner = !string.IsNullOrWhiteSpace(owner) ? TrimTrailingSeparators(owner) : null;

            string? relative = null;
            if (!string.IsNullOrWhiteSpace(trimmedOwner))
            {
                relative = GetRelativePathUnderRoot(trimmedFolder, trimmedOwner);
            }

            if (string.IsNullOrWhiteSpace(relative))
            {
                var fallbackLeaf = Path.GetFileName(trimmedFolder);
                relative = string.IsNullOrWhiteSpace(fallbackLeaf) ? trimmedFolder : fallbackLeaf;
            }

            var segments = relative
                .Replace('\\', '/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 0)
                continue;

            SubfolderTreeNode cursor = root;
            string currentFullPath;
            string currentRelPath;

            if (useMultiRootNodes && !string.IsNullOrWhiteSpace(trimmedOwner))
            {
                var rootLabel = rootDisplayLabels.TryGetValue(trimmedOwner, out var lbl)
                    ? lbl
                    : GetLeafOrSelf(trimmedOwner);

                cursor = GetOrCreateChild(root, rootLabel, trimmedOwner, rootLabel);
                currentFullPath = trimmedOwner;
                currentRelPath = rootLabel;
            }
            else if (!string.IsNullOrWhiteSpace(trimmedOwner))
            {
                currentFullPath = trimmedOwner;
                currentRelPath = string.Empty;
            }
            else
            {
                currentFullPath = string.Empty;
                currentRelPath = string.Empty;
            }

            for (int i = 0; i < segments.Length; i++)
            {
                var seg = segments[i];
                bool isLast = i == segments.Length - 1;

                if (isLast)
                {
                    currentFullPath = trimmedFolder;
                }
                else if (!string.IsNullOrEmpty(currentFullPath))
                {
                    currentFullPath = Path.Combine(currentFullPath, seg);
                }
                else
                {
                    currentFullPath = seg;
                }

                currentRelPath = string.IsNullOrEmpty(currentRelPath)
                    ? seg
                    : $"{currentRelPath} / {seg}";

                var child = GetOrCreateChild(cursor, seg, currentFullPath, currentRelPath);
                if (isLast)
                {
                    child.DirectTrackCount += sub.DirectTrackCount;
                }
                cursor = child;
            }
        }

        SortAndAggregate(root, isRoot: true, inheritedRootGroupIndex: 0);
        // Ensure root keeps total tracks including files sitting directly inside the source root itself.
        var childrenSum = root.Children.Sum(c => c.TotalTrackCount);
        root.TotalTrackCount = Math.Max(discovery.TotalTrackCount, childrenSum);
        return root;
    }

    public static int CountFoldersWithTracks(SubfolderTreeNode root)
    {
        int count = 0;
        foreach (var child in root.Children)
        {
            count += CountFoldersWithTracksRecursive(child);
        }
        return count;
    }

    private static int CountFoldersWithTracksRecursive(SubfolderTreeNode node)
    {
        int count = node.DirectTrackCount > 0 ? 1 : 0;
        foreach (var child in node.Children)
        {
            count += CountFoldersWithTracksRecursive(child);
        }
        return count;
    }

    public static SubfolderTreeNode? FindNodeByPath(SubfolderTreeNode root, string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return root;

        var target = TrimTrailingSeparators(fullPath);
        var comparison = GetPathComparison();
        return FindNodeRecursive(root, target, comparison);
    }

    private static SubfolderTreeNode? FindNodeRecursive(SubfolderTreeNode node, string target, StringComparison comparison)
    {
        if (!string.IsNullOrWhiteSpace(node.FullPath) &&
            string.Equals(TrimTrailingSeparators(node.FullPath), target, comparison))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var found = FindNodeRecursive(child, target, comparison);
            if (found != null)
                return found;
        }

        return null;
    }

    public static List<SubfolderTreeNode> GetBreadcrumbTrail(SubfolderTreeNode root, string? currentFolderPath)
    {
        var trail = new List<SubfolderTreeNode>();
        if (string.IsNullOrWhiteSpace(currentFolderPath))
        {
            trail.Add(root);
            return trail;
        }

        var target = TrimTrailingSeparators(currentFolderPath);
        var comparison = GetPathComparison();
        if (BuildTrailRecursive(root, target, comparison, trail))
            return trail;

        trail.Clear();
        trail.Add(root);
        return trail;
    }

    private static bool BuildTrailRecursive(
        SubfolderTreeNode node,
        string target,
        StringComparison comparison,
        List<SubfolderTreeNode> trail)
    {
        trail.Add(node);

        if (!string.IsNullOrWhiteSpace(node.FullPath) &&
            string.Equals(TrimTrailingSeparators(node.FullPath), target, comparison))
        {
            return true;
        }

        foreach (var child in node.Children)
        {
            if (BuildTrailRecursive(child, target, comparison, trail))
                return true;
        }

        trail.RemoveAt(trail.Count - 1);
        return false;
    }

    /// <summary>
    /// Computes the ideal breadcrumb level when reopening the picker:
    /// - null/empty/unmatched -> root (null)
    /// - selected node is a parent with children -> open at that node so "All in <Folder>" and children are visible
    /// - selected node is a leaf -> open at its parent so sibling folders are 1 tap away
    /// </summary>
    public static string? ComputeInitialCrumbPath(SubfolderTreeNode root, string? selectedFolderPath)
    {
        if (string.IsNullOrWhiteSpace(selectedFolderPath))
            return null;

        var trail = GetBreadcrumbTrail(root, selectedFolderPath);
        if (trail.Count <= 1)
            return null;

        var selectedNode = trail[^1];
        if (selectedNode.HasChildren)
            return selectedNode.FullPath;

        var parent = trail[^2];
        return parent.FullPath;
    }

    public static List<SubfolderFlatSearchItem> SearchFlat(SubfolderTreeNode root, string? query)
    {
        var rawQuery = query?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(rawQuery))
            return new List<SubfolderFlatSearchItem>();

        var foldedNeedle = LibraryScannerService.FoldDiacritics(rawQuery.Replace('\\', '/'));
        var alphaNumNeedle = LibraryScannerService.FoldAlphaNumeric(foldedNeedle);

        var matches = new List<(SubfolderFlatSearchItem Item, int Rank)>();
        SearchRecursive(root, foldedNeedle, alphaNumNeedle, matches);

        return matches
            .OrderBy(m => m.Rank)
            .ThenBy(m => m.Item.LeafName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Item.ParentRelativePath, StringComparer.OrdinalIgnoreCase)
            .Select(m => m.Item)
            .ToList();
    }

    private static void SearchRecursive(
        SubfolderTreeNode node,
        string foldedNeedle,
        string alphaNumNeedle,
        List<(SubfolderFlatSearchItem Item, int Rank)> results)
    {
        foreach (var child in node.Children)
        {
            if (!string.IsNullOrWhiteSpace(child.FullPath))
            {
                var foldedName = LibraryScannerService.FoldDiacritics(child.Name);
                var foldedRel = LibraryScannerService.FoldDiacritics(child.RelativePath.Replace('\\', '/'));

                int rank = -1;
                if (foldedName.StartsWith(foldedNeedle, StringComparison.Ordinal))
                {
                    rank = 0;
                }
                else if (foldedName.Contains(foldedNeedle, StringComparison.Ordinal))
                {
                    rank = 1;
                }
                else if (alphaNumNeedle.Length >= 2 &&
                         LibraryScannerService.FoldAlphaNumeric(foldedName).Contains(alphaNumNeedle, StringComparison.Ordinal))
                {
                    rank = 2;
                }
                else if (foldedRel.Contains(foldedNeedle, StringComparison.Ordinal))
                {
                    rank = 3;
                }
                else if (alphaNumNeedle.Length >= 2 &&
                         LibraryScannerService.FoldAlphaNumeric(foldedRel).Contains(alphaNumNeedle, StringComparison.Ordinal))
                {
                    rank = 4;
                }

                // Include matching leaf folders, folders with direct tracks, and direct name matches on parent folders.
                bool include = rank >= 0 && (!child.HasChildren || child.DirectTrackCount > 0 || rank <= 2);
                if (include)
                {
                    results.Add((new SubfolderFlatSearchItem
                    {
                        LeafName = child.Name,
                        ParentRelativePath = GetParentRelativeDisplay(child.RelativePath),
                        FullPath = child.FullPath,
                        TrackCount = child.TotalTrackCount,
                        RootGroupIndex = child.RootGroupIndex,
                        IsParentFolder = child.HasChildren
                    }, rank));
                }
            }

            SearchRecursive(child, foldedNeedle, alphaNumNeedle, results);
        }
    }

    private static string GetParentRelativeDisplay(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return string.Empty;

        var idx = relativePath.LastIndexOf(" / ", StringComparison.Ordinal);
        return idx > 0 ? relativePath[..idx] : string.Empty;
    }

    private static SubfolderTreeNode GetOrCreateChild(
        SubfolderTreeNode parent,
        string name,
        string fullPath,
        string relativePath)
    {
        var comparison = GetPathComparison();
        var existing = parent.Children.FirstOrDefault(c =>
            string.Equals(c.Name, name, comparison) &&
            string.Equals(c.FullPath, fullPath, comparison));

        if (existing != null)
            return existing;

        var node = new SubfolderTreeNode
        {
            Name = name,
            FullPath = fullPath,
            RelativePath = relativePath
        };
        parent.Children.Add(node);
        return node;
    }

    private static int SortAndAggregate(SubfolderTreeNode node, bool isRoot, int inheritedRootGroupIndex)
    {
        node.Children.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        int total = node.DirectTrackCount;
        for (int i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            int groupIdx = isRoot ? i : inheritedRootGroupIndex;
            child.RootGroupIndex = groupIdx;
            total += SortAndAggregate(child, isRoot: false, groupIdx);
        }

        if (!isRoot)
            node.TotalTrackCount = total;

        return total;
    }

    private static string? ResolveOwningRoot(
        string folderPath,
        string? recordedSourceRoot,
        IReadOnlyCollection<SourceFolderConfig> configuredSources)
    {
        var comparison = GetPathComparison();
        var trimmedFolder = TrimTrailingSeparators(folderPath);

        string? best = null;
        foreach (var sf in configuredSources)
        {
            if (string.IsNullOrWhiteSpace(sf.Path))
                continue;

            var root = TrimTrailingSeparators(sf.Path);
            if (IsPathUnderRoot(trimmedFolder, root, comparison))
            {
                if (best == null || root.Length > best.Length)
                    best = root;
            }
        }

        if (best != null)
            return best;

        if (!string.IsNullOrWhiteSpace(recordedSourceRoot))
            return TrimTrailingSeparators(recordedSourceRoot);

        return null;
    }

    private static Dictionary<string, string> BuildDisambiguatedRootLabels(List<string> roots)
    {
        var comparer = GetPathComparer();
        var map = new Dictionary<string, string>(comparer);
        var leafGroups = roots
            .GroupBy(GetLeafOrSelf, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            var leaf = GetLeafOrSelf(root);
            if (leafGroups.Contains(leaf))
            {
                var parent = Path.GetDirectoryName(root);
                var parentLeaf = !string.IsNullOrWhiteSpace(parent)
                    ? GetLeafOrSelf(TrimTrailingSeparators(parent))
                    : string.Empty;
                map[root] = !string.IsNullOrWhiteSpace(parentLeaf)
                    ? $"{leaf} ({parentLeaf})"
                    : root;
            }
            else
            {
                map[root] = leaf;
            }
        }

        return map;
    }

    private static string? GetRelativePathUnderRoot(string folderPath, string rootPath)
    {
        var comparison = GetPathComparison();
        var trimmedRoot = TrimTrailingSeparators(rootPath);
        var trimmedFolder = TrimTrailingSeparators(folderPath);

        if (trimmedFolder.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, comparison) ||
            trimmedFolder.StartsWith(trimmedRoot + Path.AltDirectorySeparatorChar, comparison))
        {
            var rel = trimmedFolder[(trimmedRoot.Length + 1)..];
            return string.IsNullOrWhiteSpace(rel) ? null : rel;
        }

        return null;
    }

    private static bool IsPathUnderRoot(string trimmedFolder, string trimmedRoot, StringComparison comparison)
    {
        return string.Equals(trimmedFolder, trimmedRoot, comparison) ||
               trimmedFolder.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, comparison) ||
               trimmedFolder.StartsWith(trimmedRoot + Path.AltDirectorySeparatorChar, comparison);
    }

    private static string TrimTrailingSeparators(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // Preserve drive roots like "C:\" or "/"
        if (string.IsNullOrEmpty(trimmed))
            return path;
        if (trimmed.Length == 2 && trimmed[1] == ':')
            return trimmed + Path.DirectorySeparatorChar;
        return trimmed;
    }

    private static string GetLeafOrSelf(string trimmedPath)
    {
        var leaf = Path.GetFileName(trimmedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(leaf) ? trimmedPath : leaf;
    }

    private static bool IsCaseInsensitiveFileSystem()
        => OperatingSystem.IsWindows() || OperatingSystem.IsAndroid();

    private static StringComparer GetPathComparer()
        => IsCaseInsensitiveFileSystem() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static StringComparison GetPathComparison()
        => IsCaseInsensitiveFileSystem() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
