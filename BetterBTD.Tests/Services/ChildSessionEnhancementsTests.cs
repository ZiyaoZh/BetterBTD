using System.IO;
using BetterBTD.Models.ChildSession;
using BetterBTD.Services.ChildSession;
using BetterBTD.Views.Controls.ChildSession;
using Microsoft.Win32;

namespace BetterBTD.Tests.Services;

public sealed class ChildSessionEnhancementsTests
{
    [Fact]
    public void ConfigStore_RoundTripsAllPropertiesForPrimary()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(tempDir, "child-session.json");
        try
        {
            ChildSessionRuntimeState.Initialize(new InstanceLaunchOptions(BetterBtdInstanceRole.Primary, null, null));
            var store = new ChildSessionConfigStore(filePath);

            var initial = store.Load();
            Assert.True(initial.SmartSizingEnabled);
            Assert.True(initial.KeepAspectRatio);
            Assert.True(initial.SendSystemShortcutsToRemote);
            Assert.False(initial.TopmostEnabled);
            Assert.False(initial.AudioMuted);
            Assert.False(initial.WatchModeEnabled);

            var updated = new ChildSessionConfig
            {
                NormalWindowPosition = new ChildSessionWindowPosition(100, 120),
                SmallWindowPosition = new ChildSessionWindowPosition(900, 500),
                TopmostEnabled = true,
                SmartSizingEnabled = false,
                KeepAspectRatio = false,
                SendSystemShortcutsToRemote = false,
                AudioMuted = true,
                WatchModeEnabled = true,
            };

            store.Save(updated);
            var reloaded = store.Load();

            Assert.NotNull(reloaded.NormalWindowPosition);
            Assert.Equal(100, reloaded.NormalWindowPosition!.Left);
            Assert.Equal(120, reloaded.NormalWindowPosition.Top);
            Assert.NotNull(reloaded.SmallWindowPosition);
            Assert.Equal(900, reloaded.SmallWindowPosition!.Left);
            Assert.Equal(500, reloaded.SmallWindowPosition.Top);
            Assert.True(reloaded.TopmostEnabled);
            Assert.False(reloaded.SmartSizingEnabled);
            Assert.False(reloaded.KeepAspectRatio);
            Assert.False(reloaded.SendSystemShortcutsToRemote);
            Assert.True(reloaded.AudioMuted);
            Assert.True(reloaded.WatchModeEnabled);
        }
        finally
        {
            ResetRuntimeState();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ConfigStore_DoesNotWriteWhenRunningAsChildSession()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        var filePath = Path.Combine(tempDir, "child-session.json");
        try
        {
            ChildSessionRuntimeState.Initialize(new InstanceLaunchOptions(BetterBtdInstanceRole.ChildSession, 1, "pipe"));
            var store = new ChildSessionConfigStore(filePath);

            store.Save(new ChildSessionConfig { WatchModeEnabled = true });

            Assert.False(File.Exists(filePath));
        }
        finally
        {
            ResetRuntimeState();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ConfigStore_FallsBackToDefaultsWhenJsonIsCorrupt()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "child-session.json");
        try
        {
            File.WriteAllText(filePath, "{ invalid json");
            var store = new ChildSessionConfigStore(filePath);

            var config = store.Load();

            Assert.True(config.SmartSizingEnabled);
            Assert.True(config.KeepAspectRatio);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(@"%SystemRoot%\System32\termsrv.dll", false)]
    [InlineData(@"%systemroot%\system32\TERMSRV.DLL", false)]
    [InlineData(@"C:\Program Files\RDP Wrapper\rdpwrap.dll", true)]
    [InlineData(@"%SystemRoot%\System32\superrdp.dll", true)]
    public void EnvironmentCheck_IsServiceDllHijacked_DetectsThirdPartyDlls(string serviceDll, bool expectedHijacked)
    {
        Assert.Equal(expectedHijacked, ChildSessionEnvironmentCheck.IsServiceDllHijacked(serviceDll));
    }

    [Fact]
    public void EnvironmentCheck_EvaluateServiceDllCorruption_FlagsMissingOrWrongKind()
    {
        var missing = ChildSessionEnvironmentCheck.EvaluateServiceDllCorruption(
            new ServiceDllEntry(false, RegistryValueKind.Unknown, null, Unreadable: false),
            en: true);
        Assert.Equal(ChildSessionIssueSeverity.Error, missing.Severity);
        Assert.True(missing.CanFix);

        var wrongKind = ChildSessionEnvironmentCheck.EvaluateServiceDllCorruption(
            new ServiceDllEntry(true, RegistryValueKind.String, @"%SystemRoot%\System32\termsrv.dll", Unreadable: false),
            en: true);
        Assert.Equal(ChildSessionIssueSeverity.Error, wrongKind.Severity);
        Assert.True(wrongKind.CanFix);

        var unreadable = ChildSessionEnvironmentCheck.EvaluateServiceDllCorruption(
            new ServiceDllEntry(false, RegistryValueKind.Unknown, null, Unreadable: true),
            en: true);
        Assert.Equal(ChildSessionIssueSeverity.Warning, unreadable.Severity);
        Assert.False(unreadable.CanFix);

        var healthy = ChildSessionEnvironmentCheck.EvaluateServiceDllCorruption(
            new ServiceDllEntry(true, RegistryValueKind.ExpandString, @"%SystemRoot%\System32\termsrv.dll", Unreadable: false),
            en: true);
        Assert.Equal(ChildSessionIssueSeverity.Pass, healthy.Severity);
        Assert.False(healthy.CanFix);
    }

    [Fact]
    public void EnvironmentCheck_EvaluateRdpHostSetting_DistinguishesPolicyAndLocal()
    {
        var policyDisabled = ChildSessionEnvironmentCheck.EvaluateRdpHostSetting(policyDeny: 1, localDeny: 0, en: true);
        Assert.Equal(ChildSessionIssueSeverity.Error, policyDisabled.Severity);
        Assert.False(policyDisabled.CanFix);

        var localDisabled = ChildSessionEnvironmentCheck.EvaluateRdpHostSetting(policyDeny: null, localDeny: 1, en: true);
        Assert.Equal(ChildSessionIssueSeverity.Error, localDisabled.Severity);
        Assert.True(localDisabled.CanFix);

        var enabled = ChildSessionEnvironmentCheck.EvaluateRdpHostSetting(policyDeny: 0, localDeny: 0, en: true);
        Assert.Equal(ChildSessionIssueSeverity.Pass, enabled.Severity);
        Assert.False(enabled.CanFix);
    }

    [Fact]
    public void EnvironmentCheck_FindServiceKeyDeviations_DetectsModifiedFields()
    {
        var healthy = ChildSessionEnvironmentCheck.FindServiceKeyDeviations(
            @"%SystemRoot%\System32\svchost.exe -k NetworkService",
            @"NT Authority\NetworkService",
            ["RPCSS", "StateRepository"]);
        Assert.Empty(healthy);

        var deviated = ChildSessionEnvironmentCheck.FindServiceKeyDeviations(
            @"C:\Custom\wrapper.exe",
            "LocalSystem",
            []);
        Assert.Equal(3, deviated.Count);
    }

    [Theory]
    [InlineData("RDP Wrapper Autoupdate", true)]
    [InlineData(@"cmd.exe /C C:\Tools\autoupdate.bat -log", true)]
    [InlineData("SuperRDP Service", true)]
    [InlineData("MicrosoftEdgeUpdateTaskMachineCore", false)]
    public void EnvironmentCheck_ContainsCrackToolKeyword_MatchesKnownPatterns(string text, bool expected)
    {
        Assert.Equal(expected, ChildSessionEnvironmentCheck.ContainsCrackToolKeyword(text));
    }

    [Fact]
    public void EnvironmentFixer_MakeSafeFileName_AvoidsCollisionsAcrossInvalidChars()
    {
        var nameA = ChildSessionEnvironmentFixer.MakeSafeFileName("rdpwrap:a");
        var nameB = ChildSessionEnvironmentFixer.MakeSafeFileName("rdpwrap?a");

        Assert.NotEqual(nameA, nameB);
        Assert.DoesNotContain(':', nameA);
        Assert.DoesNotContain('?', nameB);
    }

    [Fact]
    public void RdpActiveXHost_ClassifiesDisconnectAndCredentialErrors()
    {
        Assert.True(RdpActiveXHost.IsCredentialRejectedDisconnect(0x807));
        Assert.True(RdpActiveXHost.IsCredentialRejectedDisconnect(0xA07));
        Assert.False(RdpActiveXHost.IsCredentialRejectedDisconnect(1));

        Assert.True(RdpActiveXHost.IsCredentialRejectedLogonError(0));
        Assert.True(RdpActiveXHost.IsCredentialRejectedLogonError(unchecked((int)0xC000006D)));
        Assert.False(RdpActiveXHost.IsCredentialRejectedLogonError(5));

        Assert.True(RdpActiveXHost.IsNormalDisconnect(1, 0));
        Assert.True(RdpActiveXHost.IsNormalDisconnect(2, 2));
        Assert.False(RdpActiveXHost.IsNormalDisconnect(0x807, 0));

        Assert.Equal("2055 (0x00000807)", RdpActiveXHost.FormatErrorCode(0x807));
    }

    private static void ResetRuntimeState()
    {
        ChildSessionRuntimeState.Initialize(new InstanceLaunchOptions(BetterBtdInstanceRole.Primary, null, null));
    }
}
