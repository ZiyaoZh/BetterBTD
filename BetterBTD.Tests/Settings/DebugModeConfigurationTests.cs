using BetterBTD.Models;
using BetterBTD.Services.Settings;

namespace BetterBTD.Tests.Settings;

public sealed class DebugModeConfigurationTests
{
    [Fact]
    public void DebugModeDefaultsOffForLegacySettingsAndPersistsChanges()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "LanguageCode": "en-US" }""");
            var service = new ConfigurationService(path);
            Assert.Equal("en-US", service.Current.LanguageCode);
            Assert.False(service.Current.DebugModeEnabled);

            service.Save(new AppConfiguration { DebugModeEnabled = true });
            var reloaded = new ConfigurationService(path);
            Assert.True(reloaded.Current.DebugModeEnabled);

            reloaded.Current.DebugModeEnabled = false;
            reloaded.Save(reloaded.Current);
            Assert.False(new ConfigurationService(path).Current.DebugModeEnabled);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
