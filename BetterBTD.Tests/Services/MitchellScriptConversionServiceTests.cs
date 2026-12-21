using BetterBTD.Core.ScriptExecution.Handlers;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.MyScripts;
using Xunit;

namespace BetterBTD.Tests.Services;

public sealed class MitchellScriptConversionServiceTests
{
    [Fact]
    public void Convert_BasicScript_MapsCoordinatesHeroTowersUpgradesStartAndSell()
    {
        const string script = """
            P1 = (400, 300)
            P2 = (500, 200)
            p_mk(Dart, P1)
            p_mk(Heroes, P2)
            start(2)
            lv_up(2, P1)
            lv_mid(1, P1)
            lv_down(3, P1)
            sell(P1)
            end()
            """;

        var result = MitchellScriptConversionService.Instance.Convert(script, HeroType.Sauda);

        Assert.False(result.IsNoPlay);
        Assert.Equal(0, result.UnsupportedCommandCount);
        Assert.Empty(result.Warnings);
        Assert.Equal(2, result.Document.MonkeyObjects.Count);

        var dartObject = result.Document.MonkeyObjects[0];
        Assert.Equal("DartMonkey:1", dartObject.ObjectId);
        Assert.Equal("Tower:DartMonkey", dartObject.SelectionCode);

        var heroObject = result.Document.MonkeyObjects[1];
        Assert.Equal("Hero:Sauda:1", heroObject.ObjectId);
        Assert.Equal("Hero:Sauda", heroObject.SelectionCode);

        var instructions = result.Document.Instructions;
        Assert.Equal(8, instructions.Count);

        Assert.Equal(ScriptCommandType.PlaceMonkey.ToString(), instructions[0].CommandType);
        Assert.Equal(600.0, instructions[0].PositionX);
        Assert.Equal(450.0, instructions[0].PositionY);
        Assert.Equal(dartObject.BindingId, instructions[0].MonkeyBindingId);

        Assert.Equal(ScriptCommandType.PlaceMonkey.ToString(), instructions[1].CommandType);
        Assert.Equal(750.0, instructions[1].PositionX);
        Assert.Equal(300.0, instructions[1].PositionY);
        Assert.Equal(heroObject.BindingId, instructions[1].MonkeyBindingId);

        Assert.Equal(ScriptCommandType.NextRound.ToString(), instructions[2].CommandType);
        Assert.Equal("PlayFastForward", instructions[2].NextRoundAction);
        Assert.Equal(ScriptCommandType.NextRound.ToString(), instructions[3].CommandType);
        Assert.Equal("PlayFastForward", instructions[3].NextRoundAction);

        Assert.Equal(ScriptCommandType.UpgradeMonkey.ToString(), instructions[4].CommandType);
        Assert.Equal(UpgradePathType.Top.ToString(), instructions[4].UpgradePath);
        Assert.Equal(2, instructions[4].UpgradeCount);
        Assert.Equal(dartObject.BindingId, instructions[4].TargetMonkeyBindingId);

        Assert.Equal(UpgradePathType.Middle.ToString(), instructions[5].UpgradePath);
        Assert.Equal(1, instructions[5].UpgradeCount);

        Assert.Equal(UpgradePathType.Bottom.ToString(), instructions[6].UpgradePath);
        Assert.Equal(3, instructions[6].UpgradeCount);

        Assert.Equal(ScriptCommandType.SellMonkey.ToString(), instructions[7].CommandType);
        Assert.Equal(dartObject.BindingId, instructions[7].TargetMonkeyBindingId);
    }

    [Fact]
    public void Convert_ReusedPointAfterSell_CreatesDistinctMonkeyObject()
    {
        const string script = """
            P1 = (100, 200)
            p_mk(Dart, P1)
            sell(P1)
            p_mk(Dart, P1)
            lv_up(1, P1)
            """;

        var result = MitchellScriptConversionService.Instance.Convert(script, HeroType.Quincy);

        Assert.Equal(2, result.Document.MonkeyObjects.Count);
        var first = result.Document.MonkeyObjects[0];
        var second = result.Document.MonkeyObjects[1];
        Assert.NotEqual(first.BindingId, second.BindingId);
        Assert.Equal("DartMonkey:1", first.ObjectId);
        Assert.Equal("DartMonkey:2", second.ObjectId);

        var upgrade = result.Document.Instructions[^1];
        Assert.Equal(ScriptCommandType.UpgradeMonkey.ToString(), upgrade.CommandType);
        Assert.Equal(second.BindingId, upgrade.TargetMonkeyBindingId);
        Assert.Equal("DartMonkey:2", upgrade.TargetMonkeyObjectId);
    }

    [Fact]
    public void Convert_WaitsTargetingAbilitiesAutoStartShopBarrierClick_MapAccurately()
    {
        const string script = """
            P1 = (200, 100)
            p_mk(Wizard, P1)
            wait_round(40, 1.5)
            wait_round(50, 0)
            wait_money(2200, 0.5)
            sleep(.5)
            sleep(0.8）
            c_t(5, P1)
            c_tt(100, 200, P1)
            beast_change(P1, 1)
            beast_change(P1, 2, 300, 400)
            skill(1)
            skill(2, 400, 200)
            hero_shop(7, 120, 340)
            hero_shop() #关闭商店
            auto_start(False)
            auto_start(True)
            barrier(500, 300)
            click(600, 400, 2)
            """;

        var result = MitchellScriptConversionService.Instance.Convert(script, HeroType.Geraldo);

        Assert.Equal(0, result.UnsupportedCommandCount);
        Assert.Single(result.Warnings); // full-width parenthesis warning

        var instructions = result.Document.Instructions;
        // PlaceMonkey + (wait_round + extra wait) + wait_round + (wait_money + extra wait) + sleep + sleep
        // + c_t(3) + c_t(2) + c_tt + beast_change(1) + beast_change(2,xy) + skill(1) + skill(2,xy)
        // + hero_shop(7,xy) + auto_start(F) + auto_start(T) + barrier + click = 20
        Assert.Equal(20, instructions.Count);

        Assert.Equal(WaitModeType.Round.ToString(), instructions[1].WaitMode);
        Assert.Equal(40, instructions[1].WaitRoundCount);
        Assert.Equal(WaitModeType.Time.ToString(), instructions[2].WaitMode);
        Assert.Equal(1500, instructions[2].WaitTimeMilliseconds);

        Assert.Equal(WaitModeType.Round.ToString(), instructions[3].WaitMode);
        Assert.Equal(50, instructions[3].WaitRoundCount);

        Assert.Equal(WaitModeType.Gold.ToString(), instructions[4].WaitMode);
        Assert.Equal(2200, instructions[4].WaitGoldAmount);
        Assert.Equal(WaitModeType.Time.ToString(), instructions[5].WaitMode);
        Assert.Equal(500, instructions[5].WaitTimeMilliseconds);

        Assert.Equal(500, instructions[6].WaitTimeMilliseconds);
        Assert.Equal(800, instructions[7].WaitTimeMilliseconds);

        Assert.Equal(ScriptCommandType.SwitchMonkeyTarget.ToString(), instructions[8].CommandType);
        Assert.Equal(SwitchDirectionType.Right.ToString(), instructions[8].SwitchDirection);
        Assert.Equal(3, instructions[8].SwitchCount);
        Assert.Equal(2, instructions[9].SwitchCount);

        Assert.Equal(ScriptCommandType.SetMonkeyAbility.ToString(), instructions[10].CommandType);
        Assert.Equal(MonkeyAbilityType.Ability1.ToString(), instructions[10].SelectedAbility);
        Assert.True(instructions[10].RequiresAbilityCoordinate);
        Assert.Equal(150.0, instructions[10].AbilityCoordinateX);
        Assert.Equal(300.0, instructions[10].AbilityCoordinateY);

        Assert.Equal(MonkeyAbilityType.Ability1.ToString(), instructions[11].SelectedAbility);
        Assert.False(instructions[11].RequiresAbilityCoordinate);

        Assert.Equal(MonkeyAbilityType.Ability2.ToString(), instructions[12].SelectedAbility);
        Assert.True(instructions[12].RequiresAbilityCoordinate);
        Assert.Equal(450.0, instructions[12].AbilityCoordinateX);
        Assert.Equal(600.0, instructions[12].AbilityCoordinateY);

        Assert.Equal("ActivatedAbility1", instructions[13].SelectedActivatedAbility);
        Assert.False(instructions[13].RequiresAbilityCoordinate);
        Assert.Equal("ActivatedAbility2", instructions[14].SelectedActivatedAbility);
        Assert.True(instructions[14].RequiresAbilityCoordinate);
        Assert.Equal(600.0, instructions[14].AbilityCoordinateX);
        Assert.Equal(300.0, instructions[14].AbilityCoordinateY);

        Assert.Equal(ScriptCommandType.PlaceHeroInventory.ToString(), instructions[15].CommandType);
        Assert.Equal("Inventory7", instructions[15].SelectedInventoryItem);
        Assert.True(instructions[15].RequiresAbilityCoordinate);
        Assert.Equal(180.0, instructions[15].PositionX);
        Assert.Equal(510.0, instructions[15].PositionY);

        Assert.Equal(ScriptCommandType.ToggleAutoStart.ToString(), instructions[16].CommandType);
        Assert.Equal(AutoStartStateType.Disabled.ToString(), instructions[16].AutoStartState);
        Assert.Equal(AutoStartStateType.Enabled.ToString(), instructions[17].AutoStartState);

        Assert.Equal(ScriptCommandType.RemoveObstacle.ToString(), instructions[18].CommandType);
        Assert.Equal(750.0, instructions[18].PositionX);
        Assert.Equal(450.0, instructions[18].PositionY);
        Assert.Equal(0, instructions[18].ObstaclePrice);

        Assert.Equal(ScriptCommandType.MouseClick.ToString(), instructions[19].CommandType);
        Assert.Equal(900.0, instructions[19].PositionX);
        Assert.Equal(600.0, instructions[19].PositionY);
        Assert.Equal(2, instructions[19].ClickCount);
    }

    [Fact]
    public void Convert_DynamicPointsAndUnsupportedCommands_OnlyWarnsForUnsupportedCommands()
    {
        const string script = """
            P1 = (100, 200),(300, 400)
            P2 = (500, 500)
            p_mk(Super, P1)
            c_t_s(2, P1)
            tower_skill(1, P1)
            close_skill()
            move_to(473, 346)
            lv_up(1, P2)
            """;

        var result = MitchellScriptConversionService.Instance.Convert(script, HeroType.Benjamin);

        Assert.Equal(5, result.UnsupportedCommandCount);
        Assert.Equal(5, result.Warnings.Count);

        var place = result.Document.Instructions[0];
        Assert.Equal(ScriptCommandType.PlaceMonkey.ToString(), place.CommandType);
        Assert.Equal(150.0, place.PositionX);
        Assert.Equal(300.0, place.PositionY);

        Assert.Equal(new PlacementCoordinate(450, 600), Assert.Single(place.AdditionalCoordinates ?? []));

        for (var i = 1; i < result.Document.Instructions.Count; i++)
        {
            Assert.Equal(ScriptCommandType.Comment.ToString(), result.Document.Instructions[i].CommandType);
            Assert.StartsWith("[未适配指令]", result.Document.Instructions[i].CommentContent);
        }
    }

    [Fact]
    public void Convert_SanctuaryImpoppable_PreservesRepeatedRemaindersAndPlacementBindings()
    {
        const string script = """
            P1=(658,176),(561,198),(465,176),(561,198)
            P2=(603,166),(506,188),(410,166),(506,188)
            p_mk(Heroes,P1)
            p_mk(Druid,P2)
            wait_round(11, 1)
            lv_mid(3,P2)
            """;

        var result = MitchellScriptConversionService.Instance.Convert(
            script, HeroType.Etienne, GameMapType.Sanctuary);

        Assert.Empty(result.Warnings);
        var instructions = result.Document.Instructions;
        Assert.Equal(841.5, instructions[0].PositionX);
        Assert.Equal(297, instructions[0].PositionY);
        Assert.Equal(new PlacementCoordinate[] { new(987, 264), new(841.5, 297), new(697.5, 264) },
            instructions[0].AdditionalCoordinates);
        Assert.Equal(new PlacementCoordinate[] { new(904.5, 249), new(759, 282), new(615, 249) },
            instructions[1].AdditionalCoordinates);
        Assert.Equal(new System.Windows.Point(904.5, 249), ScriptInstructionHandlerSupport.CoordinateForRound(instructions[1], 5));
        Assert.Equal(new System.Windows.Point(615, 249), ScriptInstructionHandlerSupport.CoordinateForRound(instructions[1], 11));
        Assert.Equal(new System.Windows.Point(759, 282), ScriptInstructionHandlerSupport.CoordinateForRound(instructions[1], 16));
        Assert.Equal(instructions[1].MonkeyBindingId, instructions[^1].TargetMonkeyBindingId);
    }

    [Fact]
    public void Convert_ExcessivePeriod_DoesNotReusePreviousPoint()
    {
        var points = string.Join(",", Enumerable.Repeat("(1,2)", ScriptDocumentFormat.MaxCoordinatePeriod + 1));
        var result = MitchellScriptConversionService.Instance.Convert(
            $"P1=(3,4)\nP1={points}\np_mk(Druid,P1)", HeroType.Etienne);

        Assert.Equal(1, result.UnsupportedCommandCount);
        Assert.Equal(ScriptCommandType.Comment.ToString(), Assert.Single(result.Document.Instructions).CommandType);
    }

    [Fact]
    public void Convert_NoPlay_SetsIsNoPlayFlag()
    {
        var result = MitchellScriptConversionService.Instance.Convert("noplay()", HeroType.Quincy);

        Assert.True(result.IsNoPlay);
        Assert.Empty(result.Document.Instructions);
        Assert.Single(result.Warnings);
    }
}
