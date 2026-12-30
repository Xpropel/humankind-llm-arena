using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunReserveArguments297Tests(Action<string,Action> run, Func<EmpireCompleteHumanView> fixture)
    {
        EmpireCompleteHumanView Page()
        {
            var v=fixture();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsAlive=true;
            v.Meta.EmpireGuid=33;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.RequireManualBattles=true;
            return v;
        }

        static JsonElement Parameters(EmpireCompleteHumanView view)
        {
            var palette=EmpireTurnToolSession.PlayerPalette(view,new HashSet<string>(),manual:true,replies:false);
            int at=palette.ActiveToolNames.IndexOf("battle_command");
            Assert(at>=0,"Missing participant battle.");
            return JsonSerializer.SerializeToElement(palette.OpenAiTools[at]).GetProperty("function").GetProperty("parameters");
        }

        static string UnitNote(JsonElement p)=>p.GetProperty("properties").GetProperty("battleUnitId").GetProperty("description").GetString()!;
        static bool OffersDeploy(JsonElement p)=>p.GetProperty("properties").GetProperty("action").GetProperty("enum")
            .EnumerateArray().Any(e=>e.GetString()==TacticalRules.Deploy);

        run("R297 deployment names the reserve argument only while offered",()=>
        {
            var original=JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition);
            var page=Page();
            var p=Parameters(page);
            string note=UnitNote(p);
            Assert(OffersDeploy(p)&&note.Contains("deploy_reserve")&&note.Contains("Required")&&note.Contains("without x/y")&&
                !note.Contains("103")&&note.Length<80,"Reserve ID guidance missing, overlong or actor-specific.");
            var required=p.GetProperty("required").EnumerateArray().Select(e=>e.GetString()).ToArray();
            Assert(required.Length==2&&required.Contains("battleId")&&required.Contains("action")&&
                !p.GetProperty("properties").GetProperty("battleUnitId").TryGetProperty("enum",out _),
                "Unit selection became compulsory for phase orders or constrained to one queue.");
            foreach(var q in page.Military.ActiveBattles.Single().ViewerTurn.OwnReserves)q.EntryAvailable=false;
            var locked=Parameters(page);
            Assert(!OffersDeploy(locked)&&!UnitNote(locked).Contains("deploy_reserve")&&
                JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition)==original,
                "Live text contaminated a later menu or the shared definition.");
        });

        run("R297 reserve selection distinguishes an omitted ID from an invalid target",()=>
        {
            var page=Page();
            var args=new Dictionary<string,string>{{"battleId","99"},{"action",TacticalRules.Deploy}};
            (string? Error, GameActionCommandDto? Cmd) Choose()=>
                SimulationOrderToolHandler.TranslateToBridgeCommand("reserve","battle_command",args,page);
            foreach(string? key in new string?[]{null,"0"," ", "-7", "abc"})
            {
                if(key!=null)args["battleUnitId"]=key;
                var missing=Choose();
                if(key==" ")
                {
                    Assert(missing.Cmd==null && missing.Error?.Contains("[EmptyMilitaryArgument]")==true,
                        "The shared military validation lost the explicit blank argument.");
                    continue;
                }
                Assert(missing.Cmd==null&&missing.Error is {} error&&error.StartsWith("ERROR [MissingBattleUnitId]")&&
                    error.Contains("deploy_reserve")&&error.Contains("battleUnitId")&&error.Contains("Omit x/y")&&
                    !error.Contains("103")&&error.Length<=150,"Missing reserve identity was not handled locally.");
            }
            args["battleUnitId"]="103";
            var ok=Choose();
            Assert(ok.Error==null && ok.Cmd is {ActionType:"battle_tactical"} cmd&&
                cmd.Parameters["operation"]==TacticalRules.Deploy&&cmd.Parameters["battleUnitGuid"]=="103"&&
                TacticalGuard.Resolve(page,cmd.Parameters)?.Unit==103,"A valid reserve did not bind.");
            args["x"]="1";
            Assert(Choose() is {Cmd:null,Error:{} e}&&e.Contains("UnexpectedBattleCell"),"An irrelevant cell reached reserve entry.");
            args.Remove("x");
            args["battleUnitId"]="88";
            Assert(Choose().Cmd==null,"An on-map actor joined a reserve queue.");
            args.Remove("battleUnitId");
            args["action"]=TacticalRules.Move;
            Assert(Choose() is {Cmd:null,Error:{} noActor}&&noActor.Contains("MissingBattleUnitId")&&
                !noActor.Contains("deploy_reserve"),"A different order received reserve advice.");
        });

        run("R297 reserve inspection keeps the selected actor and the live entry permission",()=>
        {
            var v=Page();
            string? Read()=>BattleObservation.Describe(v,99,103,-1);
            Assert(Read() is {} s&&s.Contains("battleUnitId=103")&&s.Contains("3/3")&&s.Contains("deploy_reserve")&&
                s.Contains("omit x/y")&&!s.Contains("battleUnitId=111"),"The reserve tip lost its selected unit.");
            foreach(bool? state in new bool?[]{false,null})
            {
                v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0].EntryAvailable=state;
                Assert(Read()?.Contains("deploy_reserve")!=true,"An unknown or closed entry was recommended.");
            }
        });
    }
}
