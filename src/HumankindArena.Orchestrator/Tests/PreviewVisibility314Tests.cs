using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class VisibilityProbe314
    {
        internal readonly EmpireCompleteHumanView Page=TacticalView();
        internal readonly LlmToolCall Call=new(){Name="view_panel",Id="synthetic-second"};
        internal readonly MatchManifestRecord Run;
        internal readonly ToolCallAuditLine Row;
        internal readonly List<LlmToolCall> History;
        internal ToolProcessOutcome Result;
        internal string Body="";
        internal int Slot=1;

        internal VisibilityProbe314(string sight="ExploredFogged",bool battle=false)
        {
            var m=Page.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.EmpireGuid=44;m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(8);
            m.SeatObservationSequence=19;m.ObservationSequence=81;
            Page.Military.OwnSquadrons=FieldView().Military.OwnSquadrons;
            if(!battle)Page.Military.ActiveBattles.Clear();
            else
            {
                var b=Page.Military.ActiveBattles.Single();
                b.ViewerBattleSlot=0;b.ArenaSize=3;b.Report.SimulationBattleState=b.BattleState;
                b.ViewerTurn.RequireManualBattles=true;b.ViewerTurn.OwnGroupRole="Attacker";
                b.ViewerTurn.OwnContenderVerified=true;
                b.Report.Units[0].ArmyGuid=71;
                b.BattleUnits[0].OwnBattleUnitGuid=b.Report.Units[0].BattleUnitGuid;
                foreach(var u in b.BattleUnits)
                {
                    u.State="Deployed";
                    u.DefinitionName=b.Report.Units.Single(r=>r.TileIndex==u.TileIndex).DefinitionName;
                }
            }
            if(sight=="Detected")Page.Map.ExploredHexTiles[3].VisibilityState=sight;
            // Detection overlaps live sight. The number of non-live Detected rows is zero or one.
            Page.Map.DetectedTileCount=2;
            PlayerViewBoundary.Check(Page,m.EmpireIndex,m.GameId,m.Turn);
            string selector=sight=="Unknown"?"nuclear:701:4,0":"nuclear:701:3,0";
            Call.ArgumentsJson=JsonSerializer.Serialize(new {tab="military",targetId=selector});
            var first=new LlmToolCall{Id="synthetic-first",Name=Call.Name,
                ArgumentsJson=Call.ArgumentsJson.Replace(":701:",":700:",StringComparison.Ordinal)};
            History=EmpireTurnToolSession.SanitizeToolCallsForHistory([first,Call]);
            Result=LiveCombatPreviewPanel.ReadAsync(Page,m.EmpireIndex,m.Turn,"military",selector,null,
                (_,_,_)=>throw new InvalidOperationException("Unexpected live query."),CancellationToken.None)
                .GetAwaiter().GetResult();
            Run=new(){Status="Running",GameId=m.GameId,LastLoadId=m.LoadId,PluginVersion=m.BridgeVersion,
                WorldWidth=m.WorldWidth,WorldHeight=m.WorldHeight,WorldWrap=m.WorldWrap,
                NumberOfMajorEmpires=m.NumberOfMajorEmpires};
            Row=new(){EmpireIndex=m.EmpireIndex,Turn=m.Turn,Round=3,ProviderCallSequence=8,
                ToolName=Call.Name,ToolCallId=Call.Id,ArgumentsJson=Call.ArgumentsJson,
                Succeeded=Result.Succeeded,TargetKey=Result.TargetKey,ErrorCode=Result.ErrorCode,
                Observation=PlayerOrderObservation.Capture(m.EmpireIndex,m.Turn,Page,Result)};
            Sign(Result.Feedback);
        }

        internal void Sign(string feedback)
        {
            Result=Result with {Feedback=feedback};
            Body=EmpireTurnToolSession.FramePlayerPanel(Call,Page,feedback);
            Row.Delivery=ToolDeliveryProof.Capture(Body,Row.EmpireIndex,Row.Turn,Page,Result.UpdatedView,
                Call.Name,Call.ArgumentsJson,action:Call.Id)!.WithPanelAlert(Call,Result,Page,Row.EmpireIndex,Row.Turn,Body);
        }

        internal void Arguments(string raw)=>History[Slot].ArgumentsJson=Row.ArgumentsJson=Call.ArgumentsJson=raw;
        internal ToolDeliveryProof Read()=>Row.Delivery!.WithPreviewVisibility(Run,Row,Call,Result,Page,Body,new(History),Slot);
    }

    private static void RunPreviewVisibility314Tests(Action<string,Action> run)
    {
        foreach(string sight in new[]{"ExploredFogged","Detected","Unknown"})
        run("PreviewVisibility314 exact local refusal with "+sight,()=>
        {
            foreach(bool battle in new[]{false,true})
            {
                var p=new VisibilityProbe314(sight,battle);
                var original=p.Row.Delivery!;
                string legacy=JsonSerializer.Serialize(original);
                var proof=p.Read();
                Assert(!p.Result.Succeeded && p.Result.AuditedActions.Count==0 && p.Row.Observation==null &&
                    p.Body.StartsWith(battle?"[Player view T":"[Panel input T",StringComparison.Ordinal) &&
                    proof.PreviewVisibility==new PreviewVisibilityReceipt(1,120,4,3,sight) &&
                    proof.HasFullBody(p.Body) && original==(proof with {PreviewVisibility=null}),
                    "An optional input observation altered the rejection, clocks or signed body.");
                string excerpt=JsonSerializer.Serialize(proof.PreviewVisibility);
                Assert(excerpt==$$"""{"Schema":1,"Total":120,"Explored":4,"Visible":3,"TargetSight":"{{sight}}"}""" &&
                    !legacy.Contains("PreviewVisibility") &&
                    JsonSerializer.Serialize(JsonSerializer.Deserialize<ToolDeliveryProof>(legacy))==legacy &&
                    JsonSerializer.Deserialize<ToolDeliveryProof>(JsonSerializer.Serialize(proof))==proof,
                    "Unexpected fields or incompatible serialization.");
            }
        });

        void Deny(string name,Action<VisibilityProbe314> change)
        {
            run("PreviewVisibility314 withhold on "+name,()=>
            {
                var p=new VisibilityProbe314("Detected");
                change(p);
                var proof=p.Read();
                Assert(proof.PreviewVisibility==null && ReferenceEquals(proof,p.Row.Delivery),
                    "A conflicting observation changed the original delivery.");
            });
        }
        Deny("another slot",p=>p.Slot=0);
        Deny("duplicate call id",p=>p.History[0].Id=p.Call.Id);
        Deny("same position with a different squadron",p=>p.History[1].ArgumentsJson=p.History[0].ArgumentsJson);
        Deny("different audit argument bytes",p=>p.Row.ArgumentsJson+=" ");
        Deny("duplicate argument",p=>p.Arguments(p.Call.ArgumentsJson.Insert(1,"\"tab\":\"military\",")));
        Deny("additional argument",p=>p.Arguments(p.Call.ArgumentsJson.Insert(1,"\"page\":1,")));
        Deny("another position",p=>p.Arguments(p.Call.ArgumentsJson.Replace("3,0","4,0")));
        Deny("outside the map",p=>p.Arguments(p.Call.ArgumentsJson.Replace("3,0","12,0")));
        Deny("another preview kind",p=>p.Arguments(p.Call.ArgumentsJson.Replace("nuclear:701","ransack_trade")));
        Deny("squadron owned by another seat",p=>p.Page.Military.OwnSquadrons[1].OwnerEmpireIndex=2);
        Deny("duplicate squadron",p=>p.Page.Military.OwnSquadrons.Add(p.Page.Military.OwnSquadrons[1]));
        Deny("wrong viewer",p=>p.Row.EmpireIndex++);
        Deny("wrong turn",p=>p.Row.Turn++);
        Deny("different game",p=>p.Run.GameId="other");
        Deny("reloaded game",p=>p.Run.LastLoadId="other");
        Deny("stale protocol",p=>p.Page.Meta.BridgeVersion="0.6.19");
        Deny("same frame, later seat observation",p=>p.Page.Meta.SeatObservationSequence++);
        Deny("later returned frame",p=>p.Row.Delivery=p.Row.Delivery! with {ReturnedFrame=p.Page.Meta.SandboxFrame+1});
        Deny("different returned observation",p=>p.Row.Delivery=p.Row.Delivery! with {ReturnedObservation=20});
        Deny("different returned timestamp",p=>p.Row.Delivery=p.Row.Delivery! with {ReturnedCapturedAtUtc=p.Page.Meta.CapturedAtUtc.AddTicks(1)});
        Deny("different page at equal clocks",p=>p.Result=p.Result with {UpdatedView=new VisibilityProbe314().Page});
        Deny("unavailable section",p=>p.Page.UnavailableSections.Add("Domain9.Military"));
        Deny("missing explored metadata",p=>p.Page.DiagnosticsWarnings.Add("Missing explored tile metadata. Map is incomplete."));
        Deny("compact map",p=>p.Page.Map.HexTilesIncluded=false);
        Deny("absent tile table",p=>p.Page.Map.ExploredHexTiles=null!);
        Deny("mismatched dimensions",p=>p.Page.Map.TotalWorldTiles++);
        Deny("missing requested row",p=>p.Page.Map.ExploredHexTiles.RemoveAt(3));
        Deny("duplicate unrelated tile",p=>p.Page.Map.ExploredHexTiles[1]=p.Page.Map.ExploredHexTiles[0]);
        Deny("misaligned tile",p=>p.Page.Map.ExploredHexTiles[3].Column++);
        Deny("unrecognized visibility",p=>p.Page.Map.ExploredHexTiles[0].VisibilityState="GodOmniscient");
        Deny("visible target",p=>{p.Page.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";p.Page.Map.VisibleTileCount++;});
        Deny("incorrect visible count",p=>p.Page.Map.VisibleTileCount--);
        Deny("no coverage count",p=>p.Page.Map.DetectedTileCount=null);
        Deny("too little detector coverage",p=>p.Page.Map.DetectedTileCount=0);
        Deny("too much detector coverage",p=>p.Page.Map.DetectedTileCount=5);
        Deny("different tool outcome",p=>p.Result=p.Result with {Succeeded=true});
        Deny("another error",p=>p.Result=p.Result with {ErrorCode="CombatPreviewUnavailable"});
        Deny("an attached order",p=>p.Result.AuditedActions.Add((new(),new())));
        Deny("a previously committed row",p=>p.Row.OrderRows=0);
        Deny("a signed read alert",p=>{p.Result=p.Result.PrependReadAlert("- Synthetic update");p.Sign(p.Result.Feedback);});
        Deny("extra suffix",p=>p.Sign(p.Result.Feedback+" Extra."));
        Deny("legacy reason",p=>p.Sign("ERROR [CombatPreviewOutOfScope]: Tile `3` is not live-visible in your current map view."));
        Deny("damaged signature",p=>p.Row.Delivery=p.Row.Delivery! with {BodySha256=new string('0',64)});
        Deny("appended text outside the hash",p=>p.Body+="\nExtra.");
        run("PreviewVisibility314 repeated use cannot retain another observation",()=>
        {
            var p=new VisibilityProbe314();
            p.Page.Map.DetectedTileCount=0;
            var first=p.Read();
            p.Row.Delivery=first;
            p.Page.Meta.SeatObservationSequence++;
            Assert(first.PreviewVisibility!=null && p.Read().PreviewVisibility==null,
                "A stale map reading survived a second capture.");
        });
    }
}
