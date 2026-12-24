using InfiniteSky.Core.Services.Tagging;

namespace InfiniteSky.Tests;

public class TrackFieldValidatorTests
{
    [Fact]
    public void Validate_EmptyInputs_IsValidAndClearsTag()
    {
        var result = TrackFieldValidator.Validate("", "");
        Assert.True(result.IsValid);
        Assert.Null(result.TrackNumber);
        Assert.Null(result.TrackTotal);
        Assert.Equal(string.Empty, result.ErrorMessage);
    }

    [Theory]
    [InlineData("3", "", 3, null)]
    [InlineData("3", "12", 3, 12)]
    [InlineData("12", "12", 12, 12)]
    [InlineData("3/12", "", 3, 12)]
    public void Validate_ValidTrackInputs_ParsesCorrectly(string num, string total, int expectedNum, int? expectedTotal)
    {
        var result = TrackFieldValidator.Validate(num, total);
        Assert.True(result.IsValid);
        Assert.Equal(expectedNum, result.TrackNumber);
        Assert.Equal(expectedTotal, result.TrackTotal);
        Assert.Equal(string.Empty, result.ErrorMessage);
    }

    [Theory]
    [InlineData("0", "")]
    [InlineData("-2", "10")]
    [InlineData("abc", "")]
    [InlineData("5", "0")]
    [InlineData("", "12")]
    [InlineData("15", "12")]
    [InlineData("15/12", "")]
    [InlineData("1/2/3", "")]
    public void Validate_InvalidTrackInputs_ReturnsError(string num, string total)
    {
        var result = TrackFieldValidator.Validate(num, total);
        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }
}
