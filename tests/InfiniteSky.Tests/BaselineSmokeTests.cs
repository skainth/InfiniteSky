using InfiniteSky.Core.Models;

namespace InfiniteSky.Tests;

public class BaselineSmokeTests
{
    [Fact]
    public void TrackMetadata_Clone_PreservesFields()
    {
        var original = new TrackMetadata
        {
            Title = "Under Pressure",
            Artists = new List<string> { "Queen", "David Bowie" },
            Album = "Hot Space",
            Year = 1982
        };

        var copy = original.Clone();
        copy.Title = "Modified";
        copy.Artists.Add("Extra");

        Assert.Equal("Under Pressure", original.Title);
        Assert.Equal(2, original.Artists.Count);
    }

    [Fact]
    public async Task SettingsService_PersistsAndExportsThemePreference()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"infinitesky-theme-{Guid.NewGuid():N}");
        try
        {
            var settingsService = TestServiceFactory.TryCreateSettingsService(tempDir);
            Assert.NotNull(settingsService);

            var initial = await settingsService.LoadAsync();
            Assert.Null(initial.ThemePreference);

            initial.ThemePreference = AppThemePreference.Dark;
            await settingsService.SaveAsync(initial);

            var reloaded = await settingsService.LoadAsync();
            Assert.Equal(AppThemePreference.Dark, reloaded.ThemePreference);

            var json = await settingsService.ExportSettingsJsonAsync(includeApiKeys: false);
            reloaded.ThemePreference = AppThemePreference.Light;
            await settingsService.SaveAsync(reloaded);

            var imported = await settingsService.ImportSettingsJsonAsync(json);
            Assert.Equal(AppThemePreference.Dark, imported.ThemePreference);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
