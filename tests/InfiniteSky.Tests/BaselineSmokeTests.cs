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
}
