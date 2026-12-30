using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Scanner;

public static class DestinationFolderGrouper
{
    private const string AndroidPrimaryStoragePrefix = "/storage/emulated/0";
    private const string AndroidPrimaryStorageDisplay = "Internal Storage";

    public static DestinationPickerRequest BuildRequest(
        string? currentTrackFolderPath,
        IEnumerable<DestinationFolderConfig> destinations,
        ISet<string>? smartMatchedIds,
        string? selectedDestinationId,
        bool isAndroid)
    {
        var ordered = destinations
            .Where(d => d != null && !string.IsNullOrWhiteSpace(d.LocalPath))
            .OrderBy(d => d.SortOrder)
            .ToList();

        var normalizedSelectedId = string.IsNullOrWhiteSpace(selectedDestinationId)
            ? null
            : selectedDestinationId.Trim();

        var matchedAnySelected = normalizedSelectedId != null && ordered.Any(d =>
            string.Equals(d.Id, normalizedSelectedId, StringComparison.OrdinalIgnoreCase));

        var effectiveSelectedId = matchedAnySelected
            ? ordered.First(d => string.Equals(d.Id, normalizedSelectedId, StringComparison.OrdinalIgnoreCase)).Id
            : DestinationPickerRequest.InPlaceId;

        var inPlaceFullPath = NormalizeDisplayPath(currentTrackFolderPath, isAndroid);
        var hasInPlacePath = !string.IsNullOrWhiteSpace(inPlaceFullPath);
        if (!hasInPlacePath)
        {
            inPlaceFullPath = "Current folder";
        }

        var inPlaceItem = new DestinationPickerItem
        {
            Id = DestinationPickerRequest.InPlaceId,
            Label = "In-place (current folder)",
            FullPath = inPlaceFullPath,
            ParentPath = inPlaceFullPath,
            DisplayParentPath = hasInPlacePath ? FormatDisplayPath(inPlaceFullPath, isAndroid) : inPlaceFullPath,
            LeafName = string.Empty,
            Subtitle = hasInPlacePath ? FormatDisplayPath(inPlaceFullPath, isAndroid) : "Current folder",
            IsSuggested = false,
            CanWrite = true,
            IsSelected = string.Equals(effectiveSelectedId, DestinationPickerRequest.InPlaceId, StringComparison.Ordinal),
            IsInPlace = true,
            IndexInGroup = 0
        };

        var groupOrder = new List<string>();
        var groupMap = new Dictionary<string, (string ParentDisplay, List<DestinationFolderConfig> Items)>(StringComparer.OrdinalIgnoreCase);

        foreach (var dest in ordered)
        {
            var (parentPath, _) = SplitParentAndLeaf(dest.LocalPath, isAndroid);
            if (!groupMap.TryGetValue(parentPath, out var bucket))
            {
                bucket = (FormatDisplayPath(parentPath, isAndroid), new List<DestinationFolderConfig>());
                groupMap[parentPath] = bucket;
                groupOrder.Add(parentPath);
            }

            bucket.Items.Add(dest);
        }

        var groups = new List<DestinationPickerGroup>(groupOrder.Count);
        foreach (var parentKey in groupOrder)
        {
            var (parentDisplay, rawItems) = groupMap[parentKey];
            var items = new List<DestinationPickerItem>(rawItems.Count);

            for (var i = 0; i < rawItems.Count; i++)
            {
                var dest = rawItems[i];
                var fullPath = NormalizeDisplayPath(dest.LocalPath, isAndroid);
                var (parentPath, leafName) = SplitParentAndLeaf(dest.LocalPath, isAndroid);
                var label = string.IsNullOrWhiteSpace(dest.Label) ? leafName : dest.Label.Trim();
                var isSuggested = smartMatchedIds != null && smartMatchedIds.Contains(dest.Id);
                var isSelected = string.Equals(dest.Id, effectiveSelectedId, StringComparison.Ordinal);

                var leafDiffers = !string.IsNullOrWhiteSpace(leafName) &&
                                  !string.Equals(leafName, label, StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(leafName, parentPath, StringComparison.OrdinalIgnoreCase);

                string? subtitle = null;
                if (leafDiffers)
                {
                    var leafDisplay = isAndroid ? $"Folder: {leafName}" : $"\\{leafName}";
                    subtitle = dest.CanWrite ? leafDisplay : $"Read-only · {leafDisplay}";
                }
                else if (!dest.CanWrite)
                {
                    subtitle = "Read-only folder";
                }

                items.Add(new DestinationPickerItem
                {
                    Id = dest.Id,
                    Label = label,
                    FullPath = fullPath,
                    ParentPath = parentPath,
                    DisplayParentPath = parentDisplay,
                    LeafName = leafName,
                    Subtitle = subtitle,
                    IsSuggested = isSuggested,
                    CanWrite = dest.CanWrite,
                    IsSelected = isSelected,
                    IsInPlace = false,
                    IndexInGroup = i
                });
            }

            groups.Add(new DestinationPickerGroup
            {
                ParentPath = parentKey,
                DisplayHeader = parentDisplay,
                Items = items
            });
        }

        return new DestinationPickerRequest
        {
            Title = "Save Destination",
            InPlaceItem = inPlaceItem,
            Groups = groups,
            SelectedId = effectiveSelectedId,
            TotalFolderCount = ordered.Count
        };
    }

    public static (string ParentPath, string LeafName) SplitParentAndLeaf(string? rawPath, bool isAndroid)
    {
        var normalized = NormalizeDisplayPath(rawPath, isAndroid);
        if (string.IsNullOrWhiteSpace(normalized))
            return (string.Empty, string.Empty);

        var sep = isAndroid ? '/' : '\\';

        // Handle pure root paths like "/" or "D:\"
        if (isAndroid && normalized == "/")
            return ("/", "/");

        if (!isAndroid && normalized.Length == 3 && char.IsLetter(normalized[0]) && normalized[1] == ':' && normalized[2] == '\\')
            return (normalized, normalized);

        var lastSep = normalized.LastIndexOf(sep);
        if (lastSep < 0)
            return (normalized, normalized);

        var leaf = normalized[(lastSep + 1)..];
        string parent;
        if (lastSep == 0 && isAndroid)
        {
            parent = "/";
        }
        else if (!isAndroid && lastSep == 2 && char.IsLetter(normalized[0]) && normalized[1] == ':')
        {
            parent = normalized[..3]; // Preserve drive root trailing backslash (e.g. "D:\")
        }
        else
        {
            parent = normalized[..lastSep];
        }

        if (string.IsNullOrWhiteSpace(parent))
            parent = normalized;

        if (string.IsNullOrWhiteSpace(leaf))
            leaf = normalized;

        return (parent, leaf);
    }

    public static string NormalizeDisplayPath(string? rawPath, bool isAndroid)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return string.Empty;

        var trimmed = rawPath.Trim();
        var sep = isAndroid ? '/' : '\\';
        var otherSep = isAndroid ? '\\' : '/';
        var normalized = trimmed.Replace(otherSep, sep);

        // Collapse duplicate separators except UNC leading "\\" on Windows
        if (!isAndroid && normalized.StartsWith("\\\\", StringComparison.Ordinal))
        {
            var rest = normalized[2..];
            while (rest.Contains("\\\\", StringComparison.Ordinal))
                rest = rest.Replace("\\\\", "\\", StringComparison.Ordinal);
            normalized = "\\\\" + rest;
        }
        else
        {
            var doubleSep = isAndroid ? "//" : "\\\\";
            var singleSep = isAndroid ? "/" : "\\";
            while (normalized.Contains(doubleSep, StringComparison.Ordinal))
                normalized = normalized.Replace(doubleSep, singleSep, StringComparison.Ordinal);
        }

        // Trim trailing separator except for root paths ("/" or "D:\")
        if (isAndroid)
        {
            if (normalized.Length > 1)
                normalized = normalized.TrimEnd('/');
        }
        else
        {
            if (normalized.Length > 3 || (normalized.Length == 2 && normalized[1] == ':'))
                normalized = normalized.TrimEnd('\\');

            if (normalized.Length == 2 && char.IsLetter(normalized[0]) && normalized[1] == ':')
                normalized += "\\";
        }

        return normalized;
    }

    public static string FormatDisplayPath(string? normalizedPath, bool isAndroid)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath))
            return string.Empty;

        if (!isAndroid)
            return normalizedPath;

        var path = NormalizeDisplayPath(normalizedPath, isAndroid: true);
        if (string.Equals(path, AndroidPrimaryStoragePrefix, StringComparison.OrdinalIgnoreCase))
            return AndroidPrimaryStorageDisplay;

        if (path.StartsWith(AndroidPrimaryStoragePrefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            var remainder = path[(AndroidPrimaryStoragePrefix.Length + 1)..];
            return $"{AndroidPrimaryStorageDisplay} / {remainder.Replace("/", " / ", StringComparison.Ordinal)}";
        }

        if (path == "/")
            return "/";

        return path.TrimStart('/').Replace("/", " / ", StringComparison.Ordinal);
    }
}
