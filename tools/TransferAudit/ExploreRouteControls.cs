using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
    static void ExploreRouteControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness seed,J source)
    {
        const string old="SUCCESS: Army `693` AutoExplore=`True` @ `(42,11)` Terr#40.";
        const string current=old+" Setting False -> True (F214 -> F217). No displacement observed between these readings."+
            " This confirms the setting only. Check movement separately.";
        const string tail=" Existing destination (48,11) remains active in both readings. Check the route before ordering another move.";
        const string text=current+tail, receipt="11112222333344445555666677778888";
        JsonNode Army(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
        JsonNode Cond(JsonNode n)=>Army(n)["OwnCondition"]!;
        JsonArray Cells(JsonNode n)=>n["Map"]!["ExploredHexTiles"]!.AsArray();
        J Page(J v)=>edit(v,n=>{
            n["Meta"]!["EmpireGuid"]=9801;n["Meta"]!["WorldWrap"]=true;
            var m=n["Military"]!;m["OwnArmyCount"]=1;m["OwnArmiesTotalCount"]=1;
            m["ActiveBattles"]=new JsonArray();m["OwnSquadrons"]=new JsonArray();m["VisibleForeignArmies"]=new JsonArray();
            var u=Army(n);u["State"]="Idle";u["IsRetreating"]=false;u["IsLocked"]=false;
            u["ViewerBattleSlot"]=null;u["NativeBattleIndex"]=null;
            u["GoToDestinationTileIndex"]=884;u["GoToDestinationTurn"]=2;
            var c=Cond(n);c["OwnRosterVerified"]=true;c["IsLockedByBattle"]=false;
            c["HasGoToAction"]=true;c["CanFurtherGoToAction"]=true;
            Cells(n)[0]!["VisibleArmyGuid"]=693;
            Cells(n).Add(new JsonObject{["TileIndex"]=884,["Column"]=48,["Row"]=11,["VisibilityState"]="LiveVisible"});
        });
        var first=Page(seed.Before);var last=Page(seed.After);
        void Case(string name,bool yes=false,string body=text,Action<JsonNode>? before=null,Action<JsonNode>? after=null,
            Action<JsonNode>? changeTool=null,Action<JsonNode>? changeOrder=null,Action<JsonNode>? changeResult=null,
            string? status=null,int phase=1,int links=1,bool cloneOrder=false,bool cloneTool=false,bool effect=true,
            bool siblings=false,bool reusedAction=false)
        {
            var ticket=edit(seed.Primary,n=>{n["OutcomeKind"]=1;n["VerificationMessage"]=body[9..];});
            var order=edit(ticket,n=>{
                n.AsObject().Remove("OutcomeKind");n["Turn"]=11;n["EmpireIndex"]=2;n["Round"]=11;n["SubPhaseIndex"]=phase;
                n["PhaseKind"]=phase==1?"Interactive":"WakeUp";n["Outcome"]="Applied";
                n["ToolCallId"]="unit";n["ReceiptId"]=receipt;n["Parameters"]=JsonNode.Parse(seed.Parameters.GetRawText());
                changeOrder?.Invoke(n);
            });
            var tool=edit(source,n=>{
                n["Round"]=11;n["ToolCallId"]="unit";n["ProviderCallSequence"]=90;n["ReceiptId"]=receipt;
                n["IsEndTurnGate"]=false;n["PendingVerification"]=false;n["TargetKey"]="auto_explore:693:true";
                n["ArgumentsJson"]=seed.Args.GetRawText();
                var d=n["Delivery"]!;d["Schema"]=1;d["BodyChars"]=body.Length;d["BodySha256"]=Digest(body);
                changeTool?.Invoke(n);
            });
            var w=seed with{Phase=phase,Before=before==null?first:edit(first,before),After=after==null?last:edit(last,after),
                Body=body,Delivery=status,Primary=changeResult==null?ticket:edit(ticket,changeResult)};
            var group=cloneTool?new[]{tool,tool}:new[]{tool};
            if(siblings)group=group.Concat(Enumerable.Range(1,4).Select(i=>JsonSerializer.SerializeToElement(new{
                Turn=11,EmpireIndex=2,Round=11,ProviderCallSequence=90,ToolCallId="separate-"+i,
                ReceiptId="1111222233334444555566667777889"+i,ToolName="auto_explore",
                Observation=new{ActionIds=new[]{reusedAction && i==4?"unit":"separate-"+i}}
            }))).ToArray();
            var trial=new Trial(new TransitControl(cloneOrder?new[]{order,order}:new[]{order},group));
            for(int i=0;i<links;i++)trial.RememberAttempt(order,tool,phase,0,1,body,status);
            trial.CheckExplore(w,tool);
            bool bound=trial.checks.Any(x=>x.Stage=="GameEffect" && x.Key=="ExplorerStateChange" && x.Status=="Match");
            var reply=trial.checks.Where(x=>x.Stage=="FeedbackFacts" && x.Key=="ExplorerSettingAndLocation").ToArray();
            check(bound==effect && trial.checks.Count==(effect?2:1) && (effect?
                reply.Length==1 && reply[0].Status==(status??(yes?"Match":"Missing")):reply.Length==0),"287.explore-route."+name);
        }
        Case("enabled",true);
        Case("distinct-receipts",true,siblings:true);
        Case("cross-link",siblings:true,reusedAction:true);
        Case("zero-turn",true,before:n=>Army(n)["GoToDestinationTurn"]=0,after:n=>Army(n)["GoToDestinationTurn"]=0);
        Case("negative-slots",true,before:n=>Army(n)["NativeBattleIndex"]=-1,after:n=>Army(n)["ViewerBattleSlot"]=-1);
        Case("member-order",true,after:n=>Army(n)["Units"] = JsonNode.Parse("""[{"UnitGuid":733},{"UnitGuid":694}]"""));
        Case("only-candidate",true,after:n=>n["Military"]!["ActiveBattles"]=JsonNode.Parse(
            """[{"AttackerMainArmyGuid":1,"DefenderMainArmyGuid":2,"Reinforcements":[{"ArmyGuid":693,"OwnCandidate":true}]}]"""));
        Case("bare",true,old,after:n=>Cond(n)["OwnRosterVerified"]=false);
        Case("previous",true,current,before:n=>Army(n)["GoToDestinationTileIndex"]=null);
        Case("legacy-battle-tail",body:current+" Battle pending.");
        Case("wake-only",before:n=>{Army(n)["IsAutoExplore"]=true;Cond(n)["AwakeState"]="Sleep";},effect:false);
        Case("short-with-route",body:old+tail);
        Case("unrelated-alert",body:"SUCCESS: A concurrent alert. "+text);
        Case("signed-splice",body:text+"\n"+current);
        Case("mismatched-enabled",changeTool:n=>n["ArgumentsJson"]="""{"armyId":"693","enabled":false}""");
        Case("attempt-other",changeOrder:n=>n["ActionId"]="elsewhere");
        Case("row-other-actor",changeOrder:n=>n["Parameters"]!["armyGuid"]="736");
        Case("echo-number",changeTool:n=>n["Observation"]!["Returned"]!["Selections"]![0]!["OwnExploration"]!["ArmyGuid"]="693");
        Case("clock-precision",before:n=>n["Meta"]!["SeatObservationSequence"]=59.5m,
            changeTool:n=>n["Delivery"]!["InputObservation"]=59.5m);
        Case("paired-long",true,before:n=>n["Meta"]!["SeatObservationSequence"]=3000000000L,
            after:n=>n["Meta"]!["SeatObservationSequence"]=3000000001L,
            changeTool:n=>{n["Delivery"]!["InputObservation"]=3000000000L;n["Delivery"]!["ReturnedObservation"]=3000000001L;});
        Case("same-other-visible-goal",before:Redirect,after:Redirect);
        void Redirect(JsonNode n){Army(n)["GoToDestinationTileIndex"]=883;Cells(n)[1]!["TileIndex"]=883;Cells(n)[1]!["Column"]=47;}
        Case("signed-other-target",body:text.Replace("(48,11)","(47,11)"));
        Case("signed-other-position",body:text.Replace("(42,11)","(43,11)"));
        Case("signed-other-actor",body:text.Replace("693","694"));
        Case("signed-other-frame",body:text.Replace("F214","F213"));
        Case("signed-warning",body:current+" Note: simulated frontier."+tail);
        Case("signed-two",body:text+tail);
        Case("signed-break",body:current+"\n"+tail);
        Case("signed-extra",body:text+" Extra.");
        Case("wake",phase:2);
        Case("last",status:"LastBatch");
        Case("unbound",status:"UnboundBody");
        Case("no-link",links:0);
        Case("link-twice",links:2);
        Case("row-twice",cloneOrder:true);
        Case("tool-twice",cloneTool:true);
        Case("signed-prefix",changeTool:n=>{n["Delivery"]!["BodyChars"]=current.Length;n["Delivery"]!["BodySha256"]=Digest(current);});
        Case("wrong-hash",changeTool:n=>n["Delivery"]!["BodySha256"]=Digest(text+"!"));
        Case("marked",changeTool:n=>n["Delivery"]!["OrderText"]=new JsonObject());
        Case("other-key",changeTool:n=>n["TargetKey"]="auto_explore:694:true");
        Case("pending",changeTool:n=>n["PendingVerification"]=true);
        Case("other-receipt",changeOrder:n=>n["ReceiptId"]="11112222333344445555666677778889");
        Case("old-row",changeOrder:n=>n["VerificationMessage"]=current[9..]);
        Case("old-ticket",changeResult:n=>n["VerificationMessage"]=current[9..]);
        Case("other-outcome",changeResult:n=>n["OutcomeKind"]=2);
        Case("changed-input",changeTool:n=>n["Observation"]!["Input"]!["Selections"]![0]!["OwnExploration"]!["ArmyGuid"]=694,effect:false);
        Case("wrong-load",before:n=>n["Meta"]!["LoadId"]="x",effect:false);
        Case("non-utc",after:n=>n["Meta"]!["CapturedAtUtc"]="1970-01-09T01:00:01+01:00",effect:false);
        Case("stale",after:n=>n["Meta"]!["SeatObservationSequence"]=59,effect:false);
        Case("roster-change",after:n=>Army(n)["Units"]![0]!["UnitGuid"]=853,effect:false);
        Case("other-frame",after:n=>n["Meta"]!["SandboxFrame"]=218,effect:false);
        Case("moved",before:n=>{Army(n)["Column"]=41;Army(n)["TileIndex"]=877;Cells(n)[0]!["Column"]=41;Cells(n)[0]!["TileIndex"]=877;});
        Case("zero-identity",before:n=>n["Meta"]!["EmpireGuid"]=0,after:n=>n["Meta"]!["EmpireGuid"]=0);
        Case("old-version",before:n=>n["Meta"]!["BridgeVersion"]="0.6.19",after:n=>n["Meta"]!["BridgeVersion"]="0.6.19");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("other-owner",n=>n["Meta"]!["EmpireGuid"]=9802),("wrap",n=>n["Meta"]!["WorldWrap"]=false),
            ("viewer-slot",n=>Army(n)["ViewerBattleSlot"]=0),("native-slot",n=>Army(n)["NativeBattleIndex"]=1),
            ("missing-slot",n=>Army(n).AsObject().Remove("NativeBattleIndex")),
            ("lock",n=>Army(n)["IsLocked"]=true),("unknown-lock",n=>Army(n)["IsLocked"]=null),
            ("combat",n=>Cond(n)["IsLockedByBattle"]=true),("retreat",n=>Army(n)["IsRetreating"]=true),
            ("busy",n=>Army(n)["State"]="Moving"),("unverified",n=>Cond(n)["OwnRosterVerified"]=false),
            ("no-route",n=>Cond(n)["HasGoToAction"]=false),("not-ready",n=>Cond(n)["CanFurtherGoToAction"]=false),
            ("unknown-ready",n=>Cond(n)["CanFurtherGoToAction"]=null),("count",n=>n["Military"]!["OwnArmyCount"]=2),
            ("total",n=>n["Military"]!["OwnArmiesTotalCount"]=2),("missing-armies",n=>n["Military"]!["OwnSquadrons"]=null),
            ("duplicate-person",n=>n["Military"]!["OwnSquadrons"]=JsonNode.Parse("""[{"Units":[{"UnitGuid":733}]}]""")),
            ("foreign",n=>n["Military"]!["VisibleForeignArmies"]=JsonNode.Parse("""[{"TileIndex":878,"ArmyGuid":300}]""")),
            ("foreign-id",n=>n["Military"]!["VisibleForeignArmies"]=JsonNode.Parse("""[{"TileIndex":34,"ArmyGuid":693}]""")),
            ("attacker",n=>n["Military"]!["ActiveBattles"]=JsonNode.Parse("""[{"AttackerMainArmyGuid":693}]""")),
            ("defender",n=>n["Military"]!["ActiveBattles"]=JsonNode.Parse("""[{"DefenderMainArmyGuid":693}]""")),
            ("report",n=>n["Military"]!["ActiveBattles"]=JsonNode.Parse("""[{"Report":{"Units":[{"ArmyGuid":693}]}}]""")),
            ("report-member",n=>n["Military"]!["ActiveBattles"]=JsonNode.Parse("""[{"Report":{"Units":[{"UnitGuid":694}]}}]""")),
            ("report-group",n=>n["Military"]!["ActiveBattles"]=JsonNode.Parse("""[{"Report":{"Defender":{"ArmyGuid":693},"Units":[]}}]""")),
            ("goal-turn",n=>Army(n)["GoToDestinationTurn"]=3),("negative-turn",n=>Army(n)["GoToDestinationTurn"]=-1),
            ("no-turn",n=>Army(n)["GoToDestinationTurn"]=null),("out",n=>Army(n)["GoToDestinationTileIndex"]=3268),
            ("current",n=>Army(n)["GoToDestinationTileIndex"]=878),("empty-goal",n=>Army(n)["GoToDestinationTileIndex"]=null),
            ("changed-goal",Redirect),
            ("fog",n=>Cells(n)[1]!["VisibilityState"]="ExploredFogged"),("wrong-xy",n=>Cells(n)[1]!["Column"]=47),
            ("no-tiles",n=>n["Map"]!["HexTilesIncluded"]=false),("wrong-flag",n=>Cells(n)[0]!["VisibleArmyGuid"]=666),
            ("zero-flag",n=>Cells(n)[0]!["VisibleArmyGuid"]=0),("ghost-flag",n=>Cells(n)[1]!["VisibleArmyGuid"]=693),
            ("double-goal",n=>Cells(n).Add(Cells(n)[1]!.DeepClone())),
            ("double-position",n=>Cells(n).Add(new JsonObject{["TileIndex"]=875,["Column"]=42,["Row"]=11}))}){
            Case("from-"+key,before:change);
            Case("to-"+key,after:change);
        }
    }
}
