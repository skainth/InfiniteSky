using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Scanner;
using Xunit;

namespace InfiniteSky.Tests;

public class DestinationFolderGrouperTests
{
    [Fact]
    public void BuildRequest_GroupsByParentPath_PreservesSortOrder_AndResetsIndexPerGroup()
    {
        var destinations = new[]
        {
            new DestinationFolderConfig { Id = "2", Label = "90s Anthems", LocalPath = @"D:\Music\Library\English\90s Anthems", SortOrder = 2 },
            new DestinationFolderConfig { Id = "1", Label = "Rock Classics", LocalPath = @"D:\Music\Library\English\Rock Classics", SortOrder = 1 },
            new DestinationFolderConfig { Id = "3", Label = "Bollywood 90s", LocalPath = @"D:\Music\Library\Hindi\Bollywood 90s", SortOrder = 3 },
            new DestinationFolderConfig { Id = "4", Label = "Acoustic & Chill", LocalPath = @"d:\music\library\english\Acoustic & Chill", SortOrder = 4 },
            new DestinationFolderConfig { Id = "5", Label = "Indie & Sufi", LocalPath = @"D:\Music\Library\Hindi\Indie & Sufi", SortOrder = 5 }
        };

        var request = DestinationFolderGrouper.BuildRequest(
            currentTrackFolderPath: @"D:\Music\Inbox\Unsorted",
            destinations: destinations,
            smartMatchedIds: new HashSet<string> { "1" },
            selectedDestinationId: null,
            isAndroid: false);

        Assert.Equal(DestinationPickerRequest.InPlaceId, request.SelectedId);
        Assert.True(request.InPlaceItem.IsSelected);
        Assert.True(request.InPlaceItem.IsInPlace);
        Assert.Equal(@"D:\Music\Inbox\Unsorted", request.InPlaceItem.Subtitle);
        Assert.Equal(5, request.TotalFolderCount);

        Assert.Equal(2, request.Groups.Count);
        Assert.Equal(@"D:\Music\Library\English", request.Groups[0].DisplayHeader);
        Assert.Equal(@"D:\Music\Library\Hindi", request.Groups[1].DisplayHeader);

        // English group preserves SortOrder (1, 2, 4) and resets IndexInGroup (0, 1, 2)
        Assert.Equal(new[] { "1", "2", "4" }, request.Groups[0].Items.Select(i => i.Id).ToArray());
        Assert.Equal(new[] { 0, 1, 2 }, request.Groups[0].Items.Select(i => i.IndexInGroup).ToArray());
        Assert.True(request.Groups[0].Items[0].IsSuggested);
        Assert.False(request.Groups[0].Items[1].IsSuggested);

        // Hindi group preserves SortOrder (3, 5) and resets IndexInGroup (0, 1)
        Assert.Equal(new[] { "3", "5" }, request.Groups[1].Items.Select(i => i.Id).ToArray());
        Assert.Equal(new[] { 0, 1 }, request.Groups[1].Items.Select(i => i.IndexInGroup).ToArray());
    }

    [Fact]
    public void BuildRequest_Android_FormatsPrimaryStoragePrefixNicely()
    {
        var destinations = new[]
        {
            new DestinationFolderConfig { Id = "a", Label = "Rock Classics", LocalPath = "/storage/emulated/0/Music/Library/English/Rock Classics", SortOrder = 1 },
            new DestinationFolderConfig { Id = "b", Label = "FLAC Reference Vault", LocalPath = "/storage/emulated/0/Music/Archive/FLAC_Vault_24bit", SortOrder = 2 }
        };

        var request = DestinationFolderGrouper.BuildRequest(
            currentTrackFolderPath: "/storage/emulated/0/Download/Music",
            destinations: destinations,
            smartMatchedIds: null,
            selectedDestinationId: "a",
            isAndroid: true);

        Assert.Equal("Internal Storage / Download / Music", request.InPlaceItem.Subtitle);
        Assert.False(request.InPlaceItem.IsSelected);
        Assert.Equal("a", request.SelectedId);
        Assert.True(request.Groups[0].Items[0].IsSelected);

        Assert.Equal("Internal Storage / Music / Library / English", request.Groups[0].DisplayHeader);
        Assert.Equal("Internal Storage / Music / Archive", request.Groups[1].DisplayHeader);
        Assert.Equal("Folder: FLAC_Vault_24bit", request.Groups[1].Items[0].Subtitle);
    }

    [Fact]
    public void BuildRequest_HandlesSubtitles_ForMatchingLeaf_DifferingLeaf_AndReadOnly()
    {
        var destinations = new[]
        {
            new DestinationFolderConfig { Id = "match", Label = "rock classics", LocalPath = @"D:\Music\Rock Classics", SortOrder = 1, CanWrite = true },
            new DestinationFolderConfig { Id = "diff", Label = "FLAC Vault", LocalPath = @"D:\Music\FLAC_Vault_24bit", SortOrder = 2, CanWrite = true },
            new DestinationFolderConfig { Id = "ro", Label = "Car USB Sync", LocalPath = @"D:\Music\Car USB Sync", SortOrder = 3, CanWrite = false },
            new DestinationFolderConfig { Id = "rodiff", Label = "Backup Drive", LocalPath = @"D:\Music\USB_RO_2026", SortOrder = 4, CanWrite = false }
        };

        var request = DestinationFolderGrouper.BuildRequest(
            currentTrackFolderPath: @"D:\Inbox",
            destinations: destinations,
            smartMatchedIds: null,
            selectedDestinationId: null,
            isAndroid: false);

        var items = request.Groups[0].Items;
        Assert.Null(items[0].Subtitle);
        Assert.Equal(@"\FLAC_Vault_24bit", items[1].Subtitle);
        Assert.Equal("Read-only folder", items[2].Subtitle);
        Assert.Equal(@"Read-only · \USB_RO_2026", items[3].Subtitle);
        Assert.False(items[2].CanWrite);
        Assert.False(items[3].CanWrite);
    }

    [Fact]
    public void BuildRequest_UnknownSelectedId_FallsBackToInPlace()
    {
        var destinations = new[]
        {
            new DestinationFolderConfig { Id = "1", Label = "Rock", LocalPath = @"D:\Music\Rock", SortOrder = 1 }
        };

        var request = DestinationFolderGrouper.BuildRequest(
            currentTrackFolderPath: @"D:\Inbox",
            destinations: destinations,
            smartMatchedIds: null,
            selectedDestinationId: "does-not-exist",
            isAndroid: false);

        Assert.Equal(DestinationPickerRequest.InPlaceId, request.SelectedId);
        Assert.True(request.InPlaceItem.IsSelected);
        Assert.False(request.Groups[0].Items[0].IsSelected);
    }

    [Fact]
    public void BuildRequest_HandlesRootPathsAndEmptyDestinations()
    {
        var emptyRequest = DestinationFolderGrouper.BuildRequest(
            currentTrackFolderPath: null,
            destinations: Array.Empty<DestinationFolderConfig>(),
            smartMatchedIds: null,
            selectedDestinationId: null,
            isAndroid: false);

        Assert.Empty(emptyRequest.Groups);
        Assert.Equal(0, emptyRequest.TotalFolderCount);
        Assert.True(emptyRequest.InPlaceItem.IsSelected);
        Assert.Equal("Current folder", emptyRequest.InPlaceItem.Subtitle);

        var winRoot = DestinationFolderGrouper.SplitParentAndLeaf(@"D:\", isAndroid: false);
        Assert.Equal(@"D:\", winRoot.ParentPath);
        Assert.Equal(@"D:\", winRoot.LeafName);

        var winTopLevel = DestinationFolderGrouper.SplitParentAndLeaf(@"D:\Music\", isAndroid: false);
        Assert.Equal(@"D:\", winTopLevel.ParentPath);
        Assert.Equal("Music", winTopLevel.LeafName);

        var androidRoot = DestinationFolderGrouper.SplitParentAndLeaf("/", isAndroid: true);
        Assert.Equal("/", androidRoot.ParentPath);
        Assert.Equal("/", androidRoot.LeafName);

        var androidTopLevel = DestinationFolderGrouper.SplitParentAndLeaf("/sdcard/", isAndroid: true);
        Assert.Equal("/", androidTopLevel.ParentPath);
        Assert.Equal("sdcard", androidTopLevel.LeafName);
    }
}
