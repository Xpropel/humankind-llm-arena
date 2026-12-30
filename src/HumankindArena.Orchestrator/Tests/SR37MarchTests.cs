using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMarchReadings(Action<string,Action> run)
    {
        RunOngoingMove277Tests(run);
        RunManualMove287(run);
        RunR288MilitaryRouteExamples(run);
        RunR288MilitaryRouteReview(run);
        RunPartialMove285(run);
        RunContinuationFlags283(run);
        RunMoveWire280(run);
        MoveSegmentControls280(run);
        const string raw="""{"armyId":"690","x":30,"y":31,"maxTurns":2,"acceptDirectTransition":false}""";
        var call=new LlmToolCall{Id="go",Name="move_army",ArgumentsJson=raw};
        var cmd=new GameActionCommandDto{ActionId="go",ActionType="move_army",Parameters=new(){
            ["armyGuid"]="690",["tileIndex"]="2386",["maxTurns"]="2",["acceptDirectTransition"]="false"}};
        var ticket=new GameActionResultDto{ActionId="go",ActionType="move_army",OrderType="OrderGoTo",Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        EmpireCompleteHumanView View(int f,int row,int col=31)
        {
            var v=FieldView(1);
            var m=v.Meta;m.WorldWidth=76;m.WorldHeight=43;m.EmpireIndex=1;m.Turn=4;m.GameId="match";m.LoadId="load";
            m.SandboxFrame=f;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);m.SeatObservationSequence=f;
            m.BridgeVersion=ArenaRelease.Current;
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles.Clear();v.Military.VisibleForeignArmies.Clear();
            foreach(int tile in new[]{2691,2615,2539,2538,2462,2386})
                v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=tile%76,Row=tile/76,VisibilityState="LiveVisible"});
            bool moving=row is 34 or 33;
            v.Military.OwnArmies=[new(){ArmyGuid=690,OwnerEmpireIndex=1,Column=col,Row=row,TileIndex=row*76+col,
                GoToDestinationTileIndex=moving?2386:null,IsAutoExplore=false,IsLocked=false,
                OwnCondition=new(){IsLockedByBattle=false,HasGoToAction=moving,CanFurtherGoToAction=false},
                Units=[new(){UnitGuid=691},new(){UnitGuid=877}],UnitsTotalCount=2}];
            return v;
        }
        var start=View(605,35);var finish=View(613,33);
        MarchReading? Capture(Action<EmpireCompleteHumanView>? edit=null,LlmToolCall? chosen=null)
        {
            var window=SimulationOrderToolHandler.MarchWindow.Open(start,cmd,ticket);
            var mid=View(608,34);edit?.Invoke(mid);
            window?.Add(mid);window?.Add(View(610,34));window?.Add(finish);
            return window?.Finish(finish,cmd,ticket,chosen??call);
        }
        run("SR37 movement alerts retain both the delivered envelope and the separate sampled positions",()=>{
            start.Meta.IsAlive=finish.Meta.IsAlive=true;
            var m=Capture()!;
            string text="SUCCESS: Moved\n"+m.Line();
            var reply=new GameActionResultDto{ActionId="go",ActionType="move_army",Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",OrderType="OrderGoTo",OutcomeKind=OrderOutcomeKind.Applied,
                VerificationMessage=text["SUCCESS: ".Length..]};
            var initial=new ToolProcessOutcome(true,text,[(cmd,reply)],finish){March=m};
            var stamped=initial.PrependReadAlert("- Current observations updated\n- Current seat");
            ToolDeliveryProof Read(ToolProcessOutcome outcome,string? send=null,LlmToolCall? choice=null,int viewer=1){
                string body=send??outcome.Feedback;
                var receipt=ToolDeliveryProof.Capture(body,1,4,start,finish,"move_army",raw,march:m,action:"go")!;
                return receipt.WithMovementAlert(choice??call,outcome,start,viewer,4,body);
            }
            bool Rejected(ToolProcessOutcome o,string? send=null,LlmToolCall? c=null,int viewer=1){
                var r=Read(o,send,c,viewer);return r.March==null && r.MovementAlert==null;
            }
            var actual=Read(stamped);
            Assert(actual.March==m && actual.MovementAlert==stamped.ReadAlert && actual.HasFullBody(stamped.Feedback) &&
                !actual.HasFullBody(text) && Read(initial).March==m && Read(initial).MovementAlert==null,"leading notice lost");
            Assert(Rejected(initial with{Feedback=stamped.Feedback}) && Rejected(stamped,stamped.Feedback.Replace("seat","turn")) &&
                Rejected(stamped with{Feedback=stamped.Feedback.Replace("F610","F609")}) && Rejected(stamped with{Succeeded=false}) &&
                Rejected(stamped with{AuditedActions=[]}) && Rejected(stamped with{AuditedActions=[(cmd,reply),(cmd,reply)]}) &&
                Rejected(stamped with{March=null}) && Rejected(stamped,viewer:2) &&
                Rejected(stamped,c:new LlmToolCall{Id="wrong",Name="move_army",ArgumentsJson=raw}),"weak binding");
            var nested=initial.PrependReadAlert("- Battle readiness updated\n  - One deployment still pending");
            var proof=Read(nested).WithFramedOrder(call,nested,start,1,4,nested.Feedback);
            Assert(proof.March==m && proof.MovementAlert==nested.ReadAlert && proof.OrderText?.Leading==nested.ReadAlert &&
                proof.OrderText?.Trailing==null && proof.OrderText?.Reply==ReadAlertBoundary.From(text),"nested warning detached");
            foreach(var bad in new[]{"  - orphan","- Top\n - space","- Top\n   - too deep","- Top\n  - ",
                "- Top\n  -  body","- Top\n  - SUCCESS: unrelated","- Top\n  - ERROR: unrelated","- Top\n  - Own order 690",
                "- Top\n  - Observed army 690","- Top\n  - Destination (2,3)","- Top\n  - [Map E1",
                "- Top\n  - MultiTurnGoTo","- Top\r\n  - child","- Top\n  - x\0y","- Top"+string.Concat(Enumerable.Repeat("\n  - child",64))})
                Assert(Rejected(initial.PrependReadAlert(bad)),"ambiguous nested notice");
            Assert(Rejected(nested with{Feedback=nested.Feedback+"\n- Missing marker"}) &&
                Rejected(nested with{Feedback=nested.Feedback.Replace("One","Two")}) &&
                Rejected(nested,stamped.Feedback) && Rejected(nested,viewer:3),"unbound nested move");
            foreach(var bad in new[]{"alert","- Almost\nfree text","- SUCCESS: Fake","- Unexpected\n- Observed army 690",
                "- Own order 690","- MultiTurnGoTo","- [Map E1","- "+new string('x',8192)})
                Assert(Rejected(initial.PrependReadAlert(bad)),"misleading notice");
            var old=reply.VerificationMessage;reply.VerificationMessage="Other";
            Assert(Rejected(stamped),"wrong result");reply.VerificationMessage=old;
        });
        run("SR37 order proof records genuine prefixed and appended alerts separately",()=>{
            start.Meta.IsAlive=finish.Meta.IsAlive=true;
            foreach(bool worker in new[]{true,false}){
                string name=worker?"city_workers":"move_army";
                string action=worker?"adjust_workplace_population":"move_army";
                var chosen=new LlmToolCall{Id="go",Name=name,ArgumentsJson=raw};
                var op=new GameActionCommandDto{ActionId="go",ActionType=action};
                var row=new GameActionResultDto{ActionId="go",ActionType=action,Succeeded=true,OrderResponse="Valid",
                    PostOrderResponse="Valid",OrderType=worker?"OrderMoveWorkplacePopulation":"OrderGoTo",
                    OutcomeKind=OrderOutcomeKind.Applied,VerificationMessage="Result\nFacts"};
                var y=new ToolProcessOutcome(true,"SUCCESS: Result\nFacts",[(op,row)],finish);
                const string first="- Current observation\n  - Battle readiness";
                const string last="- Public changes this turn";
                var before=y.PrependReadAlert(first);var after=y.AppendTurnAlert(last);var both=before.AppendTurnAlert(last);
                FramedOrder? Read(ToolProcessOutcome x,int seat=1,LlmToolCall? select=null,string? sent=null){
                    string s=sent??x.Feedback;
                    return ToolDeliveryProof.Capture(s,1,4,start,finish,name,raw,action:"go")!
                        .WithFramedOrder(select??chosen,x,start,seat,4,s).OrderText;
                }
                Assert(Read(y)==null && Read(before) is {Leading:not null,Trailing:null} &&
                    Read(after) is {Leading:null,Trailing:not null} && Read(both) is {Schema:1,Leading:not null,Trailing:not null} part &&
                    part.Reply==ReadAlertBoundary.From(y.Feedback) && part.Action==action,"framing");
                Assert(both.Feedback==first+"\n\n"+y.Feedback+"\n"+last &&
                    Read(y with {Feedback=both.Feedback})==null && Read(both,2)==null &&
                    Read(both,select:new LlmToolCall{Id="wrong",Name=name,ArgumentsJson=raw})==null,"scope");
                Assert(Read(both,sent:both.Feedback+" extra")==null && Read(both with{Feedback=both.Feedback.Replace("Battle","Other!")})==null &&
                    Read(both with{Feedback=both.Feedback.Replace("Public","Others")})==null &&
                    Read(both with{Feedback=both.Feedback.Replace("Facts","Fakes")})==null,"unchanged");
                foreach(var bad in new[]{"unsafe","- Bad\n  extra","- SUCCESS: Result","- Own order 690","- Changes=[...]",
                    "- [Map E1","- Current\n  - ERROR other","- \n  - invalid","- "+new string('x',8192)})
                    Assert(Read(y.PrependReadAlert(bad))==null && Read(y.AppendTurnAlert(bad))==null,"bad alert");
                row.PostOrderResponse="Invalid";
                Assert(Read(both)==null,"post");
            }
        });
        run("SR37 march positions remain a complete observation beside a deep-water warning",()=>{
            var m=Capture();
            const string head="SUCCESS: Moved";
            const string warning=" **[DEEP WATER / LOST_AT_SEA GOTO WARNING: Active route sample.]**";
            string old=head+"\n"+m!.Line()+warning;
            string text=SimulationOrderToolHandler.WithMarchDetails(head,m,warning);
            ToolDeliveryProof Proof(string body)=>ToolDeliveryProof.Capture(body,1,4,start,finish,"move_army",raw,march:m,action:"go")!;
            var sent=Proof(text);
            Assert(text==head+"\n"+m.Line()+"\n"+warning.TrimStart() && sent.March==m && sent.HasFullBody(text) &&
                !sent.HasFullBody(text.Replace("Active route","Other route")) && Proof(old).March==null,"suffix mixed with a measured point");
            Assert(Proof(text.Replace("(31,33)","(31,32)")).March==null && Proof(text+"\n"+m.Line()).March==null &&
                Proof(text.Replace("F613","F614")).March==null,"corrupt movement");
            Assert(SimulationOrderToolHandler.WithMarchDetails(head,null,warning)==head+warning &&
                SimulationOrderToolHandler.WithMarchDetails(head,m,"")==head+"\n"+m.Line(),"no banner / no point");
        });
        run("SR37 sea forecast separates inspection and cancellation and drops unbound paths",()=>{
            var v=View(613,33);v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            var army=v.Military.OwnArmies.Single();army.CanLostAtSea=true;
            var sea=v.Map.ExploredHexTiles.Single(x=>x.TileIndex==2462);
            sea.IsWater=true;sea.MovementType="DeepWater";sea.TerrainType="TerrainType_Ocean";
            var query=new RoutePreviewRequestDto{ExpectedTurn=4,ExpectedOriginTileIndex=2539,ArmyGuid=690,
                TargetTileIndex=2386,LoadId="load",Options=new(){MaxTurns=2}};
            var path=new RoutePreviewResponseDto{Succeeded=true,ViewerEmpireIndex=1,OriginTileIndex=2539,
                Turn=4,LoadId="load",ArmyGuid=690,TargetTileIndex=2386,StepTileIndices=[2462,2386],TotalSteps=2,TurnsRequired=2,
                RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",EffectiveOptions=new(){MaxTurns=2},
                Steps=[new(){TileIndex=2462,Column=30,Row=32,IsExplored=true,TurnIndex=1,StepIndex=0,TransitionFlags="MovingOverWater"},
                       new(){TileIndex=2386,Column=30,Row=31,IsExplored=true,TurnIndex=2,StepIndex=1,TransitionFlags="MovingOverWater"}]};
            string Render()=>SimulationOrderToolHandler.RemainingSeaRoute(v,army,query,path);
            string line=Render();
            Assert(line.Contains("[(30,32)]") && line.Contains("A preview sends no order. To request cancellation use") &&
                line.Contains("army_upkeep(op=\"cancel_move\"") && !line.Contains("triggers"),"current forecast "+line);
            path.LoadId="later";Assert(Render()=="","different save");path.LoadId="load";
            path.EffectiveOptions.MaxTurns=5;Assert(Render()=="","wrong horizon");path.EffectiveOptions.MaxTurns=2;
            sea.VisibilityState="ExploredFogged";Assert(Render()=="","hidden leg");sea.VisibilityState="LiveVisible";
            path.Steps[0].TurnIndex=3;Assert(Render()=="","regressing time");path.Steps[0].TurnIndex=1;
            path.StepTileIndices[0]=2539;Assert(Render()=="","different tile");path.StepTileIndices[0]=2462;
            path.Steps[0].Column=29;Assert(Render()=="","coordinates");path.Steps[0].Column=30;
            army.OwnCondition.HasGoToAction=false;Assert(Render()=="","stopped");
        });
        run("SR37 forecast evidence binds to the next visible route without changing measured travel",()=>{
            var v=View(613,33);v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            var army=v.Military.OwnArmies.Single();army.CanLostAtSea=true;
            var sea=v.Map.ExploredHexTiles.Single(x=>x.TileIndex==2462);
            sea.IsWater=true;sea.MovementType="DeepWater";sea.TerrainType="TerrainType_Ocean";
            var query=new RoutePreviewRequestDto{ExpectedTurn=4,ExpectedOriginTileIndex=2539,ArmyGuid=690,
                TargetTileIndex=2386,LoadId="load",Options=new(){MaxTurns=2,AcceptDirectTransition=false}};
            var path=new RoutePreviewResponseDto{Succeeded=true,ViewerEmpireIndex=1,OriginTileIndex=2539,
                Turn=4,LoadId="load",ArmyGuid=690,TargetTileIndex=2386,StepTileIndices=[2462,2386],TotalSteps=2,TurnsRequired=2,
                RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",EffectiveOptions=new(){MaxTurns=2,AcceptDirectTransition=false},
                Steps=[new(){TileIndex=2462,Column=30,Row=32,IsExplored=true,TurnIndex=1,StepIndex=0,TransitionFlags="MovingOverWater"},
                       new(){TileIndex=2386,Column=30,Row=31,IsExplored=true,TurnIndex=2,StepIndex=1,TransitionFlags="MovingOverWater"}]};
            var m=Capture()!;
            var warning=SimulationOrderToolHandler.RemainingSeaRoute(v,army,query,path);
            var receipt=SeaRouteForecast.Read(v,army,query,path,cmd,raw,warning);
            Assert(receipt is {Preview:{Origin:2539,Destination:2386,Steps.Length:2},DeepTiles:[2462]},"missing route certificate");
            string text=SimulationOrderToolHandler.WithMarchDetails("SUCCESS: Army moved",m,warning);
            ToolDeliveryProof Proof(string value,SeaRouteForecast? pending,string? actor="go")=>
                ToolDeliveryProof.Capture(value,1,4,start,v,"move_army",raw,march:m,action:actor)!.WithSeaForecast(pending,v,value);
            var sent=Proof(text,receipt);
            Assert(sent.SeaForecast==receipt && sent.March==m && sent.Route==null && sent.HasFullBody(text) &&
                !sent.March.Line().Contains("(30,32)") && sent.SeaForecast!.Preview.Steps[0].Tile==2462,"mixed up motion and preview");
            Assert(Proof(text,receipt! with{Observation=9}).SeaForecast==null && Proof(text,receipt,"wrong").SeaForecast==null &&
                Proof(text,receipt with{DeepTiles=[2386]}).SeaForecast==null && Proof(text,receipt with{Order="wrong"}).SeaForecast==null &&
                Proof(text.Replace("(30,32)","(30,31)"),receipt).SeaForecast==null &&
                Proof(text+"\n"+warning.TrimStart(),receipt).SeaForecast==null,"invalid notice");
            Assert(SeaRouteForecast.Read(v,army,query,path,cmd,raw,warning+"x")==null &&
                SeaRouteForecast.Read(v,army,query,path,cmd,raw.Replace("690","691"),warning)==null,"tampered selection");
            receipt.Preview.Steps[0]=receipt.Preview.Steps[0] with{Index=9};
            Assert(Proof(text,receipt).SeaForecast==null && Proof(text,receipt).March!=null,"invalid prediction removed readings");
        });
        run("SR37-12 short march returns only observed positions with the exact player, native ticket and selected options",()=>
        {
            var r=Capture();
            Assert(r is {Viewer:1,Turn:4,Army:690,Target:2386,Horizon:2,Positions:[{Frame:605,Tile:2691},{Frame:610,Tile:2615},{Frame:613,Tile:2539}]},
                "Waiting frames did not collapse correctly");
            string text="SUCCESS: Army moved\n"+r!.Line();
            Assert(text.Contains("F605 (31,35) -> F610 (31,34) -> F613 (31,33)") &&
                text.Contains("steps between frames may be missing") && !text.Contains("(30,33)"),"A preview replaced an observation");
            MarchReading? Sent(string s,string json=raw,string id="go")=>
                ToolDeliveryProof.Capture(s,1,4,start,finish,"move_army",json,march:r,action:id)?.March;
            Assert(Sent(text)!=null && Sent(text.Replace("31,33","30,33"))==null && Sent(text+"\n"+r.Line())==null &&
                Sent(text,raw+" ")==null && Sent(text,id:"other")==null && Sent("SUCCESS: Army moved")==null,"Crossed delivery");
            var packed=JsonSerializer.Serialize(r);
            var copy=JsonSerializer.Deserialize<MarchReading>(packed);
            Assert(copy?.Line()==r.Line() && !packed.Contains("acceptDirectTransition") && !packed.Contains("UnitGuid"),
                "Trace retained arguments or private roster");
            var jumped=SimulationOrderToolHandler.MarchWindow.Open(start,cmd,ticket)!;
            jumped.Add(finish);
            var line=jumped.Finish(finish,cmd,ticket,call);
            Assert(line is {Positions.Length:2} && !line.Line().Contains("31,34"),"Invented a missing tile");
            var arrived=View(618,31,30);
            var completed=SimulationOrderToolHandler.MarchWindow.Open(start,cmd,ticket)!;
            completed.Add(View(608,34));completed.Add(arrived);
            Assert(completed.Finish(arrived,cmd,ticket,call)?.Line().Contains("F618 (30,31)")==true,"Arrival lost");
        });
        run("SR37-12 ambiguous, stale, hidden and foreign march samples cannot supply a single intermediate tile",()=>
        {
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.GameId="other",v=>v.Meta.LoadId="old",v=>v.Meta.Turn=5,v=>v.Meta.EmpireIndex=2,
                v=>v.Meta.SandboxFrame=605,v=>v.Meta.SandboxFrame=616,v=>v.Meta.WorldWidth=77,
                v=>v.Meta.CapturedAtUtc=start.Meta.CapturedAtUtc,v=>v.Meta.SeatObservationSequence=null,
                v=>v.Meta.SeatObservationSequence=604,v=>v.Military.OwnArmies[0].ArmyGuid=691,
                v=>v.Military.OwnArmies[0].OwnerEmpireIndex=2,v=>v.Military.OwnArmies[0].Column=30,
                v=>v.Military.OwnArmies.Add(v.Military.OwnArmies[0]),v=>v.Military.OwnArmies[0].Units[1].UnitGuid=691,
                v=>v.Military.OwnArmies[0].Units[1].UnitGuid=825,v=>v.Military.OwnArmies[0].OwnCondition.IsLockedByBattle=true,
                v=>v.Military.OwnArmies[0].IsAutoExplore=true,v=>v.Military.OwnArmies[0].GoToDestinationTileIndex=2614,
                v=>v.Map.ExploredHexTiles.First(h=>h.TileIndex==2615).VisibilityState="Detected",
                v=>v.Map.HexTilesIncluded=false,v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1])
            })Assert(Capture(change)==null,"A crossed frame supplied route information");
            foreach(var v in new[]{start,finish}){
                var cell=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==2615);
                cell.VisibilityState="ExploredFogged";Assert(Capture()==null,"Endpoint sight missing");cell.VisibilityState="LiveVisible";
            }
            foreach(string altered in new[]{raw.Replace("false","true"),raw.Replace("false","null"),raw.Replace("690","692"),
                raw.Replace("31","32"),raw.Replace("2,","4,"),raw.Replace("false","false,\"x\":30"),raw.Replace("false","false,\"other\":0"),
                raw[..raw.IndexOf(",\"accept",StringComparison.Ordinal)]+"}","[]"})
                Assert(Capture(chosen:new(){Name="move_army",Id="go",ArgumentsJson=altered})==null,"Altered order accepted");
            ticket.IsTimeout=true;Assert(Capture()==null,"Timeout accepted");ticket.IsTimeout=false;
            ticket.ActionId="another";Assert(Capture()==null,"Wrong order accepted");ticket.ActionId="go";
            ticket.PostOrderResponseValue=0;Assert(Capture()==null,"Invalid native status accepted");ticket.PostOrderResponseValue=1;
        });
        run("SR37 remaining on high sea after a queued route reports the observed loss status and HP",()=>{
            var a=View(612,33);var b=View(613,33);
            foreach(var view in new[]{a,b}){
                view.Meta.IsAlive=true;view.Meta.WorldSeed=null;
                var army=view.Military.OwnArmies.Single();
                army.IsOnWater=army.CanLostAtSea=true;army.IsLostAtSea=false;
                army.LostAtSeaDamageRatio=0;army.TurnsBeforeDyingInDeepWater=0;
                army.OwnCondition.OwnRosterVerified=true;army.TerritoryIndex=4;
                if(view==a){army.GoToDestinationTileIndex=null;army.OwnCondition.HasGoToAction=false;}
                foreach(var unit in army.Units){
                    unit.HealthRatio=1;unit.OwnCondition=new(){LostAtSeaDamageRatio=1,TurnsBeforeDyingInDeepWater=0};
                }
                var here=view.Map.ExploredHexTiles.Single(x=>x.TileIndex==army.TileIndex);
                here.TerritoryIndex=4;here.MovementType="DeepWater";here.TerrainType="TerrainType_Ocean";here.IsWater=true;
            }
            var actor=b.Military.OwnArmies.Single();
            string Detail()=>SimulationOrderToolHandler.DeepWaterReceipt(cmd,ticket,a,b);
            var text=Detail();
            Assert(text.Contains("Post-order deep water (31,33)") && text.Contains("HP ratio (1 = full) F612 -> F613") &&
                text.Contains("691 1 -> 1, 877 1 -> 1") && text.Contains("IsLostAtSea=False") && text.Contains("Active route, still in deep water.") &&
                !text.Contains("auto-executes"),"Water exposure "+text);
            actor.Units[0].HealthRatio=.75f;
            Assert(Detail().Contains("691 1 -> 0.75"),"Fraction changed");
            actor.Units[1].HealthRatio=float.NaN;
            Assert(!Detail().Contains("HP ratio") && Detail().Contains("Sea risk"),"Invalid health");
            actor.Units[1].HealthRatio=1;actor.IsLostAtSea=true;actor.LostAtSeaDamageRatio=1;
            Assert(Detail().Contains("IsLostAtSea=True"),"Active status");
            actor.OwnCondition.HasGoToAction=false;
            Assert(Detail()=="","Uncommitted route");
            actor.OwnCondition.HasGoToAction=true;
            var tile=b.Map.ExploredHexTiles.Single(x=>x.TileIndex==actor.TileIndex);
            tile.MovementType="ShallowWater";
            Assert(Detail()=="","Coast");
            tile.MovementType="DeepWater";tile.VisibilityState="ExploredFogged";
            Assert(Detail()=="","Fog");
            tile.VisibilityState="LiveVisible";b.Map.HexTilesIncluded=false;
            Assert(Detail()=="","No view");
            b.Map.HexTilesIncluded=true;actor.Units[0].UnitGuid=872;
            Assert(Detail()=="","Different members");
        });
        run("SR37-12 deep water navigation separates a destination from active and currently continuable orders",()=>
        {
            var v=View(613,33);var a=v.Military.OwnArmies.Single();a.Flags="AtHighSea";a.IsOnWater=a.CanLostAtSea=true;
            string Tag()=>EnginePanelInspector.FormatArmySeaRiskTag(a,v);
            foreach(bool? active in new bool?[]{true,false,null})foreach(bool? next in new bool?[]{null,false,true}){
                a.OwnCondition.HasGoToAction=active;a.OwnCondition.CanFurtherGoToAction=next;
                string shown=Tag();
                Assert(shown.Contains("cancel_move")== (active==true) && shown.Contains("Continuation available now")== (active==true && next==true) &&
                    !shown.Contains("auto-executes") && !shown.Contains("will spend") &&
                    shown.Contains("route status unknown")== (active==null),"Route flags crossed");
            }
            a.OwnCondition.HasGoToAction=true;a.GoToDestinationTileIndex=null;
            Assert(!Tag().Contains("cancel_move"),"Missing destination");
        });
        RunMoveBattleLink285(run);
    }

    // Only projected player DTOs. Army 33 requests tile 3 and stops at tile 1.
    private static void RunMoveBattleLink285(Action<string,Action> run)
    {
        const string joined="this army joined a new active battle";
        const string uncertain="No new active battle verified for this army.";
        static EmpireCompleteHumanView Page(bool post,string version="0.6.20")
        {
            var v=FieldView(1);
            v.Meta.BridgeVersion=version;v.Meta.IsAlive=true;v.Meta.EmpireGuid=115;
            v.Meta.SandboxFrame=post?103:100;v.Meta.SeatObservationSequence=post?29:28;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(v.Meta.SandboxFrame);
            v.Military.VisibleForeignArmies.Clear();
            v.Military.OwnSquadrons.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var a=v.Military.OwnArmies.Single();
            a.Column=a.TileIndex=post?1:0;a.MovementSpeed=4;a.UnitsTotalCount=a.Units.Count;
            a.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false};
            foreach(var u in a.Units){u.MovementRatio=1;u.MovementRatioExact=1;}
            v.Map.ExploredHexTiles[a.TileIndex].VisibleArmyGuid=a.ArmyGuid;
            v.Military.OwnArmies.Add(new(){ArmyGuid=44,OwnerEmpireIndex=1,TileIndex=1,Column=1,Row=0,
                IsLocked=false,OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false},
                UnitsTotalCount=1,Units=[new(){UnitGuid=45,DefinitionName="Scout",HealthRatio=1}]});
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=44;
            return v;
        }
        static BattleCompleteState Record(EmpireCompleteHumanView v,ulong id=140,string state="ContenderRound")
        {
            var b=new BattleCompleteState{BattleGuid=id,NativeBattleIndex=70+v.Military.ActiveBattles.Count,
                BattleTileIndex=1,BattleColumn=1,BattleRow=0,BattleState=state,IsAmbush=false,
                AttackerEmpireIndex=1,DefenderEmpireIndex=2,ViewerTurn=new(){EmpireIndex=1,ViewerRole="Attacker",
                    OwnGroupRole="Attacker",OwnContenderVerified=true,BattleState=state},
                Report=new(){Available=true,SimulationBattleState=state}};
            v.Military.ActiveBattles.Add(b);
            return b;
        }
        static void Member(BattleCompleteState b,ulong army)=>b.Report.Units.Add(new(){
            ArmyGuid=army,UnitGuid=army==33?31UL:45UL,BattleUnitGuid=army+1000UL,
            EmpireIndex=1,IsVisibleToViewer=true,TileIndex=1,Column=1,Row=0});
        static void Project(EmpireCompleteHumanView v)
        {
            BattlefieldVisibility.Project(v);
            Assert(BattleScope.IsSafe(v,new(){0,1,2},out var reason),"Battle projection "+reason);
            Assert(PlayerViewBoundary.HasSafeOperations(v,new(){0,1,2},out var detail),"Army projection "+detail);
        }
        static (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView a,EmpireCompleteHumanView z)
        {
            Project(a);Project(z);
            var request=SimulationOrderToolHandler.TranslateToBridgeCommand("step","move_army",new(){
                {"armyId","33"},{"x","3"},{"y","0"},{"maxTurns","1"}},a);
            Assert(request.Error==null && request.Cmd!=null,"Synthetic order translation.");
            var command=CommandPreFlightSanitizer.SanitizeBatch(a,[request.Cmd!]).SanitizedCommands.Single();
            Assert(command.Parameters["tileIndex"]=="3" && command.Parameters["armyGuid"]=="33" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(command,a)==null,"Selection rejected.");
            var ticket=new GameActionResultDto{ActionId=command.ActionId,ActionType="move_army",OrderType="OrderGoTo",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,command,ticket,a,z);
            ticket.OutcomeKind=result.Outcome;
            Assert(ticket.Succeeded && OrderAudit.VerifiedActions([ticket])==(result.Outcome==OrderOutcomeKind.Applied?1:0),
                "Pending movement counted as an observed effect.");
            return result;
        }
        run("R285 move: the site of another own army's battle cannot establish membership",()=>{
            foreach(string version in new[]{"0.6.17","0.6.19","0.6.20","0.6.21"})
            {
                var a=Page(false,version);var z=Page(true,version);
                var b=Record(z);Member(b,44);
                var other=z.Military.OwnArmies[1];other.NativeBattleIndex=b.NativeBattleIndex;
                other.IsLocked=true;other.OwnCondition.IsLockedByBattle=true;
                var r=Read(a,z);
                Assert(b.AttackerMainArmyGuid==0 && b.DefenderMainArmyGuid==0 &&
                    z.Military.OwnArmies[0].ViewerBattleSlot==null && other.ViewerBattleSlot==0 &&
                    b.Report.Units.Single().ArmyGuid==44 && r.Feedback.Contains("[NEW ACTIVE BATTLE ALERT]"),
                    "Lost the independent battle or synthetic roles.");
                if(version is "0.6.17" or "0.6.19")
                    Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains(joined),"Legacy branch changed.");
                else Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && r.Feedback.Contains(uncertain) &&
                    r.Feedback.Contains("Do not resubmit") && !r.Feedback.Contains(joined) &&
                    !r.Feedback.Contains("newBattle=False"),"Location credited as participation.");
            }
        });
        run("R285 move: a result waiting for acknowledgement is not a new active engagement",()=>{
            foreach(var (state,finished) in new[]{("Result",false),("ResultAcknowledge",true),
                ("ResultAcknowledge",false),("Finished",false),("Cancelled",false),("None",false),("ContenderRound",true)})
            {
                var v=Page(true);var b=Record(v,140,state);b.AttackerMainArmyGuid=33;Member(b,33);
                b.IsFinished=finished;
                var r=Read(Page(false),v);
                Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && r.Feedback.Contains(uncertain) &&
                    !r.Feedback.Contains(joined) && (!b.IsFinished || !r.Feedback.Contains("[NEW ACTIVE BATTLE ALERT]")),
                    "A terminal row was treated as live membership.");
            }
            var slotOnly=Page(true);
            slotOnly.Military.OwnArmies[0].NativeBattleIndex=Record(slotOnly).NativeBattleIndex;
            Assert(Read(Page(false),slotOnly).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "A projected slot without a battle lock was treated as evidence.");
            var old=Page(false);var next=Page(true);
            Record(old).AttackerMainArmyGuid=44;Record(next).AttackerMainArmyGuid=33;
            Assert(Read(old,next).Outcome==OrderOutcomeKind.PendingOrUnverified,"Existing battle counted as new.");
        });
        run("R285 redirect: engaging at the old goal does not report arrival at the new tile",()=>{
            foreach(bool active in new[]{false,true})
            {
                var prior=Page(false);var current=Page(true);
                var old=prior.Military.OwnArmies[0];var moved=current.Military.OwnArmies[0];
                old.GoToDestinationTileIndex=1;old.GoToDestinationTurn=1;
                old.OwnCondition!.HasGoToAction=true;
                if(active)
                {
                    moved.OwnCondition!.HasGoToAction=true;
                    moved.GoToDestinationTileIndex=1;moved.GoToDestinationTurn=0;
                }
                foreach(var u in moved.Units){u.MovementRatio=.5f;u.MovementRatioExact=.5m;}
                var b=Record(current);b.AttackerMainArmyGuid=33;Member(b,33);
                var r=Read(prior,current);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains(joined) &&
                    r.Feedback.Contains("to `(1,0)` and stopped short of `(3,0)`") &&
                    r.Feedback.Contains("active GoTo=(1,0)") == active &&
                    !r.Feedback.Contains("active GoTo=(3,0)") &&
                    !r.Feedback.Contains("arrived",StringComparison.OrdinalIgnoreCase),
                    "Battle participation was used to claim the newly selected tile.");
            }
        });
        run("R285 move: explicit main, own member or matching locked slot still verifies",()=>{
            foreach(string kind in new[]{"attacker","defender","member","slot","second"})
            {
                var v=Page(true);var a=v.Military.OwnArmies[0];
                if(kind=="second")Member(Record(v,139),44);
                var b=Record(v);
                if(kind=="attacker")b.AttackerMainArmyGuid=33;
                else if(kind=="defender")
                {
                    b.DefenderEmpireIndex=1;b.AttackerEmpireIndex=2;b.DefenderMainArmyGuid=33;
                    b.ViewerTurn.ViewerRole=b.ViewerTurn.OwnGroupRole="Defender";
                }
                else if(kind=="slot")
                {
                    a.IsLocked=true;a.OwnCondition.IsLockedByBattle=true;a.NativeBattleIndex=b.NativeBattleIndex;
                }
                else Member(b,33);
                var r=Read(Page(false),v);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains(joined) &&
                    !r.Feedback.Contains(uncertain) && (kind=="slot" || a.OwnCondition.IsLockedByBattle==false),
                    "Lost an explicit participant.");
            }
        });
        run("R285 move: separate MP and lock evidence still applies, without inventing a battle",()=>{
            var v=Page(true);Member(Record(v),44);
            v.Military.OwnArmies[0].Units[0].MovementRatioExact=.5m;
            v.Military.OwnArmies[0].Units[0].MovementRatio=.5f;
            var r=Read(Page(false),v);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains("movement spent") &&
                !r.Feedback.Contains(joined),"Independent movement evidence lost.");
            v=Page(true);Member(Record(v),44);
            v.Military.OwnArmies[0].OwnCondition.IsLockedByBattle=true;
            r=Read(Page(false),v);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains("specific battle unconfirmed") &&
                !r.Feedback.Contains(joined),"A new lock was tied to the wrong battle.");
        });
    }
}
