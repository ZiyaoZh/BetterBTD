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
            Assert.True(service.Current.ErrorLogUploadEnabled);

            service.Save(new AppConfiguration { RuntimeLoggingEnabled = false, ErrorLogUploadEnabled = false });
            var reloaded = new ConfigurationService(path);
            Assert.False(reloaded.Current.RuntimeLoggingEnabled);
            Assert.False(reloaded.Current.ErrorLogUploadEnabled);

            reloaded.Current.RuntimeLoggingEnabled = true;
            reloaded.Current.ErrorLogUploadEnabled = true;
            reloaded.Save(reloaded.Current);
            var finalReloaded = new ConfigurationService(path);
            Assert.True(finalReloaded.Current.RuntimeLoggingEnabled);
            Assert.True(finalReloaded.Current.ErrorLogUploadEnabled);
            Assert.Equal([false], savedEvents);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
