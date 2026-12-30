using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArmyCursorDiplomacyTests(Action<string,Action> run)
    {
        const string diplomacy = "A separate diplomatic decision is required.";

        static string? Preview(string cursor, bool multi, string[] conditions, bool failed = false, bool fog = false)
        {
            var v = TacticalView(1);
            v.Meta.IsAlive = true;
            v.Meta.BridgeVersion = "0.6.20";
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies = [new() { ArmyGuid=11, OwnerEmpireIndex=1, TileIndex=0, Column=0, Row=0,
                UnitsTotalCount=2, Units=[new() { UnitGuid=4 }, new() { UnitGuid=7 }] }];
            v.Map.ExploredHexTiles[0].VisibleArmyGuid = 11;
            int target = multi ? 2 : 1;
            var args = new Dictionary<string,string> { ["armyId"]="11", ["units"]="7", ["cursor"]=cursor,
                ["x"]=multi ? "2" : "1", ["y"]="0" };
            if (cursor == "Transfer")
            {
                v.Military.OwnArmies.Add(new() { ArmyGuid=12, OwnerEmpireIndex=1, TileIndex=target,
                    Column=target, Row=0, UnitsTotalCount=1, Units=[new() { UnitGuid=8 }] });
                v.Map.ExploredHexTiles[target].VisibleArmyGuid = 12;
                args["targetArmyId"] = "12";
            }
            var error = ArmyCursorCommands.Read(args,v,false,out var q);
            if (error != null || q == null) throw new InvalidOperationException("Invalid test cursor. " + error);

            static EngineFlags Flags(string type, params string[] names) => new() {
                EnumType=type, Names=names, MaskHex=names.Length switch { 0=>"0x0", 1=>"0x1", _=>"0x3" } };
            var answer = new ArmyCursorAnswer {
                Selection=q, Frame=v.Meta.SandboxFrame, RequestStatus="Completed", PathResult="Success",
                ForcedAction=cursor=="Transfer" ? "Transfer" : "None", ActionAtPosition=cursor,
                Conditions=[Flags("PathArmyActionConditionFlags",conditions)],
                ArmyFailures=[Flags("ArmyActionFailureFlags_Part1"),Flags("ArmyActionFailureFlags_Part2")],
                PathFailures=[Flags("PathArmyActionFailureFlags")],
                Steps=[new() { Tile=1, TurnIndex=1, Transition="None" }]
            };
            if (multi) answer.Steps.Add(new() { Tile=2, TurnIndex=1, Transition="None" });
            if (failed) answer.ArmyFailures[1] = Flags("ArmyActionFailureFlags_Part2","CannotUseAbilityAtSea");
            if (fog) v.Map.ExploredHexTiles[target].VisibilityState = "ExploredFogged";
            return ArmyCursorCommands.Describe(v,q,answer);
        }

        foreach (var cursor in new[] { "Move", "Transfer" })
        {
            run($"Army cursor diplomacy: {cursor} checks war before single-step guidance", () =>
            {
                foreach (string[] flags in new[] { new[] { "NeedToDeclareWar" },
                                                   new[] { "WillBreakSiege", "NeedToDeclareWar" } })
                {
                    var text = Preview(cursor,false,flags);
                    Assert(text != null && text.Contains("PathArmyActionConditionFlags=" + string.Join("|",flags)) &&
                        text.Contains("Preview only. No order posted.") && text.EndsWith(diplomacy,StringComparison.Ordinal) &&
                        !text.Contains("army_transfer") && !text.Contains("army_cursor_order"),
                        "A single step bypassed the diplomatic decision or lost the preview flags.");
                }
            });
            run($"Army cursor diplomacy: {cursor} retains direct action and separate validation", () =>
            {
                string action = cursor=="Move" ? "split" : "merge";
                var text = Preview(cursor,false,[]);
                Assert(text != null && text.Contains("Preview only. No order posted.") &&
                    text.Contains($"Use army_transfer for a direct {action}. The game must validate the order.") &&
                    !text.Contains("army_cursor_order") && !text.Contains(diplomacy),
                    "The normal direct action lost its validation warning or changed operation.");
            });
            run($"Army cursor diplomacy: {cursor} keeps multi-step conditions", () =>
            {
                var allowed = Preview(cursor,true,["WillBreakSiege"]);
                var gated = Preview(cursor,true,["NeedToDeclareWar"]);
                Assert(allowed != null && allowed.Contains("army_cursor_order") &&
                    allowed.Contains("acceptConditions=\"WillBreakSiege\"") && !allowed.Contains("army_transfer") &&
                    gated != null && gated.EndsWith(diplomacy,StringComparison.Ordinal) &&
                    !gated.Contains("army_cursor_order") && !gated.Contains("army_transfer"),
                    "A combined order lost its conditions or bypassed the war decision.");
            });
            run($"Army cursor diplomacy: {cursor} requires visible and successful checks", () =>
            {
                var denied = Preview(cursor,false,["NeedToDeclareWar"],failed:true);
                Assert(denied != null && denied.Contains("CannotUseAbilityAtSea") &&
                    !denied.Contains(diplomacy) && !denied.Contains("army_transfer") &&
                    !denied.Contains("army_cursor_order") && Preview(cursor,false,["NeedToDeclareWar"],fog:true)==null,
                    "An invalid or hidden cursor supplied action guidance.");
            });
        }
    }
}
