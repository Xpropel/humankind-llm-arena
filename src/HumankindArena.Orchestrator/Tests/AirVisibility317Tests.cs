using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAirVisibility317Tests(Action<string,Action> run)
    {
        const string tool="air_command", id="synthetic-sight";
        const string reason="ERROR [OperationUnavailable]: Choose a currently visible destination or a visible target from your own map.";
        const string note="\nNo order sent. Check map_hex(x,y) for LiveVisible before striking.";

        static EmpireCompleteHumanView Page()
        {
            var v=FieldView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.EmpireGuid=33;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(5);
            m.ObservationSequence=12;m.SeatObservationSequence=4;
            v.Military.OwnArmies.Clear();v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            foreach(var s in v.Military.OwnSquadrons)s.SquadronState="Idle";
            v.Military.OwnSquadrons[1].Units[0].OwnAbilityTags=["NuclearStrike","MissileStrike"];
            return v;
        }
        static ToolSessionContext Bind(BridgeApiClient bridge,EmpireCompleteHumanView v)
        {
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,
                NumberOfMajorEmpires=4,PluginVersion=v.Meta.BridgeVersion});
            bridge.BindPlayerTurn(v.Meta.Turn);
            return new(v.Meta.Turn,1,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};
        }
        static LlmToolCall Call(string op)=>new(){Id=id,Name=tool,ArgumentsJson=JsonSerializer.Serialize(new {
            op,squadronId=op=="air_strike"?"700":"701",units=op=="air_strike"?"71,72":"73",x=3,y=0
        })};
        static NativeCombatQueryResponse Preview(EmpireCompleteHumanView v)=>new()
        {
            Succeeded=true,RequestStatus="Ok",SandboxFrame=v.Meta.SandboxFrame,
            Selection=new(){Viewer=1,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,
                Kind=CombatPreviewChecks.NuclearReadinessKind,SquadronGuid=701,TileIndex=2},
            NuclearReadiness=new(){SquadronGuid=701,Units=[new(){UnitGuid=73,CanLaunch=true,FailureFlags="None"}],
                TargetTileIndex=2,TargetColumn=2,TargetRow=0,TargetExists=true,CanStrikeTarget=true,TargetFailureFlags="None"}
        };

        run("AirVisibility317 distinguishes roster examples, menu rows and sight at order time",()=>
        {
            var v=Page();
            var spec=TurnToolCatalog.AllSpecs[tool];
            var schema=JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!["function"]!["parameters"]!.AsObject();
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema(tool,schema,v);
            var op=schema["properties"]!["op"]!;
            Assert(spec.ShortDescription.Contains("LiveVisible world tile") &&
                op["description"]!.GetValue<string>().Contains("ability tags across squadrons") &&
                op["examples"]!.AsArray().Any(x=>x!.GetValue<string>()=="missile_strike") &&
                op["enum"]==null && spec.TargetKeyParam=="","The schema changed the available choices or history key.");
            v.Military.OwnSquadrons[1].IsLockedByAirStrike=true;
            foreach(string target in new[]{"air","squadron:701"})
            {
                string panel=EnginePanelInspector.InspectPanel(v,"military",target);
                Assert(panel.Contains("Busy") && panel.Contains("nuclear_strike") &&
                    panel.Split("Strikes require LiveVisible at order time.").Length==2 &&
                    panel.Contains("actions:squadron:<id>") && panel.Contains("A menu pass does not confirm a pair."),
                    "Missing or repeated sight and menu guidance.");
            }
            v.Military.OwnSquadrons[1].IsLockedByAirStrike=false;
            var response=Preview(v);
            string normal=NativeCombatPreviewPanels.Format(v,response);
            string wake=NativeCombatPreviewPanels.FormatRead(v,response,true);
            Assert(normal.Contains("Executable launch call:") && normal.Contains("Still subject to LiveVisible and order checks.") &&
                normal.Contains("`WillDeclareWar` is `unknown`") && !wake.Contains("Executable launch call:") &&
                !wake.Contains("Still subject to"),"A preview changed the reply policy or promised acceptance.");
        });

        foreach(bool option in new[]{true,false})
        run("AirVisibility317 approach option in active catalog "+option,()=>
        {
            const string name="battle_preview";
            var view=Page();
            var schema=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[name].OpenAiDefinition)!["function"]!["parameters"]!.AsObject();
            var fields=schema["properties"]!.AsObject();
            if(!option)fields.Remove("acceptHostileAtDestination");
            var options=fields["acceptHostileAtDestination"]?.ToJsonString();
            DynamicActionSchemaPersonalizer.Enrich(name,schema,view);
            string once=schema.ToJsonString();
            DynamicActionSchemaPersonalizer.Enrich(name,schema,view);
            string note=fields["maxTurns"]!["description"]!.GetValue<string>();
            Assert(once==schema.ToJsonString() && options==fields["acceptHostileAtDestination"]?.ToJsonString() &&
                note.Contains("ApproachFail") && note.Contains("BattlePreviewUnavailable") &&
                note.Contains("For targetArmyId, check acceptHostileAtDestination.")==option &&
                !note.Contains("acceptHostileAtDestination=true"),"Route advice must preserve choice and the active schema.");
        });

        foreach (string state in new[]{"air lock","battle lock","unverified roster","count mismatch"})
        run("AirVisibility317 launch preview "+state,()=>
        {
            var v=Page();var sq=v.Military.OwnSquadrons[1];
            switch(state)
            {
                case "air lock":sq.IsLockedByAirStrike=true;break;
                case "battle lock":sq.IsLockedByBattle=true;break;
                case "unverified roster":sq.OwnRosterVerified=false;break;
                case "count mismatch":sq.UnitCount++;break;
            }
            var response=Preview(v);
            const string json="""{"tab":"military","targetId":"nuclear:701:2,0"}""";
            var read=ReadWakePreview283(v,json,response,false,false);
            var wake=ReadWakePreview283(v,json,response,true,true);
            string detail=state is "air lock" or "battle lock"?"Squadron lock reported.":"Squadron roster unconfirmed.";
            Assert(read.Succeeded && read.Feedback.Contains(detail+" This preview does not confirm a launch.") &&
                read.Feedback.Contains("CanLaunch=`true` | FailureFlags=`None`") &&
                read.Feedback.Contains("TargetExists: `true` | CanStrikeTarget: `true`") &&
                read.Feedback.Contains("TargetFailureFlags: `None`") && read.Feedback.Contains("`WillDeclareWar` is `unknown`") &&
                !read.Feedback.Contains("Executable launch call:") && !read.Feedback.Contains("air_command") &&
                wake.Succeeded && wake.Feedback.Contains("Air orders are unavailable in this reply.") &&
                !wake.Feedback.Contains("Launch Step") && !wake.Feedback.Contains("air_command"),
                "The preview promised an order, lost native readings or changed reply permissions.");
        });

        foreach (string conflict in new[]{"changed member","duplicate member","ambiguous squadron","missing squadron"})
        run("AirVisibility317 launch formatter "+conflict,()=>
        {
            var v=Page();var response=Preview(v);var own=v.Military.OwnSquadrons;
            switch(conflict)
            {
                case "changed member":own[1].Units[0].UnitGuid=74;break;
                case "duplicate member":own[1].Units.Add(new(){UnitGuid=73});own[1].UnitCount++;break;
                case "ambiguous squadron":own.Add(own[1]);break;
                case "missing squadron":own.Clear();break;
            }
            string text=NativeCombatPreviewPanels.Format(v,response);
            Assert(text.Contains("Squadron roster unconfirmed.") && !text.Contains("air_command"),
                "An unmatched preview produced a command.");
        });

        run("AirVisibility317 a partial preview can match one unlocked squadron",()=>
        {
            var v=Page();var response=Preview(v);var own=v.Military.OwnSquadrons;
            own[0].IsLockedByAirStrike=true;
            own[1].Units.Add(new(){UnitGuid=74});own[1].UnitCount++;
            Assert(NativeCombatPreviewPanels.Format(v,response).Contains("Executable launch call:"),
                "An unrelated lock or an unlisted member suppressed a matching preview.");
            own[1].IsLockedByAirStrike=true;
            var p=response.NuclearReadiness!;
            p.TargetTileIndex=p.TargetColumn=p.TargetRow=response.Selection.TileIndex=null;
            p.TargetExists=p.CanStrikeTarget=null;p.TargetFailureFlags=null;
            string text=NativeCombatPreviewPanels.Format(v,response);
            Assert(text.Contains("Squadron lock reported.") && !text.Contains("air_command") &&
                !text.Contains("Launch call template") && !text.Contains("Target Tile Check"),
                "A busy squadron without a selected tile received an order template.");
        });

        foreach (string op in new[]{"missile_strike","nuclear_strike","air_strike"})
        foreach (string state in new[]{"ExploredFogged","Detected"})
        run("AirVisibility317 local rejection "+op+" "+state,()=>
        {
            var v=Page();
            v.Map.ExploredHexTiles[3].VisibilityState=state;
            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Bind(bridge,v);
            var call=Call(op);
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson);
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],args,v,default)
                .GetAwaiter().GetResult();
            var (cmd,ticket)=result.AuditedActions.Single();
            Assert(!result.Succeeded && result.ErrorCode=="OperationUnavailable" && result.Feedback==reason+note &&
                result.TargetKey=="" && ReferenceEquals(v,result.UpdatedView) && wire.Requests.Count==0 &&
                cmd.ActionType==op && cmd.ActionId==id && cmd.Parameters["tileIndex"]=="3" &&
                ticket.ActionId==id && ticket.ActionType==op && !ticket.Succeeded && ticket.Message==reason &&
                ticket.OrderType=="PreFlightValidation" && ticket.OrderResponse=="OperationUnavailable" &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0 &&
                !ctx.NeedsFreshViewBeforeNextMutation,"Changed a refusal, exposed the tile state or called the bridge.");
            ctx.RecordToolOutcomeForRejectionFeedback(tool,result.TargetKey,false,result.ErrorCode,result.Feedback);
            Assert(ctx.CollectTopUnrecoverableRejections().Single()=="[OperationUnavailable @ air_command] "+reason,
                "A request-specific reminder entered the shared history.");
            v.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null &&
                SimulationOrderToolHandler.StrikeSightNote(ctx,call,args,cmd,v,reason)=="",
                "An unrelated read inherited the refusal.");
        });

        run("AirVisibility317 suppresses a reminder for ambiguous or unrelated inputs",()=>
        {
            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Bind(bridge,Page());
            for(int i=0;i<37;i++)
            {
                var v=Page();
                var call=Call("missile_strike");
                var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson);
                var cmd=new GameActionCommandDto{ActionId=id,ActionType="missile_strike",
                    Parameters=new(){{"squadronGuid","701"},{"unitGuid","73"},{"tileIndex","3"}}};
                var p=cmd.Parameters;
                var cell=v.Map.ExploredHexTiles[3];
                string failure=reason;
                switch(i)
                {
                    case 0:v.Meta.GameId="other";break;
                    case 1:v.Meta.LoadId="other";break;
                    case 2:v.Meta.Turn++;break;
                    case 3:v.Meta.EmpireIndex=0;break;
                    case 4:v.Meta.SeatObservationSequence=null;break;
                    case 5:v.Meta.IsAlive=false;break;
                    case 6:v.Meta.IsReady=true;break;
                    case 7:v.Meta.BridgeVersion="0.6.19";break;
                    case 8:v.Map.HexTilesIncluded=false;break;
                    case 9:v.Map.ExploredHexTiles.RemoveAt(3);break;
                    case 10:v.Map.ExploredHexTiles.Add(cell);break;
                    case 11:cell.VisibilityState="Unknown";break;
                    case 12:cell.Column=1;break;
                    case 13:cell.TileIndex=9;break;
                    case 14:v.UnavailableSections.Add("Domain9.Military");break;
                    case 15:v.Military.OwnSquadrons[1].OwnRosterVerified=false;break;
                    case 16:v.Military.OwnSquadrons[1].OwnerEmpireIndex=3;break;
                    case 17:v.Military.OwnSquadrons[0].Units[0].UnitGuid=73;break;
                    case 18:v.Military.OwnSquadrons[1].Units[0].UnitGuid=74;break;
                    case 19:failure="ERROR [OperationUnavailable]: Select an available own formation and its exact current units.";break;
                    case 20:p.Remove("tileIndex");break;
                    case 21:p["tileIndex"]="2";break;
                    case 22:p["unitGuid"]="71";break;
                    case 23:call.Id="other";break;
                    case 24:call.Name="army_upkeep";break;
                    case 25:call.ArgumentsJson=Call("nuclear_strike").ArgumentsJson;break;
                    case 26:call.ArgumentsJson=call.ArgumentsJson.Replace("\"x\":3","\"x\":\"3\"");break;
                    case 27:call.ArgumentsJson=call.ArgumentsJson.Replace("\"x\":3","\"x\":2,\"x\":3");break;
                    case 28:call.ArgumentsJson="{";break;
                    case 29:args["x"]="2";break;
                    case 30:cmd.ActionType="fly_squadron";break;
                    case 31:call.ArgumentsJson=call.ArgumentsJson.Replace("\"73\"","73");break;
                    case 32:call.ArgumentsJson=call.ArgumentsJson.Replace("\"x\":3","\"x\":3.0");break;
                    case 33:p["unitGuids"]="73";break;
                    case 34:failure+=" ";break;
                    case 35:v.Meta.CapturedAtUtc=default;break;
                    case 36:ctx.MarkRefreshFailed();break;
                }
                Assert(SimulationOrderToolHandler.StrikeSightNote(ctx,call,args,cmd,v,failure)=="",
                    "A mismatched input received a sight reminder in case "+i);
            }
            Assert(wire.Requests.Count==0,"A diagnostic performed a read.");
        });
    }
}
