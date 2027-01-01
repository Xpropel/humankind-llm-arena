using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void DeploymentDiscovery292Tests(Action<string,Action> run)
    {
        const string note=" | Map markers may omit your units. See battle:99:roster.";
        const string fallback="ERROR [BattleCellUnavailable] Use a current deployed, movable unit during your own round. "+
            "Refresh the battle roster. No preview requested. No order sent.";
        static EmpireCompleteHumanView Current()
        {
            var v=TacticalView();
            v.Meta.IsAlive=true;v.Meta.BridgeVersion="0.6.20";v.Meta.WorldSeed=null;
            v.Meta.SeatObservationSequence=12;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            var b=v.Military.ActiveBattles.Single();
            b.NativeBattleIndex=null;b.ViewerBattleSlot=0;b.ArenaSize=4;
            b.ViewerTurn.OwnContenderVerified=true;b.ViewerTurn.OwnGroupRole="Attacker";
            b.Report.SimulationBattleState=b.BattleState;
            return v;
        }
        static EmpireCompleteHumanView Placement(int pins=1,bool defender=true)
        {
            var v=Current();var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState="Deployment";
            b.CurrentRound=b.Report.RoundCount=-1;
            if (defender)
            {
                b.AttackerEmpireIndex=b.Report.AttackerEmpireIndex=2;
                b.DefenderEmpireIndex=b.Report.DefenderEmpireIndex=1;
                t.ViewerRole=t.OwnGroupRole="Defender";
            }
            t.RequireManualBattles=true;t.AutoDeploy=false;t.DeploymentReady=false;
            t.ViewerDeploymentTiles=[0,1,2,3];t.BattleSightOnly=[3];
            b.Report.Units.RemoveAt(1);
            b.Report.Units.Add(new(){EmpireIndex=1,BattleUnitGuid=89,UnitGuid=45,TileIndex=3,Column=3,Row=0,
                BattleUnitState="Deployed",IsVisibleToViewer=true,DefinitionName="test",ViewerTurn=new()});
            b.BattleUnits.Clear();
            foreach(var u in b.Report.Units.Take(pins))
                b.BattleUnits.Add(new(){EmpireIndex=1,OwnBattleUnitGuid=u.BattleUnitGuid,TileIndex=u.TileIndex,
                    Column=u.Column,Row=u.Row,State="Deployed",IsVisibleToViewer=true,BattleSightOnly=u.TileIndex==3});
            return v;
        }
        static ToolProcessOutcome NoReads(EmpireCompleteHumanView v,string key="battle:99:unit:88:moves",
            int seat=1,int turn=127,string? page=null)=>
            LiveBattleCellPanel.ReadAsync(v,seat,turn,key,page,(_,_)=>throw new InvalidOperationException("Unexpected preview."),
                default).GetAwaiter().GetResult();

        run("R292 deployment discovery distinguishes pins from the current own roster",()=>{
            foreach(bool defender in new[]{true,false})
            foreach(int count in new[]{0,1})
            {
                var v=Placement(count,defender);var b=v.Military.ActiveBattles.Single();
                string suffix=EnginePanelInspector.FormatBattleReportPromptSuffix(b,1);
                Assert(suffix.Contains("VisibleUnits=2/") && suffix.Length+note.Length<=342,"Report lost or too long.");
                foreach(bool full in new[]{true,false})
                {
                    string telemetry=EnginePanelInspector.FormatBattleTelemetryLine(b,v,full);
                    Assert(telemetry.EndsWith(note,StringComparison.Ordinal) &&
                        (telemetry.Contains("VisibleUnits=[")== (count==1)) && !telemetry.Contains("[bu=89]") &&
                        !telemetry.Contains("(3,0)"),"Missing cue or fabricated pin.");
                }
                var gate=MandatoryDecisionService.EvaluateAll(v).Single(i=>i.Category=="ActiveBattle");
                Assert(gate.IsHardEngineLock && gate.DetailedGatePrompt.EndsWith(note+suffix,StringComparison.Ordinal) &&
                    !gate.ShortPromptLine.Contains(note),"Changed the wrong part of the battle gate.");
                string roster=EnginePanelInspector.InspectPanel(v,"military","battle:99:roster");
                Assert(roster.Contains("88@(0,0) 89@(3,0)") && roster.Contains("battleUnitId=89") &&
                    !roster.Contains(":moves") && b.BattleUnits.Count==count && !TacticalRules.VisibleOpponents(v,b).Any() &&
                    TacticalRules.Select(v,99,88,3,TacticalRules.Move)==null &&
                    TacticalRules.Select(v,99,88,3,TacticalRules.Swap)?.Target=="own:89","Roster or target authority changed.");
            }
        });
        run("R292 deployment discovery requires a bound incomplete set of own markers",()=>{
            void Absent(EmpireCompleteHumanView v,string why)=>
                Assert(!EnginePanelInspector.FormatBattleTelemetryLine(v.Military.ActiveBattles[0],v).Contains(note),why);
            Absent(Placement(2),"Complete markers.");
            for(int i=0;i<18;i++)
            {
                var v=Placement();var b=v.Military.ActiveBattles.Single();var u=b.Report.Units[1];
                switch(i)
                {
                    case 0:v.Meta.BridgeVersion="0.6.17";break;
                    case 1:v.Meta.SeatObservationSequence=null;break;
                    case 2:b.ViewerBattleSlot=null;break;
                    case 3:b.NativeBattleIndex=0;break;
                    case 4:b.Report.RoundCount=2;break;
                    case 5:b.ViewerTurn.OwnContenderVerified=null;break;
                    case 6:b.ViewerTurn.AutoDeploy=true;break;
                    case 7:b.ViewerTurn.DeploymentReady=true;break;
                    case 8:b.Report.Warnings.Add(BattleReportReadings.PartialRoster);break;
                    case 9:u.UnitGuid=44;break;
                    case 10:u.BattleUnitGuid=88;break;
                    case 11:u.IsVisibleToViewer=false;break;
                    case 12:u.EmpireIndex=2;break;
                    case 13:b.BattleUnits[0].OwnBattleUnitGuid=null;break;
                    case 14:b.BattleUnits[0].OwnBattleUnitGuid=89;break;
                    case 15:u.Column=1;break;
                    case 16:u.IsUndeployed=true;u.BattleUnitState="Reserve";break;
                    case 17:v.Military.ActiveBattles.Add(b);break;
                }
                Absent(v,"Unbound telemetry "+i);
            }
        });
        run("R292 deployment discovery gives the original report priority within its character limit",()=>{
            var v=Placement();var b=v.Military.ActiveBattles.Single();
            b.Report.MaximumRoundPerTurn=12;b.Report.SupportRosterAvailable=true;b.Report.SupportRosterComplete=false;
            b.Report.WaitingForThirdPartyReinforcement=true;b.Report.IsAmbush=true;
            b.Reinforcements.Add(new(){EmpireIndex=1,IsVisibleToViewer=true,OwnCandidate=true,IsThirdParty=true});
            string original=EnginePanelInspector.FormatBattleReportPromptSuffix(b,1);
            string line=EnginePanelInspector.FormatBattleTelemetryLine(b,v);
            Assert(original.Length<=342 && original.Length+note.Length>342 && !line.Contains(note) &&
                EnginePanelInspector.FormatBattleReportPromptSuffix(b,1)==original,"Displaced or shortened battle facts.");
        });
        run("R292 deployment discovery redirects the combat move page to one placement cursor",()=>{
            foreach(bool large in new[]{false,true})
            {
                var v=Placement(0);var b=v.Military.ActiveBattles.Single();var own=b.Report.Units[1];
                if(large)b.BattleGuid=own.BattleUnitGuid=ulong.MaxValue;
                string actor=$"battle:{b.BattleGuid}:unit:{own.BattleUnitGuid}";
                var denied=NoReads(v,actor+":moves",page:large?"1":null);
                Assert(!denied.Succeeded && denied.ErrorCode=="BattleCellUnavailable" && denied.AuditedActions.Count==0 &&
                    denied.Feedback.Length<=fallback.Length && denied.Feedback==
                    $"ERROR [BattleCellUnavailable] Deployment: use {actor} for placement. No preview requested. No order sent.",
                    "Missing or overlong placement recovery.");
                int reads=0;
                var ok=LiveBattleCellPanel.ReadAsync(v,1,127,actor,null,(q,_)=>{
                    reads++;
                    Assert(q.Phase=="Deployment" && q.Viewer==1 && q.Unit==own.BattleUnitGuid && q.From==3 &&
                        q.To==-1 && q.BattleGuid==b.BattleGuid,"Wrong actor or target.");
                    return Task.FromResult<BattleCellResult?>(new(){Selection=q,Succeeded=true,SandboxFrame=332,Reachable=[1]});
                },default).GetAwaiter().GetResult();
                Assert(ok.Succeeded && reads==1 && ok.AuditedActions.Count==0 &&
                    ok.Feedback.Contains("Visible deployment area.") && !ok.Feedback.Contains(":moves"),
                    "Suggested selector did not lead to the player's placement cursor.");
            }
        });
        run("R292 deployment discovery preserves the original rejection on unbound or legacy requests",()=>{
            for(int i=0;i<17;i++)
            {
                var v=Placement();var b=v.Military.ActiveBattles.Single();
                switch(i)
                {
                    case 0:v.Meta.LoadId="";break;
                    case 1:v.Meta.BridgeVersion="0.6.17";break;
                    case 2:v.Meta.SeatObservationSequence=0;break;
                    case 3:v.Meta.CapturedAtUtc=default;break;
                    case 4:v.UnavailableSections.Add("Map");break;
                    case 5:b.Report.Units[0].EmpireIndex=2;break;
                    case 6:b.ViewerTurn.PlayerControlEnabled=false;break;
                    case 7:b.ViewerTurn.ForceAIControl=true;break;
                    case 8:b.ViewerTurn.DeploymentReady=true;break;
                    case 9:b.ViewerBattleSlot=1;break;
                    case 10:b.Report.Units[1].BattleUnitGuid=88;break;
                    case 11:b.Report.Units[1].UnitGuid=44;break;
                    case 12:b.Report.Units[0].Column=5;break;
                    case 13:b.Report.Units[0].IsVisibleToViewer=false;break;
                    case 14:b.Report.RoundCount=1;break;
                    case 15:b.ViewerTurn.AutoDeploy=true;break;
                    case 16:v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                }
                Assert(NoReads(v).Feedback==fallback,"Unbound placement suggestion "+i);
            }
            var plain=Placement();
            Assert(NoReads(plain,seat:2).Feedback==fallback && NoReads(plain,turn:126).Feedback==fallback &&
                NoReads(plain,page:"bad").Feedback==fallback && NoReads(plain,"battle:99:unit:44:moves").Feedback==fallback &&
                NoReads(plain,"battle:99:unit:88:targets").Feedback.Contains("(reason=deployment_only)"),
                "Routing, unit identity or existing targets guidance changed.");
        });
        run("R292 deployment discovery never sends a placement selection to combat targets",()=>{
            var v=Placement();
            var missing=NoReads(v,"battle:99:unit:88:1:0:via:2:0");
            Assert(!missing.Succeeded && missing.ErrorCode=="BattleCellUnavailable" && missing.AuditedActions.Count==0 &&
                missing.Feedback.Contains("battle:99:roster for placement.") &&
                missing.Feedback.Contains("(reason=selection_unconfirmed)") && !missing.Feedback.Contains(":targets") &&
                missing.Feedback.EndsWith("No preview requested. No order sent.",StringComparison.Ordinal),
                "Unconfirmed placement redirected to attacks.");
            var hidden=NoReads(v,"battle:99:unit:88:1:0:via:4:0");
            Assert(!hidden.Succeeded && hidden.Feedback.Contains("(reason=cell_not_visible)") &&
                !hidden.Feedback.Contains("roster for placement"),"Unknown sight became a visible selection.");
        });
        run("R292 deployment discovery keeps the ordinary combat cursor and target advice",()=>{
            var v=Current();var b=v.Military.ActiveBattles.Single();int reads=0;
            b.ArenaSize=4;b.ViewerTurn.OwnGroupRole="Attacker";
            var moves=LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:moves",null,(q,_)=>{
                reads++;
                return Task.FromResult<BattleCellResult?>(q.To<0?
                    new(){Selection=q,Succeeded=true,SandboxFrame=332,Reachable=[1]}:
                    new(){Selection=q,Succeeded=true,SandboxFrame=332,Action=TacticalRules.Move,Path=[q.To]});
            },default).GetAwaiter().GetResult();
            Assert(reads==2 && moves.Succeeded && moves.Feedback.Contains("Confirmed moves 1/1") &&
                NoReads(v,"battle:99:unit:88:1:0:via:2:0").Feedback.Contains("battle:99:targets.") &&
                !EnginePanelInspector.FormatBattleTelemetryLine(b,v).Contains(note),"Combat advice changed.");
        });
        run("R314 deployment keeps highlights in the acting seat's combat round",()=>{
            var page=Batch2BaseView(1);
            page.Meta.BridgeVersion="0.6.20";
            Assert(Batch2Prompt(page).Contains(":around` for highlights only during your ContenderRound"),
                "The compact reference omitted the highlight phase.");
            foreach(bool defender in new[]{true,false})
            {
                var v=Placement(defender:defender);
                var result=LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:around",null,
                    (_,_)=>throw new InvalidOperationException("Unexpected deployment cursor."),default,
                    highlights:(_,_)=>throw new InvalidOperationException("Unexpected deployment highlights."))
                    .GetAwaiter().GetResult();
                Assert(!result.Succeeded && result.ErrorCode=="BattleCellUnavailable" && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains("(reason=deployment_only)") &&
                    result.Feedback.Contains("battle:99:unit:88 for this unit's placement options") &&
                    result.Feedback.EndsWith("No preview requested. No order sent.",StringComparison.Ordinal),
                    "A highlight request suggested a combat preview in deployment.");
                var duplicate=NoReads(v,"battle:99:battle:99:unit:88:around");
                Assert(duplicate.ErrorCode=="InvalidBattleSelector" &&
                    duplicate.Feedback.Contains(":around only during your ContenderRound."),
                    "The syntax example lost the highlight phase.");
            }
        });

        const string incomplete="(reason=approach_batch_unconfirmed)";
        const string unconfirmed="exact approach unconfirmed";
        static ToolProcessOutcome Approaches(Func<IReadOnlyList<BattleCellRequest>,BattleCellResult?[]?> reply)
        {
            var v=Current();
            var b=v.Military.ActiveBattles.Single();
            int[] edges=[2,3,13,15,26,27];
            b.ArenaSize=8;
            b.Report.Units[1].TileIndex=b.BattleUnits[1].TileIndex=14;
            b.Report.Units[1].Row=b.BattleUnits[1].Row=1;
            b.ViewerTurn.VisibleArenaTiles=[0,14,..edges];
            v.Map.ExploredHexTiles.Clear();
            foreach(int tile in b.ViewerTurn.VisibleArenaTiles)
                v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=tile%12,Row=tile/12,VisibilityState="LiveVisible"});
            v.Map.ExploredTileCount=v.Map.VisibleTileCount=v.Map.ExploredHexTiles.Count;
            var target=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==14);
            foreach(int tile in edges)target.Neighbors.Add(new(){TileIndex=tile,Column=tile%12,Row=tile/12});
            int calls=0;
            var result=LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:2:1:approaches",null,
                (_,_)=>throw new InvalidOperationException("Unexpected single-cell retry."),default,inspectBatch:(rows,_)=>{
                    calls++;
                    Assert(rows.Select(q=>q.PenultimateTileIndex).SequenceEqual(edges.Select(i=>(int?)i)),
                        "Unexpected approach selection.");
                    return Task.FromResult(reply(rows));
                }).GetAwaiter().GetResult();
            Assert(calls==1 && result.AuditedActions.Count==0 && result.Feedback.Contains("visible melee approaches 1/1") &&
                result.Feedback.EndsWith("No order sent.",StringComparison.Ordinal),"Unexpected cursor or order count.");
            return result;
        }
        run("R314 approach lists distinguish a missing or short batch from individual unknowns",()=>{
            foreach(int? count in new int?[]{null,0,5,7})
            {
                var result=Approaches(rows=>count is int n ? Enumerable.Repeat<BattleCellResult?>(
                    new(){Selection=rows[0],SandboxFrame=332,ActorRestriction="TooFar"},n).ToArray() : null);
                Assert(!result.Succeeded && result.ErrorCode=="BattleCellUnavailable" &&
                    result.Feedback.Contains(incomplete) && result.Feedback.Contains("Ordinary moves were not checked.") &&
                    !result.Feedback.Contains("via (") && !result.Feedback.Contains("out of range") &&
                    !result.Feedback.Contains(unconfirmed),"An incomplete batch supplied per-cell evidence.");
            }
            var empty=Approaches(rows=>new BattleCellResult?[rows.Count]);
            Assert(!empty.Succeeded && empty.ErrorCode=="BattleCellUnavailable" &&
                !empty.Feedback.Contains(incomplete) && empty.Feedback.Contains("No exact approach confirmed.") &&
                empty.Feedback.Split(unconfirmed,StringSplitOptions.None).Length==7,
                "A complete six-slot reply was treated as an incomplete batch.");
        });
        run("R314 approaches isolate wrong selections and preserve verified restrictions",()=>{
            var result=Approaches(rows=>{
                var replies=new BattleCellResult?[rows.Count];
                replies[0]=new(){Selection=rows[1],SandboxFrame=332,ActorRestriction="TooFar"};
                replies[1]=new(){Selection=rows[1],SandboxFrame=332,ActorRestriction="TooFar"};
                replies[2]=new(){Selection=rows[2],SandboxFrame=331,ActorRestriction="TooFar"};
                return replies;
            });
            Assert(result.Succeeded && !result.Feedback.Contains(incomplete) &&
                result.Feedback.Contains("via (3,0) The visible target is out of range for this action.") &&
                result.Feedback.Split(unconfirmed,StringSplitOptions.None).Length==6 &&
                !result.Feedback.Contains("penultimateTileIndex="),"A restriction was lost or offered as a move.");

            var single=Current();
            single.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=1,Column=1,Row=0});
            single.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=3,Column=3,Row=0});
            int reads=0;
            var one=LiveBattleCellPanel.ReadAsync(single,1,127,"battle:99:unit:88:2:0:approaches",null,(q,_)=>{
                reads++;
                Assert(q.PenultimateTileIndex==1,"A fogged approach reached the cursor.");
                return Task.FromResult<BattleCellResult?>(null);
            },default,inspectBatch:(_,_)=>throw new InvalidOperationException("Unexpected batch for one approach."))
                .GetAwaiter().GetResult();
            Assert(reads==1 && !one.Succeeded && one.AuditedActions.Count==0 && !one.Feedback.Contains(incomplete) &&
                one.Feedback.Contains(unconfirmed) && !one.Feedback.Contains("(3,0)"),"Single-cell failure changed scope.");
        });
        BattleTurnPause293Tests(run);
    }
}
