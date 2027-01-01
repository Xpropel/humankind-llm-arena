using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDetectedPath314Tests(Action<string,Action> run,Func<EmpireCompleteHumanView> scout)
    {
        const string action="move_army",key="synthetic-move";
        const string denial="A complete player route could not be confirmed. No order sent.";
        const string label=" Your input map marked (3,0) Detected, outside live sight.";
        const string guide=" Check range:33:2 for visible waypoints. The missing path status does not establish a blocker or travel time. "+
            "Only you can choose a new destination or search horizon. No automatic retry.";
        const string prefix=" You selected maxTurns=2.";
        EmpireCompleteHumanView Page()
        {
            var v=scout();
            v.Meta.ObservationSequence=81;
            v.Military.OwnArmies.Single().OwnCondition=new(){OwnRosterVerified=true};
            v.Map.ExploredHexTiles[3].VisibilityState="Detected";
            v.Map.DetectedTileCount=1;
            return v;
        }
        static GameActionCommandDto Order()=>new(){ActionType=action,ActionId=key,Parameters=new()
            {["armyGuid"]="33",["tileIndex"]="3",["maxTurns"]="2"}};
        static GameActionResultDto Reject()=>new(){ActionId=key,ActionType=action,Succeeded=false,IsTimeout=false,
            OrderResponse="PlayerPathUnavailable",OutcomeKind=OrderOutcomeKind.Failed,Message=denial};
        static string Read(EmpireCompleteHumanView v,GameActionCommandDto? cmd=null,GameActionResultDto? r=null)=>
            SimulationOrderToolHandler.PathFailureDetail(cmd??Order(),r??Reject(),v);

        run("R314 move menu splits dependent moves without limiting independent orders",()=>{
            var v=Page();
            var menu=SessionQuotaMenu.Show(EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),true,false),
                new Dictionary<string,int>());
            var fn=JsonSerializer.SerializeToElement(menu.OpenAiTools[menu.ActiveToolNames.IndexOf(action)]).GetProperty("function");
            var spec=TurnToolCatalog.AllSpecs[action];
            var description=fn.GetProperty("description").GetString()!;
            Assert(description.Contains("Split dependent moves across replies.") &&
                description.Contains("Check tile, GoTo, MP.") &&
                spec.ShortDescription.Length<="Move whole army. Check position, active GoTo and remaining MP after movement.".Length &&
                spec.Cardinality==ToolCardinalityKind.RepeatableEditable && !spec.UsesExtraQuota &&
                spec.RequiredParameters.SequenceEqual(new[]{"armyId","x","y","maxTurns"}) &&
                fn.GetProperty("parameters").GetProperty("properties").GetProperty("maxTurns")
                    .GetProperty("description").GetString()!.Contains("range:<armyId>:1, then map_route") &&
                !EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),true,true).ActiveToolNames.Contains(action),
                "The ordinary split guidance changed the command, quota, read advice or wake permission.");
        });

        run("R314 move detected input preserves the denial and the original selection",()=>{
            var v=Page();var cmd=Order();var ticket=Reject();
            string expected=prefix+$" Own army 33 at (0,0) on input F{v.Meta.SandboxFrame}."+label+guide;
            var frozen=JsonSerializer.Serialize(new{cmd,ticket});
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null &&
                Read(v,cmd,ticket)==expected && frozen==JsonSerializer.Serialize(new{cmd,ticket}),
                "The input label changed the command, the original receipt or permission.");
            var goal=v.Map.ExploredHexTiles[3];
            goal.TerrainType="SyntheticTerrain";goal.DistrictName="SyntheticDistrict";goal.NodeFlags="CannotClimbFortification";
            goal.IsWater=true;goal.VisibleArmyGuid=900;
            v.Map.DetectedTileCount=3; // Detection can overlap live sight.
            Assert(Read(v)==expected,"A non-live destination exposed map contents or changed the explanation.");
        });
        run("R314 move keeps fog, visible and absent targets separate",()=>{
            var v=Page();var map=v.Map;
            map.DetectedTileCount=0;
            map.ExploredHexTiles[3].VisibilityState="ExploredFogged";
            Assert(Read(v)==prefix+$" Own army 33 at (0,0) on input F{v.Meta.SandboxFrame}."+
                " Your input map showed (3,0) outside live sight (`OutsideLiveSight`)."+guide,"Fog wording changed.");
            map.ExploredHexTiles[3].VisibilityState="LiveVisible";map.VisibleTileCount++;
            Assert(Read(v).Contains("Both origin and destination (3,0) are LiveVisible") && !Read(v).Contains(label),
                "A visible point was relabeled.");
            map.ExploredHexTiles.RemoveAt(3);map.ExploredTileCount--;map.VisibleTileCount--;
            Assert(Read(v).Contains("Requested (3,0) is absent from this input's explored cells.") &&
                !Read(v).Contains(label),"An absent point was treated as detected.");
        });
        foreach(string kind in new[]{"legacy","seat","load","seats","time","offset","global","ready","partial",
            "unit-owner","roster","source","army-duplicate","goal-duplicate","coords","size","seen","visible",
            "missing-count","zero-count","high-count","unknown","wrong-action","extra","alias","busy","invalid",
            "status","posted","native","timeout","success","rechecked","other-ticket","flags","submitted","text"})
            run("R314 move withholds detection on "+kind,()=>{
                var v=Page();var m=v.Meta;var map=v.Map;var a=v.Military.OwnArmies.Single();
                var cmd=Order();var r=Reject();
                switch(kind){
                    case "legacy":m.BridgeVersion="0.6.19";break;
                    case "seat":m.EmpireIndex=2;break;
                    case "load":m.LoadId="";break;
                    case "seats":m.SeatObservationSequence=0;break;
                    case "time":m.CapturedAtUtc=default;break;
                    case "offset":m.CapturedAtUtc=m.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1));break;
                    case "global":m.ObservationSequence=0;break;
                    case "ready":m.IsReady=true;break;
                    case "partial":v.UnavailableSections.Add("Domain9.Military");break;
                    case "unit-owner":a.OwnerEmpireIndex=3;break;
                    case "roster":a.OwnCondition.OwnRosterVerified=false;break;
                    case "source":map.ExploredHexTiles[0].VisibleArmyGuid=0;break;
                    case "army-duplicate":v.Military.OwnArmies.Add(a);break;
                    case "goal-duplicate":map.ExploredHexTiles.Add(map.ExploredHexTiles[3]);map.ExploredTileCount++;break;
                    case "coords":map.ExploredHexTiles[3].Column=5;break;
                    case "size":map.TotalWorldTiles++;break;
                    case "seen":map.ExploredTileCount++;break;
                    case "visible":map.VisibleTileCount--;break;
                    case "missing-count":map.DetectedTileCount=null;break;
                    case "zero-count":map.DetectedTileCount=0;break;
                    case "high-count":map.DetectedTileCount=5;break;
                    case "unknown":map.ExploredHexTiles[3].VisibilityState="Sensor";break;
                    case "wrong-action":cmd.ActionId="other";break;
                    case "extra":cmd.Parameters["acceptDirectTransition"]="false";break;
                    case "alias":cmd.Parameters["tileIndex"]="03";break;
                    case "busy":r.Message="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent.";break;
                    case "invalid":r.OrderResponse="Invalid";break;
                    case "status":r.PathResultStatus="Fail";break;
                    case "posted":r.PostOrderResponseValue=2;break;
                    case "native":r.OrderType="OrderGoTo";break;
                    case "timeout":r.IsTimeout=true;break;
                    case "success":r.Succeeded=true;break;
                    case "rechecked":r.ValidationFrame=m.SandboxFrame;break;
                    case "other-ticket":r.ActionId="other";break;
                    case "flags":r.EngineFailureFlags=["Synthetic"];break;
                    case "submitted":r.SubmittedTargetTile=3;break;
                    case "text":r.Message+="?";break;
                }
                string text=Read(v,cmd,r);
                Assert(!text.Contains("Detected") && !text.Contains("Your input map marked") &&
                    (kind!="legacy" || text==prefix+guide),"Unbound visibility claim on "+kind);
            });
    }
}
