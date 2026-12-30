using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunApproach11Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Sample(int seat=1)
        {
            var v=FieldView(seat);
            v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=1,Column=1,Row=0});
            v.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=3,Column=3,Row=0});
            return v;
        }
        static Dictionary<string,string> Args(bool? option=null)
        {
            var args=new Dictionary<string,string>{{"armyId","33"},{"targetArmyId","500"},{"maxTurns","2"}};
            if(option.HasValue)args["acceptHostileAtDestination"]=option.Value?"true":"false";
            return args;
        }
        static BattlePreviewDto Failure(EmpireCompleteHumanView v,bool? effective=false,int? via=null)
        {
            var m=v.Meta;
            return JsonSerializer.Deserialize<BattlePreviewDto>(JsonSerializer.Serialize(new
            {
                ViewerEmpireIndex=m.EmpireIndex,AttackerEmpireIndex=m.EmpireIndex,AttackerArmyGuid=33,
                AttackerTileIndex=0,DefenderEmpireIndex=(m.EmpireIndex+1)%4,DefenderKind="Army",DefenderGuid=500,
                BattleTileIndex=2,BattleColumn=2,BattleRow=0,m.Turn,m.LoadId,m.GameId,
                RequestStatus="Completed",PathResultStatus="Fail",UnavailableReason="ApproachFail",
                ApproachStatus=FieldApproachStatus.NoPath,EffectiveApproach=effective.HasValue?
                    new RouteOptions{MaxTurns=2,AcceptHostileAtDestination=effective,ForcedPenultimateTile=via}:null,
                Message="Approach path failed with native PathResultStatus=Fail."
            }))!;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,Dictionary<string,string> args,BattlePreviewDto reply)
        {
            var http=new ScriptedObservations();http.Add(reply);
            using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new ArenaMatchConfig(),bridge,null!,null!);
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="one",Name="battle_preview"},
                TurnToolCatalog.AllSpecs["battle_preview"],args,v,default).GetAwaiter().GetResult();
            Assert(http.Requests.Count==1 && http.Requests[0].StartsWith("POST ") &&
                http.Requests[0].EndsWith("/battle-preview") && result.AuditedActions.Count==0,
                "A preview substituted another request or issued an order.");
            return result;
        }

        Run("R283 a failed visible approach and NotAdjacent cannot recommend an unchanged direct preview",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                var v=Sample(seat);var r=Failure(v);
                r.TargetSelector="targetArmyId";r.ApproachPreviewStatus="Fail";r.ApproachFailureReason="ApproachFail";
                r.DirectPreviewStatus="NotAdjacent";r.AttackerIsAdjacent=false;
                r.DirectPreviewMessage="Attacker is not adjacent to the target tile for a direct preview without movement. No order sent.";
                var failed=Read(v,Args(),r);
                Assert(!failed.Succeeded && failed.ErrorCode=="BattlePreviewUnavailable" &&
                    failed.Feedback.Contains("PathResultStatus=Fail") && failed.Feedback.Contains("maxTurns=2") &&
                    failed.Feedback.Contains("[DirectEngagementPreview] Status=NotAdjacent") &&
                    failed.Feedback.Contains("A direct preview requires adjacency.") &&
                    !failed.Feedback.Contains("omit all route fields",StringComparison.OrdinalIgnoreCase) &&
                    failed.Feedback.Contains("GoToOrderValid=unverified") && failed.Feedback.Contains("No order sent."),
                    "The reported path failure became an immediately available direct route.");
                var city=Args();city.Remove("targetArmyId");city["targetCityId"]="1315";
                r.TargetSelector="targetCityId";r.DefenderKind="MainBorough";r.EffectiveApproach=null;
                var generic=Read(v,city,r);
                Assert(!generic.Succeeded && generic.Feedback.Contains("A direct preview requires adjacency.") &&
                    !generic.Feedback.Contains("omit all route fields",StringComparison.OrdinalIgnoreCase),
                    "An unbound city approach recommended an unchanged direct request.");
            }
        });
        Run("R283 the direct result survives a failed or withheld route without authorizing an order",()=>
        {
            foreach(bool withheld in new[]{true,false})
            foreach(string direct in new[]{"EngineInvalid","Finished","Confirmed","Stale","Unavailable"})
            {
                var v=Sample();var r=Failure(v);
                v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;v.Map.ExploredHexTiles[1].VisibleArmyGuid=500;
                var target=v.Military.VisibleForeignArmies.Single(x=>x.ArmyGuid==500);
                target.Column=target.TileIndex=r.BattleColumn=r.BattleTileIndex=1;
                r.TargetSelector="targetArmyId";r.AttackerIsAdjacent=true;
                r.DirectPreviewStatus=direct;
                bool answered=direct is "EngineInvalid" or "Finished" or "Confirmed";
                if(answered){r.DirectEngineValid=direct=="Confirmed";r.DirectIsFinished=direct=="Finished";}
                r.ApproachPreviewStatus=withheld?"Unavailable":"Fail";
                if(withheld)
                {
                    r.Message="Cannot confirm this route in the current player view.";
                    r.ApproachStatus=FieldApproachStatus.Unknown;r.UnavailableReason="ApproachUnavailable";
                    r.RequestStatus=null;r.PathResultStatus=null;r.EffectiveApproach=null;
                }
                r.ApproachFailureReason=r.UnavailableReason;
                var result=Read(v,Args(),r);string body=result.Feedback;
                Assert(!result.Succeeded && result.ErrorCode=="BattlePreviewUnavailable" &&
                    body.Contains("[DirectEngagementPreview] Status="+direct) &&
                    body.Contains("[ApproachRoutePreview] Status="+r.ApproachPreviewStatus) &&
                    body.Contains("No combat verdict for the requested approach.")==answered &&
                    body.Contains("omit all route fields",StringComparison.OrdinalIgnoreCase)==(direct=="Confirmed") &&
                    !body.Contains("DirectOrderValid=true") && !body.Contains("GoToOrderValid=true") &&
                    !body.Contains("attack(") && !body.Contains("move_army(") &&
                    (!withheld || !body.Contains("map_route") && !body.Contains("PathResultStatus=") &&
                        !body.Contains("acceptHostileAtDestination") && !body.Contains("500")),
                    "Mixed direct and approach checks "+direct);
            }
        });
        Run("Approach11 four seats get the actual omitted option once without an invented combat verdict",()=>
        {
            for(int i=0;i<4;i++)
            {
                var v=Sample(i);var a=Args();
                var result=Read(v,a,Failure(v));string s=result.Feedback;
                Assert(!result.Succeeded && result.ErrorCode=="BattlePreviewUnavailable" &&
                    s.Contains("acceptHostileAtDestination=False (game cursor)") && s.Contains("maxTurns=2") &&
                    s.Contains("No combat verdict") && s.Contains("direct preview") && s.Contains("map_route") &&
                    !s.Contains("IsValid=") && !s.Contains("forcedPenultimateTile") &&
                    s.Split("PathResultStatus=Fail").Length==2 && !a.ContainsKey("acceptHostileAtDestination"),s);
                var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(a,v,33).Request;
                Assert(q?.Approach?.AcceptHostileAtDestination==null,"An omitted option was injected.");
            }
        });
        Run("Approach11 explicit flags and a different native cursor cannot turn an unsuccessful path into a recommendation loop",()=>
        {
            var v=Sample();
            foreach(bool enabled in new[]{true,false})
            {
                var a=Args(enabled);var s=Read(v,a,Failure(v,enabled)).Feedback;
                Assert(s.Contains($"acceptHostileAtDestination={enabled} (explicit)") &&
                    s.Contains("already allowed")==enabled && s.Contains("excluded a foreign army")==!enabled &&
                    !s.Contains("IsValid=") && !s.Contains("attack allowed"),s);
                Assert(InspectionAndMetaToolHandler.BuildBattlePreviewRequest(a,v,33).Request?.Approach?.AcceptHostileAtDestination==enabled,
                    "Explicit player option changed.");
            }
            var native=Read(v,Args(),Failure(v,true)).Feedback;
            Assert(native.Contains("True (game cursor)") && native.Contains("already allowed") &&
                !native.Contains("Select true"),"Native defaults were hard-coded.");
        });
        Run("Approach11 wrong targets, substituted options and a direct preview cannot inherit someone else's effective route",()=>
        {
            var v=Sample();var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(),v,33).Request!;
            var p=Failure(v);
            bool Bound()=>PlayerViewBoundary.Matches(1,q,p);
            Assert(Bound(),"Valid route evidence lost.");
            q.Approach.AcceptHostileAtDestination=true;Assert(!Bound(),"Hostile flag replaced.");
            q.Approach.AcceptHostileAtDestination=null;q.Approach.MaxTurns=4;Assert(!Bound(),"Different horizon.");
            q.Approach.MaxTurns=2;q.Approach.ForcedPenultimateTile=1;Assert(!Bound(),"Lost approach.");
            q.Approach.ForcedPenultimateTile=null;q.Approach.AcceptDirectTransition=false;Assert(!Bound(),"Dropped direct setting.");
            q.Approach.AcceptDirectTransition=null;
            foreach(Action<BattlePreviewDto> change in new Action<BattlePreviewDto>[] {
                x=>x.DefenderGuid++,x=>x.AttackerArmyGuid++,x=>x.ViewerEmpireIndex++,
                x=>x.RequestStatus="Stale",x=>x.Turn++,x=>x.LoadId="elsewhere",
                x=>x.UnavailableReason="ApproachUnavailable",x=>x.PathResultStatus=null,x=>x.EngineValid=false
            }){p=Failure(v);change(p);Assert(!Bound(),"Stale or mismatched read accepted.");}
            p=Failure(v);q.Approach=null;Assert(!Bound(),"Direct read gained an approach.");
        });
        Run("Approach11 stale turn or wrong seat never sends a preview or echoes the other player's roster",()=>
        {
            var v=Sample();
            foreach(bool other in new[]{true,false})
            {
                var http=new ScriptedObservations();
                http.Add(Failure(v));
                using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(other?v.Meta.Turn:v.Meta.Turn-1,other?2:1,
                    new ArenaMatchConfig(),bridge,null!,null!);
                var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="one",Name="battle_preview"},
                    TurnToolCatalog.AllSpecs["battle_preview"],Args(),v,default).GetAwaiter().GetResult();
                Assert(!result.Succeeded && http.Requests.Count==0 && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains("No request sent") && !result.Feedback.Contains("33"),"Crossed session was sent.");
            }
        });
        Run("Approach11 route options, coordinates and order-only flags report their exact input error",()=>
        {
            var v=Sample();
            string Wrong(Dictionary<string,string> p)
            {
                var bad=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(p,v,33);
                Assert(bad.Request==null,"Bad input was corrected implicitly.");
                return bad.Error??"";
            }
            var a=Args(true);a.Remove("maxTurns");
            Assert(Wrong(a).Contains("positive maxTurns") && Wrong(a).Contains("direct preview"),"Missing route horizon.");
            a=Args();a["acceptHostileAtDestination"]="1";
            Assert(Wrong(a).Contains("true or false") && Wrong(a).Contains("acceptHostileAtDestination"),"Malformed choice.");
            a=Args();a["mode"]="direct";
            Assert(Wrong(a).Contains("belong to attack"),"Order flag silently accepted.");
            a=Args();a["x"]="2";a["y"]="0";
            Assert(Wrong(a).Contains("targetX and targetY"),"Wrong coordinates were relabeled.");
            a=Args();a.Remove("maxTurns");
            var direct=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(a,v,33);
            Assert(direct.Request!=null && direct.Request.Approach==null,"Direct preview gained a path.");
        });
        Run("Approach11 a withheld or unavailable path never reveals a route flag or a named blocker",()=>
        {
            var v=Sample();var r=Failure(v,null);
            r.UnavailableReason="ApproachUnavailable";r.ApproachStatus=FieldApproachStatus.Unknown;
            r.Message="Cannot confirm this route in the current player view.";r.RequestStatus=null;r.PathResultStatus=null;
            string text=Read(v,Args(),r).Feedback;
            Assert(!text.Contains("acceptHostileAtDestination") && !text.Contains("PathResultStatus=") &&
                !text.Contains("IsValid=") && !text.Contains("forcedPenultimateTile") && !text.Contains("map_route"),text);
            var p=Failure(v);
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Read(v,Args(),p).Feedback.Contains("excluded a foreign army"),"Hidden contact described as visible.");
        });
        Run("SR37 U city approach separates a nonadjacent center from an undisclosed path across all seats",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                var v=Sample(seat);
                var r=Failure(v,null);
                r.DefenderKind="MainBorough";r.TargetSelector="targetCityId";
                r.PathResultStatus=null;r.RequestStatus=null;r.ApproachStatus=FieldApproachStatus.Unknown;
                r.UnavailableReason=r.ApproachFailureReason="ApproachUnavailable";
                r.Message="Cannot confirm this route in the current player view.";
                r.ApproachPreviewStatus="Unavailable";r.DirectPreviewStatus="NotAdjacent";r.AttackerIsAdjacent=false;
                var a=Args();a.Remove("targetArmyId");a["targetCityId"]="1315";a["maxTurns"]="3";
                var text=Read(v,a,r).Feedback;
                Assert(text.Contains("city center") && text.Contains("requires adjacency") &&
                    text.Contains("No combat verdict was returned.") && text.Contains("NO order was dispatched") &&
                    text.Contains("[DirectEngagementPreview] Status=NotAdjacent") &&
                    text.Contains("[ApproachRoutePreview] Status=Unavailable") && text.Contains("GoToOrderValid=unknown") &&
                    !text.Contains("AttackArmy") && !text.Contains("1315") && !text.Contains("PathResultStatus=") &&
                    !text.Contains("acceptHostileAtDestination") && !text.Contains("map_route") &&
                    !text.Contains("and retry."),"Unbound path or stale retry instruction.");
                a["maxTurns"]="2";a["acceptHostileAtDestination"]="true";a["oneStepBeforeDestinationMustBeStoppable"]="true";
                Assert(Read(v,a,r).Feedback==text,"The withheld answer exposed a route option.");
            }
        });
        Run("SR37 U city recovery requires an unambiguous request and a scoped independent adjacency observation",()=>
        {
            var v=Sample();var a=Args();a.Remove("targetArmyId");a["targetCityId"]="1315";
            var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(a,v,33).Request!;
            BattlePreviewDto Make()
            {
                var r=Failure(v,null);r.TargetSelector="targetCityId";r.DefenderKind="MainBorough";
                r.PathResultStatus=null;r.RequestStatus=null;r.ApproachStatus=FieldApproachStatus.Unknown;
                r.UnavailableReason="ApproachUnavailable";r.ApproachPreviewStatus="Unavailable";
                r.DirectPreviewStatus="NotAdjacent";r.AttackerIsAdjacent=false;return r;
            }
            Assert(BattleApproachFeedback.Unconfirmed(q,Make()).Contains("city center"),"Correct city advice missing.");
            foreach(var mutate in new Action<BattlePreviewDto>[]{
                r=>r.AttackerIsAdjacent=true,r=>r.AttackerIsAdjacent=null,r=>r.DirectPreviewStatus="Stale",
                r=>r.DirectEngineValid=false,r=>r.DirectIsFinished=false,r=>r.ApproachStatus=FieldApproachStatus.NoPath,
                r=>r.ApproachPreviewStatus="Confirmed",r=>r.PathResultStatus="Fail",r=>r.EffectiveApproach=new(){MaxTurns=1},
                r=>r.ViewerEmpireIndex++,r=>r.AttackerEmpireIndex++,r=>r.AttackerArmyGuid++,r=>r.TargetSelector="targetDistrictId",
                r=>r.DefenderSettlementGuid=123,r=>r.Turn++,r=>r.GameId+="x",r=>r.LoadId+="x",
                r=>r.EngineValid=false,r=>r.UnavailableReason="UnderFog"})
            {
                var r=Make();mutate(r);
                Assert(BattleApproachFeedback.Unconfirmed(q,r)=="","Unbound city suggestion.");
            }
            q.TargetArmyGuid=500;
            Assert(BattleApproachFeedback.Unconfirmed(q,Make())=="","Mixed selectors.");
        });
        Run("SR37 V an unconfirmed approach identifies the seat's own input position only",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                var v=Sample(seat);
                v.Meta.SeatObservationSequence=3;v.Meta.CapturedAtUtc=DateTimeOffset.UtcNow;
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=33;
                var r=Failure(v,null);
                r.DefenderKind="MainBorough";r.TargetSelector="targetCityId";
                r.PathResultStatus=null;r.RequestStatus=null;r.ApproachStatus=FieldApproachStatus.Unknown;
                r.UnavailableReason=r.ApproachFailureReason="ApproachUnavailable";
                r.Message="Cannot confirm this route in the current player view.";
                r.ApproachPreviewStatus="Unavailable";r.DirectPreviewStatus="NotAdjacent";r.AttackerIsAdjacent=false;
                var a=Args();a.Remove("targetArmyId");a["targetCityId"]="1315";
                string label=$"Input T127 E{seat} F332 | Own army 33 at (0,0). Route remains unconfirmed.";
                string answer=Read(v,a,r).Feedback;
                Assert(answer.Split(label).Length==2 && !answer.Contains("1315") && !answer.Contains("(2,0)") &&
                    answer.Contains("GoToOrderValid=unknown") && answer.Contains("No combat verdict was returned."),
                    "Wrong origin or a target cell in a withheld response.");
                a["maxTurns"]="4";a["acceptHostileAtDestination"]="true";
                Assert(Read(v,a,r).Feedback==answer,"The input note exposed a route option.");
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
                Assert(!Read(v,a,r).Feedback.Contains("Own army 33 at"),"Claimed a marked origin without its marker.");
            }
        });
        Run("SR37 V the original seat observation cannot be replaced during preview",()=>
        {
            static EmpireCompleteHumanView Marked()
            {
                var v=Sample();
                v.Meta.SeatObservationSequence=3;v.Meta.CapturedAtUtc=DateTimeOffset.UtcNow;
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=33;
                return v;
            }
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex++,v=>v.Meta.GameId+="x",v=>v.Meta.LoadId+="x",v=>v.Meta.Turn++,
                v=>v.Meta.SandboxFrame++,v=>v.Meta.SeatObservationSequence++,v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1),
                v=>v.Meta.IsAlive=false,v=>v.Meta.WorldSeed=1,v=>v.Meta.BridgeVersion="other",
                v=>v.Meta.WorldWrap=!v.Meta.WorldWrap,v=>v.Meta.WorldWidth++,v=>v.Meta.WorldHeight++,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles[0].Column++,
                v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=33,
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]),
                v=>v.Military.OwnArmies.Single(a=>a.ArmyGuid==33).OwnerEmpireIndex++,
                v=>v.Military.OwnArmies.Single(a=>a.ArmyGuid==33).Row++,
                v=>v.Military.OwnArmies.Add(v.Military.OwnArmies.Single(a=>a.ArmyGuid==33)),
                v=>v.Military.VisibleForeignArmies[0].TileIndex=0,v=>v.Military.VisibleForeignArmies[0].ArmyGuid=33})
            {
                var v=Marked();var a=Args();a.Remove("targetArmyId");a["targetCityId"]="1315";
                var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(a,v,33).Request!;
                q.ExpectedGameId=v.Meta.GameId;q.ExpectedTurn=v.Meta.Turn;q.ExpectedLoadId=v.Meta.LoadId;
                var p=Failure(v,null);
                p.TargetSelector="targetCityId";p.PathResultStatus=null;p.ApproachStatus=FieldApproachStatus.Unknown;
                p.UnavailableReason="ApproachUnavailable";p.ApproachPreviewStatus="Unavailable";
                p.DirectPreviewStatus="NotAdjacent";p.AttackerIsAdjacent=false;
                var start=CityPreviewOrigin.Capture(v,q,1,127);
                string Text()=>CityPreviewOrigin.Advice(start,v,q,p,1,127);
                Assert(start!=null && Text().Contains("Own army 33 at (0,0)"),"Origin fixture.");
                p.AttackerTileIndex=1;Assert(!Text().Contains("Own army"),"Stale origin.");
                p.AttackerTileIndex=0;p.AttackerPositionTileIndex=1;Assert(!Text().Contains("Own army"),"Projected tile.");
                p.AttackerPositionTileIndex=null;change(v);
                Assert(!Text().Contains("Own army"),"Changed observation supplied position.");
            }
        });
        Run("Approach11 forced approaches preserve visible links and omit unrelated map hints",()=>
        {
            var v=Sample();
            var a=Args();a["forcedPenultimateTile"]="0";
            string text=Read(v,a,Failure(v,false,0)).Feedback;
            Assert(text.Contains("separately checks a forced final approach") && !text.Contains("Select true") &&
                text.Contains("1 (1,0)") && !text.Contains("3 (3,0)") && text.Contains("penultimate tile 0"),text);
            string normal=Read(v,Args(),Failure(v)).Feedback;
            Assert(!normal.Contains("Visible adjacent tile indexes") && !normal.Contains("forcedPenultimateTile"),normal);
            var s=TurnToolCatalog.AllSpecs["battle_preview"];
            Assert(s.ShortDescription.Contains("acceptHostileAtDestination=true") &&
                s.ShortDescription.Contains("direct preview") && s.ShortDescription.Contains("game cursor") &&
                s.Cardinality==ToolCardinalityKind.ReadOnlyInspection,"Missing explicit player choice.");
        });
    }
}
