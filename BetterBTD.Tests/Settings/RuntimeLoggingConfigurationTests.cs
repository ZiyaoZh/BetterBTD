using BetterBTD.Models;
using BetterBTD.Services.Settings;

namespace BetterBTD.Tests.Settings;

public sealed class RuntimeLoggingConfigurationTests
{
    [Fact]
    public void RuntimeLoggingDefaultsOnForLegacySettingsAndPersistsChanges()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "LanguageCode": "en-US", "DebugModeEnabled": false }""");
            var service = new ConfigurationService(path);
            var savedEvents = new List<bool>();
            service.ConfigurationSaved += (_, config) => savedEvents.Add(config.RuntimeLoggingEnabled);

            Assert.Equal("en-US", service.Current.LanguageCode);
            Assert.True(service.Current.RuntimeLoggingEnabled);

            service.Save(new AppConfiguration { RuntimeLoggingEnabled = false });
            var reloaded = new ConfigurationService(path);
            Assert.False(reloaded.Current.RuntimeLoggingEnabled);

            reloaded.Current.RuntimeLoggingEnabled = true;
            reloaded.Save(reloaded.Current);
            Assert.True(new ConfigurationService(path).Current.RuntimeLoggingEnabled);
            Assert.Equal([false], savedEvents);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
