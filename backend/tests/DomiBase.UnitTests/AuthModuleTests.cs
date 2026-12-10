using DomiBase.Application.Configuration;

namespace DomiBase.UnitTests;

public sealed class AuthModuleTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData(" true ")]
    public void IsEnabled_ReturnsTrue_ForDefaultAndExplicitTrue(string? value)
    {
        Assert.True(AuthModule.IsEnabled(value));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("FALSE")]
    [InlineData(" false ")]
    [InlineData("0")]
    [InlineData("no")]
    public void IsEnabled_ReturnsFalse_OnlyForExplicitDisabledValue(string value)
    {
        Assert.False(AuthModule.IsEnabled(value));
    }
}
