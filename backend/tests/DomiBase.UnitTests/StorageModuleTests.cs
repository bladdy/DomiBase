using DomiBase.Application.Configuration;

namespace DomiBase.UnitTests;

public sealed class StorageModuleTests
{
    [Theory]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData(" true ")]
    public void IsEnabled_ReturnsTrue_OnlyForExplicitTrue(string value)
    {
        Assert.True(StorageModule.IsEnabled(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("false")]
    [InlineData("FALSE")]
    [InlineData(" false ")]
    [InlineData("0")]
    [InlineData("no")]
    public void IsEnabled_ReturnsFalse_ForDefaultAndDisabledValues(string? value)
    {
        Assert.False(StorageModule.IsEnabled(value));
    }
}
