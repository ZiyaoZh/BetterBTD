using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.MyScripts;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services.MyScripts;
using BetterBTD.Services.Tasks.ScriptExecution;

namespace BetterBTD.Tests.Services;

public sealed class ScriptExperiencePackageTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("betterbtd-experience-tests-");
    private readonly ManagedScriptLibraryService _source;
    private readonly ManagedScriptLibraryService _target;
    private readonly ManagedScriptAssetEntry _script;
    private readonly string _package;
    private readonly string _sourceCache;
    private readonly string _targetCache;

    public ScriptExperiencePackageTests()
    {
        var sourceStore = new ScriptExperienceStore(Path.Combine(_root.FullName, "source-cache"));
        var targetStore = new ScriptExperienceStore(Path.Combine(_root.FullName, "target-cache"));
        _source = new(Path.Combine(_root.FullName, "source"), ScriptDocumentService.Instance, ManagedScriptSlotCatalogService.Instance, sourceStore);
        _target = new(Path.Combine(_root.FullName, "target"), ScriptDocumentService.Instance, ManagedScriptSlotCatalogService.Instance, targetStore);
        _package = Path.Combine(_root.FullName, "share.btdexp");
        _script = Add(_source, "original");
        var flow = ScriptTaskFlowService.Instance.LoadFromFile(_script.StoredFilePath);
        _sourceCache = sourceStore.GetPath(flow);
        _targetCache = targetStore.GetPath(flow);
        Seed(_sourceCache, 2);
    }

    public void Dispose() => _root.Delete(recursive: true);

    private ManagedScriptAssetEntry Add(ManagedScriptLibraryService library, string id, GameMapType map = GameMapType.MonkeyMeadow)
    {
        var path = Path.Combine(_root.FullName, id + ".btd");
        ScriptDocumentService.Instance.Save(path, new ScriptDocument
        {
            Metadata = new()
            {
                ScriptId = id, Map = map.ToString(), Difficulty = "Easy", Mode = "Standard", Hero = "Quincy",
                Description = id
            },
            Instructions =
            [
                new() { CommandType = "PlaceMonkey" },
                new() { CommandType = "UpgradeMonkey", UpgradePath = "Top" }
            ]
        });
        return library.UpsertScript(path);
    }

    private static void Seed(string path, int x)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidOperationException());
        File.WriteAllText(path, JsonSerializer.Serialize(new ScriptExperienceData
        {
            Positions = { [0] = new(x, 1) },
            Upgrades = { ["1:Top:0"] = [new(90, 100)] }
        }));
    }

    [Fact]
    public async Task Standalone_RequiresMatchingContent_AndAllowsDifferentId()
    {
        var alias = Add(_source, "alias");
        Assert.Equal(1, _source.ExperiencePackages.Export(_package, [_script.ScriptId, alias.ScriptId], false));
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, false, false).Missing);
        Assert.Empty(_target.GetSnapshot().Scripts);
        Add(_target, _script.ScriptId, GameMapType.DarkCastle);
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, false, false).Mismatched);
        Assert.False(File.Exists(_targetCache));
        Add(_target, "other");
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, false, false).Imported);
        Assert.Equal(File.ReadAllText(_sourceCache), File.ReadAllText(_targetCache));
        var store = new ScriptExperienceStore(Path.Combine(_root.FullName, "target-cache"));
        var session = await store.LoadAsync(_targetCache, ScriptExperienceMode.Apply, CancellationToken.None);
        Assert.NotNull(session);
        Assert.Equal(85, session.EstimateStart("1:Top:0"));
    }

    [Fact]
    public void Standalone_RoundTripsOnlyFirstPressBoundsAndAcceptsLegacyData()
    {
        var legacy = JsonSerializer.Deserialize<ScriptExperienceData>(
            """{"Version":1,"Positions":{},"Upgrades":{"1:Top:0":[{"LastMiss":90,"Success":100}]}}""");
        Assert.NotNull(legacy);
        Assert.True(ScriptExperienceStore.IsValid(legacy));
        Assert.Empty(legacy.FirstPressUpperBounds);

        var data = new ScriptExperienceData { FirstPressUpperBounds = { ["1:Top:0"] = 500 } };
        File.WriteAllText(_sourceCache, JsonSerializer.Serialize(data));
        Add(_target, "matching");
        Assert.Equal(1, _source.ExperiencePackages.Export(_package, [_script.ScriptId], false));
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, false, false).Imported);
        Assert.Equal(File.ReadAllText(_sourceCache), File.ReadAllText(_targetCache));
        data.FirstPressUpperBounds["1:Top:0"] = 0;
        Assert.False(ScriptExperienceStore.IsValid(data));
    }

    [Fact]
    public void Bundle_UpdatesScripts_PreservesAge_AndReplacesOnlyOnRequest()
    {
        File.SetLastWriteTimeUtc(_sourceCache, DateTime.UtcNow.AddDays(-40));
        Add(_target, _script.ScriptId, GameMapType.DarkCastle);
        _source.ExperiencePackages.Export(_package, [_script.ScriptId], true);
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, true, false).Imported);
        Assert.Equal(_script.ScriptId, Assert.Single(_target.GetSnapshot().Scripts).ScriptId);
        Assert.Equal(File.GetLastWriteTimeUtc(_sourceCache), File.GetLastWriteTimeUtc(_targetCache));
        Seed(_targetCache, 5);
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, true, false).Kept);
        Assert.NotEqual(File.ReadAllText(_sourceCache), File.ReadAllText(_targetCache));
        Assert.Equal(1, _target.ExperiencePackages.Import(_package, true, true).Imported);
        Assert.Equal(File.ReadAllText(_sourceCache), File.ReadAllText(_targetCache));
    }

    [Fact]
    public void ExpiredCache_DoesNotOverwriteDestination_AndBundleStillImportsScript()
    {
        File.SetLastWriteTimeUtc(_sourceCache, DateTime.UtcNow.AddDays(-61));
        File.WriteAllText(_package, "original");
        Assert.Equal(0, _source.ExperiencePackages.Export(_package, [_script.ScriptId], false));
        Assert.Equal("original", File.ReadAllText(_package));
        Assert.Equal(0, _source.ExperiencePackages.Export(_package, [_script.ScriptId], true));
        Assert.Equal(0, _target.ExperiencePackages.Import(_package, true, false).Imported);
        Assert.Single(_target.GetSnapshot().Scripts);
        Assert.False(File.Exists(_targetCache));
    }

    [Fact]
    public void Bundle_RejectsBrokenSecondScriptBeforeUpdatingLibrary()
    {
        var second = Add(_source, "second");
        _source.ExperiencePackages.Export(_package, [_script.ScriptId, second.ScriptId], true);
        using (var archive = ZipFile.Open(_package, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("scripts/1.btd");
            Assert.NotNull(entry);
            using var stream = entry.Open();
            stream.SetLength(0);
            stream.Write("""{"instructions":[null]}"""u8);
        }
        Assert.Throws<InvalidDataException>(() => _target.ExperiencePackages.Import(_package, true, false));
        Assert.Empty(_target.GetSnapshot().Scripts);
        Assert.False(File.Exists(_targetCache));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("invalid")]
    [InlineData("version")]
    public void InvalidExperience_DoesNotPreventScriptImport(string reason)
    {
        _source.ExperiencePackages.Export(_package, [_script.ScriptId], true);
        using (var archive = ZipFile.Open(_package, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry(reason == "invalid"
                ? "experience/" + Path.GetFileName(_sourceCache) : "experience/manifest.json");
            Assert.NotNull(entry);
            using var stream = entry.Open();
            var root = JsonNode.Parse(stream);
            Assert.NotNull(root);
            if (reason == "expired")
            {
                var item = root["Entries"]?[0];
                Assert.NotNull(item);
                item["UpdatedUtc"] = DateTimeOffset.UtcNow.AddDays(-61);
            }
            else if (reason == "invalid") root["Upgrades"] = JsonNode.Parse("""{"1:Top:0":[{"LastMiss":120,"Success":100}]}""");
            else root["Version"] = 2;
            stream.SetLength(0);
            stream.Position = 0;
            JsonSerializer.Serialize(stream, root);
        }
        var result = _target.ExperiencePackages.Import(_package, true, true);
        Assert.Equal(1, reason == "expired" ? result.Expired : result.Invalid);
        Assert.Single(_target.GetSnapshot().Scripts);
        Assert.False(File.Exists(_targetCache));
    }

    [Theory]
    [InlineData(AutoTaskKind.Collection)]
    [InlineData(AutoTaskKind.GoldBalloon)]
    [InlineData(AutoTaskKind.BlackBorder)]
    public void Subscription_OptionalExperience_RoundTripsWithBindings(AutoTaskKind kind)
    {
        var catalog = ManagedScriptSlotCatalogService.Instance;
        var slot = kind switch
        {
            AutoTaskKind.Collection => ManagedScriptSlotIdFactory.CreateCollectionSlotId("simple", GameMapType.DarkCastle),
            AutoTaskKind.GoldBalloon => ManagedScriptSlotIdFactory.CreateGoldBalloonSlotId(GameMapType.MonkeyMeadow),
            _ => ManagedScriptSlotIdFactory.CreateBlackBorderSlotId(GameMapType.MonkeyMeadow, StageDifficulty.Easy, StageMode.Standard)
        };
        _source.SetBinding(slot, _script.ScriptId);
        foreach (var include in new[] { false, true })
        {
            ExperienceImportResult? result;
            switch (kind)
            {
                case AutoTaskKind.Collection:
                    new CollectionScriptSubscriptionService(_source, catalog).Export(_package, include);
                    result = new CollectionScriptSubscriptionService(_target, catalog).Import(_package);
                    break;
                case AutoTaskKind.GoldBalloon:
                    new GoldBalloonScriptSubscriptionService(_source, catalog).Export(_package, include);
                    result = new GoldBalloonScriptSubscriptionService(_target, catalog).Import(_package);
                    break;
                default:
                    new BlackBorderScriptSubscriptionService(_source, catalog).Export(_package, new()
                    {
                        ExportType = BlackBorderSubscriptionExportType.SingleMap, Map = GameMapType.MonkeyMeadow
                    }, include);
                    result = new BlackBorderScriptSubscriptionService(_target, catalog).Import(_package);
                    break;
            }
            Assert.True(_target.TryResolveSlotBinding(slot, out var id, out _));
            Assert.Equal(_script.ScriptId, id);
            Assert.Equal(include, ScriptExperiencePackageService.HasExperience(_package));
            Assert.Equal(include, File.Exists(_targetCache));
            Assert.Equal(include ? 1 : 0, result?.Imported ?? 0);
        }
    }
}
