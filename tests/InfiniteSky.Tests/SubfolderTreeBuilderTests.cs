using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Scanner;

namespace InfiniteSky.Tests;

public class SubfolderTreeBuilderTests
{
    [Fact]
    public async Task GetSubfolderSummaryAsync_ReturnsDirectCountsAndTotalIncludingRoot()
    {
        using var temp = new TempTestDirectory("SubfolderSummary");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "root_track.mp3"));
        string subA = Path.Combine(musicDir, "Albums", "Pink Floyd");
        string subB = Path.Combine(musicDir, "2024", "Punjabi");
        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(subA, "a1.mp3"));
        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(subA, "a2.mp3"));
        TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(subB, "b1.flac"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();

        var summary = await scanner.GetSubfolderSummaryAsync(musicDir);
        Assert.Equal(4, summary.TotalTrackCount);
        Assert.Equal(2, summary.Subfolders.Count);

        var floydInfo = summary.Subfolders.Single(s => s.FolderPath.EndsWith("Pink Floyd", StringComparison.OrdinalIgnoreCase));
        var punjabiInfo = summary.Subfolders.Single(s => s.FolderPath.EndsWith("Punjabi", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, floydInfo.DirectTrackCount);
        Assert.Equal(1, punjabiInfo.DirectTrackCount);
    }

    [Fact]
    public void Build_SingleRoot_SynthesizesParentsAggregatesCountsAndAssignsRootGroupIndexes()
    {
        string rootPath = Path.Combine(Path.GetTempPath(), "InfiniteSkyUnitMusic");
        var discovery = new SubfolderDiscoveryResult
        {
            TotalTrackCount = 26, // 2 tracks in root + 24 in subfolders
            Subfolders = new List<SubfolderInfo>
            {
                new() { FolderPath = Path.Combine(rootPath, "Albums", "Pink Floyd", "Live"), SourceFolderPath = rootPath, DirectTrackCount = 8 },
                new() { FolderPath = Path.Combine(rootPath, "Albums", "Queen", "Live"), SourceFolderPath = rootPath, DirectTrackCount = 10 },
                new() { FolderPath = Path.Combine(rootPath, "2024", "Punjabi"), SourceFolderPath = rootPath, DirectTrackCount = 6 }
            }
        };

        var root = SubfolderTreeBuilder.Build(
            discovery,
            new[] { new SourceFolderConfig { Path = rootPath } },
            activeSourceFolderFilter: rootPath);

        Assert.Null(root.FullPath);
        Assert.Equal(26, root.TotalTrackCount);
        Assert.Equal(2, root.Children.Count);

        // Alphabetical top-level order: 2024 (index 0), Albums (index 1)
        var node2024 = root.Children[0];
        var nodeAlbums = root.Children[1];
        Assert.Equal("2024", node2024.Name);
        Assert.Equal(0, node2024.RootGroupIndex);
        Assert.Equal(6, node2024.TotalTrackCount);

        Assert.Equal("Albums", nodeAlbums.Name);
        Assert.Equal(1, nodeAlbums.RootGroupIndex);
        Assert.Equal(18, nodeAlbums.TotalTrackCount);
        Assert.Equal(Path.Combine(rootPath, "Albums"), nodeAlbums.FullPath);
        Assert.True(nodeAlbums.HasChildren);
        Assert.Equal(1, nodeAlbums.Children[0].Children[0].RootGroupIndex);
        Assert.Equal(3, SubfolderTreeBuilder.CountFoldersWithTracks(root));
    }

    [Fact]
    public void Build_MultipleRoots_CreatesTopLevelSourceNodesAndDisambiguatesDuplicateNames()
    {
        string driveA = Path.Combine(Path.GetTempPath(), "DriveA", "Music");
        string driveB = Path.Combine(Path.GetTempPath(), "DriveB", "Music");

        var discovery = new SubfolderDiscoveryResult
        {
            TotalTrackCount = 9,
            Subfolders = new List<SubfolderInfo>
            {
                new() { FolderPath = Path.Combine(driveA, "Rock"), SourceFolderPath = driveA, DirectTrackCount = 4 },
                new() { FolderPath = Path.Combine(driveB, "Jazz"), SourceFolderPath = driveB, DirectTrackCount = 5 }
            }
        };

        var root = SubfolderTreeBuilder.Build(
            discovery,
            new[]
            {
                new SourceFolderConfig { Path = driveA },
                new SourceFolderConfig { Path = driveB }
            },
            activeSourceFolderFilter: null);

        Assert.Equal(2, root.Children.Count);
        Assert.Contains(root.Children, c => c.Name == "Music (DriveA)" && c.TotalTrackCount == 4);
        Assert.Contains(root.Children, c => c.Name == "Music (DriveB)" && c.TotalTrackCount == 5);
    }

    [Fact]
    public void ComputeInitialCrumbPath_ReturnsParentForLeafAndSelfForParent()
    {
        string rootPath = Path.Combine(Path.GetTempPath(), "InfiniteSkyCrumb");
        string albumsPath = Path.Combine(rootPath, "Albums");
        string floydPath = Path.Combine(albumsPath, "Pink Floyd");
        string livePath = Path.Combine(floydPath, "Live");

        var root = SubfolderTreeBuilder.Build(
            new SubfolderDiscoveryResult
            {
                TotalTrackCount = 8,
                Subfolders = new List<SubfolderInfo>
                {
                    new() { FolderPath = livePath, SourceFolderPath = rootPath, DirectTrackCount = 8 }
                }
            },
            new[] { new SourceFolderConfig { Path = rootPath } },
            activeSourceFolderFilter: rootPath);

        Assert.Null(SubfolderTreeBuilder.ComputeInitialCrumbPath(root, null));
        Assert.Equal(floydPath, SubfolderTreeBuilder.ComputeInitialCrumbPath(root, livePath));
        Assert.Equal(albumsPath, SubfolderTreeBuilder.ComputeInitialCrumbPath(root, albumsPath));

        var trail = SubfolderTreeBuilder.GetBreadcrumbTrail(root, livePath);
        Assert.Equal(new[] { "All", "Albums", "Pink Floyd", "Live" }, trail.Select(n => n.Name).ToArray());
    }

    [Fact]
    public void SearchFlat_FoldsDiacriticsToleratesPunctuationAndRanksPrefixFirst()
    {
        string rootPath = Path.Combine(Path.GetTempPath(), "InfiniteSkySearch");
        var root = SubfolderTreeBuilder.Build(
            new SubfolderDiscoveryResult
            {
                TotalTrackCount = 30,
                Subfolders = new List<SubfolderInfo>
                {
                    new() { FolderPath = Path.Combine(rootPath, "Archive", "Beyoncé Live"), SourceFolderPath = rootPath, DirectTrackCount = 10 },
                    new() { FolderPath = Path.Combine(rootPath, "Rock", "AC-DC"), SourceFolderPath = rootPath, DirectTrackCount = 12 },
                    new() { FolderPath = Path.Combine(rootPath, "Collections", "My Beyoncé Mix"), SourceFolderPath = rootPath, DirectTrackCount = 8 }
                }
            },
            new[] { new SourceFolderConfig { Path = rootPath } },
            activeSourceFolderFilter: rootPath);

        var beyonceHits = SubfolderTreeBuilder.SearchFlat(root, "beyonce");
        Assert.Equal(2, beyonceHits.Count);
        Assert.Equal("Beyoncé Live", beyonceHits[0].LeafName);
        Assert.Equal("Archive", beyonceHits[0].ParentRelativePath);
        Assert.Equal("My Beyoncé Mix", beyonceHits[1].LeafName);

        var acdcHits = SubfolderTreeBuilder.SearchFlat(root, "acdc");
        Assert.Single(acdcHits);
        Assert.Equal("AC-DC", acdcHits[0].LeafName);
    }
}
