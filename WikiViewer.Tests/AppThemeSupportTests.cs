using WikiViewer.Core;
using WikiViewer.Core.Services;
using Xunit;

public class AppThemeSupportTests
{
    [Theory]
    [InlineData(false, false, AppAppearance.Windows10)]
    [InlineData(false, true, AppAppearance.Windows10Fluent)]
    [InlineData(true, false, AppAppearance.Windows10)]
    [InlineData(true, true, AppAppearance.Windows11SunValley)]
    public void AutomaticUsesTheNewestSupportedTheme(bool mica, bool acrylic, AppAppearance theme)
        => Assert.Equal(theme, AppThemeSupport.Resolve(AppAppearance.Automatic, mica, acrylic));

    [Fact]
    public void UnsupportedPreferencesFallBackAndAreNotSelectable()
    {
        Assert.False(AppThemeSupport.IsSupported(AppAppearance.Windows10Fluent, false, false));
        Assert.False(AppThemeSupport.IsSupported(AppAppearance.Windows11SunValley, false, true));
        Assert.True(AppThemeSupport.IsSupported(AppAppearance.Windows11SunValley, true, true));
        Assert.Equal(AppAppearance.Windows10, AppThemeSupport.Resolve(AppAppearance.Windows10Fluent, false, false));
        Assert.Equal(AppAppearance.Windows10Fluent, AppThemeSupport.Resolve(AppAppearance.Windows11SunValley, false, true));
        Assert.Equal(AppAppearance.Windows10, AppThemeSupport.Resolve(AppAppearance.Windows11SunValley, false, false));
        Assert.Equal(AppAppearance.Windows10Fluent, AppThemeSupport.Resolve(AppAppearance.Windows10Fluent, true, true));
        Assert.Equal(1, (int)AppAppearance.Windows10);
        Assert.Equal(2, (int)AppAppearance.Windows10Fluent);
        Assert.Equal(3, (int)AppAppearance.Windows11SunValley);
    }

    [Fact]
    public void LegacySavedSunValleyValueKeepsItsMeaningAfterEnumReordering()
    {
        Assert.Equal(AppAppearance.Windows11SunValley, AppThemeSupport.FromLegacyValue(2));
        Assert.Equal(AppAppearance.Windows10, AppThemeSupport.FromLegacyValue(1));
        Assert.Equal(AppAppearance.Automatic, AppThemeSupport.FromLegacyValue(0));
    }
}
