using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static (bool Accepted,bool Details,bool Ambiguous) MatchPriorRow(string[] candidates,string name,int frame,string generic,string detailed)
    {
        // Same name can appear more than once. Only a unique receipt at this
        // frame can speak for this group, even if one duplicate looks perfect.
        string prefix=name+" ",stamp=" F"+frame;
        var found=candidates.Where(s=>s.StartsWith(prefix,StringComparison.Ordinal) &&
            s.Contains(" verified=",StringComparison.Ordinal) && (s.EndsWith(stamp,StringComparison.Ordinal) ||
                s.Contains(stamp+" ",StringComparison.Ordinal))).Take(2).ToArray();
        if(found.Length!=1)return (false,false,found.Length>1);
        bool details=detailed!=generic && found[0]==detailed;
        return (details || found[0]==generic,details,false);
    }

    static string[] PriorSegments(string message)
    {
        var lines=message.Split(" | ");
        if(lines.Length!=12)return lines;
        int i=lines[^1].LastIndexOf(" (+",StringComparison.Ordinal);
        if(i>0 && lines[^1].EndsWith(" more tools)",StringComparison.Ordinal)){
            var tail=lines[^1][i..];
            if(tail.Length>15 && int.TryParse(tail[3..^12],System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var count) && count>0 && tail==$" (+{count} more tools)")
                lines[^1]=lines[^1][..i];
        }
        return lines;
    }

    static bool LaterResponse(int prior,int next)=>prior>0 && next>prior;

    void AuditLedger()
    {
        ConfirmProjectStops();
        ConfirmUnconfirmedSiteStops();
        var roster=calls.ToLookup(x=>x.I("CallSequence"));
        var receipts=tools.Where(t=>t.I("OrderRows")>0).ToLookup(t=>t.S("ReceiptId"));
        var grouped=orders.Where(a=>a.S("Outcome")!="TurnControl").ToLookup(a=>a.S("ReceiptId"));
        var actionKeys=orders.ToLookup(x=>(x.I("Turn"),x.I("EmpireIndex"),x.S("ActionId"),x.S("ActionType")));
        var viewNumbers=views.Select(x=>x.I("Seq")).ToArray();
        var seqs=calls.Select(x=>x.I("CallSequence")).ToArray();
        void Count(string name,int expected,int actual)=>CheckValue("Conservation",0,-1,0,-1,name,expected.ToString(),actual.ToString(),
            live && actual!=expected?"Pending":null);
        Count("CallsWithDistinctSequence",calls.Length,seqs.Where(n=>n>0).Distinct().Count());
        Count("OrphanToolRows",0,tools.Count(x=>roster[x.I("ProviderCallSequence")].Count()!=1));
        Count("OrphanOrderRows",0,orders.Count(x=>x.S("Outcome")!="TurnControl" &&
            (x.S("ReceiptId")=="" || receipts[x.S("ReceiptId")].Count()!=1)));
        Count("OrphanViewRows",0,views.Count(x=>!stoppedFrames.Contains(x.I("Seq")) && actionKeys[(x.I("Turn"),x.I("Seat"),x.S("ActionId"),x.S("ActionType"))].Count()!=1));
        Count("ViewSequences",views.Length,viewNumbers.Where(n=>n>0 && n<=views.Length).Distinct().Count());
        Count("AmbiguousActionIDs",0,actionKeys.Count(g=>g.Count()!=1 || g.Key.Item3==""));
        if(!live){
            Count("ManifestCalls",m.I("TotalLlmCalls"),calls.Length);
            Count("ManifestTools",m.I("TotalToolCalls"),tools.Length);
            Count("ManifestCommands",m.I("TotalCommandsExecuted"),orders.Length);
            Count("ManifestReleases",m.I("TurnControlRows"),orders.Count(a=>a.S("Outcome")=="TurnControl"));
            Count("ManifestNotes",m.I("NonGameRows"),orders.Count(a=>a.S("Outcome")=="NotGameOrder"));
            Count("ManifestApplied",m.I("AppliedOrders"),orders.Count(a=>a.S("Outcome")=="Applied"));
            Count("ManifestFailed",m.I("TotalCommandsFailed"),orders.Count(a=>!a.B("Succeeded")));
        }
        var ending=tools.Where(x=>x.B("Succeeded") && x.B("IsEndTurnGate"))
            .Select(x=>x.I("ProviderCallSequence")).ToHashSet();
        foreach(var group in receipts){
            if(group.Key=="" || group.Count()!=1)continue;
            var tool=group.Single();
            int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");string name=tool.S("ToolName");
            var witness=tool.P("Observation");
            var rows=grouped[group.Key].ToArray();
            int frame=witness.I("ReturnedFrame");
            void Test(string kind,bool valid)=>CheckValue("ReceiptLink",t,e,r,frame,name+"."+kind,"ok",valid?"ok":"invalid",
                live&&rows.Length<tool.I("OrderRows")?"Pending":null);
            Test("Scope",witness.S("GameId")==game && witness.S("LoadId")==load && witness.I("EmpireIndex")==e &&
                witness.I("Turn")==t && witness.I("InputFrame")>=0 && rows.Length==tool.I("OrderRows"));
            Test("OrderIDs",rows.Length>0 && rows.Select(x=>x.S("ActionId")).SequenceEqual(witness.List("ActionIds").Select(x=>x.Value())) &&
                rows.All(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.S("ToolCallId")==tool.S("ToolCallId")));
            int verified=rows.Count(x=>x.S("Outcome")=="Applied" && SuccessfulOrder(x));
            Test("VerifiedCount",tool.I("VerifiedActions")==verified);
            if(verified==0)continue;
            if(tool.P("Delivery").Known())
                Test("FrameReceipt",tool.At("Delivery.InputFrame").D()==witness.I("InputFrame") &&
                    tool.At("Delivery.ReturnedFrame").D()==frame && frame>=witness.I("InputFrame"));
            bool stopped=name=="city_queue" && tool.S("ErrorCode")=="PlacementUnverified" && provenSplits.Contains((t,e,rows[0].S("ActionId")));
            if(verified==rows.Length && (tool.B("Succeeded") || stopped) && ending.Contains(tool.I("ProviderCallSequence"))){
                bool linked=witness.S("GameId")==game && witness.S("LoadId")==load && witness.I("EmpireIndex")==e &&
                    witness.I("Turn")==t && witness.I("InputFrame")>=0 && frame>witness.I("InputFrame") &&
                    tool.At("Delivery.ReturnedFrame").D()==frame && tool.At("Delivery.InputFrame").D()==witness.I("InputFrame") &&
                    rows.Length==tool.I("OrderRows") && tool.I("VerifiedActions")==verified &&
                    rows.Select(x=>x.S("ActionId")).SequenceEqual(witness.List("ActionIds").Select(x=>x.Value())) &&
                    rows.All(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.S("ToolCallId")==tool.S("ToolCallId"));
                CheckNextPrompt(t,e,r,frame,name,rows,tool,linked,Request,DecodeVerifiedView);
            }
        }
    }

    void CheckNextPrompt(int t,int e,int r,int frame,string name,J[] rows,J tool,bool linked,
        Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        var next=calls.Where(c=>c.I("Turn")==t+1 && c.I("EmpireIndex")==e && Valid(c))
            .OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
        var action=rows[0];var p=action.P("Parameters");
        bool evt=name=="resolve_event" && action.S("ActionType")=="choose_narrative_event" && rows.Length==1;
        var marker=$"- [Final batch T{t} E{e}] ";
        var suffix=". Prior observations only. Check the current state for arrival and completion.";
        var openingDoc=next.Known()?request(next):default;
        string body=next.Known()?openingDoc.List("messages").FirstOrDefault(m=>m.S("role")=="user").S("content"):"";
        var lines=body.Split('\n').Select(s=>s.TrimEnd('\r')).ToArray();
        int heading=Array.FindIndex(lines,x=>x.StartsWith("## [L4] Persistent Cross-Turn Strategic Memory Notebook",StringComparison.Ordinal));
        int limit=heading<0?-1:Array.FindIndex(lines,heading+1,x=>x.StartsWith("- _Soft target:",StringComparison.Ordinal) ||
            x.StartsWith("### ",StringComparison.Ordinal) || x.StartsWith("## [",StringComparison.Ordinal));
        var messages=heading>=0 && limit>heading?lines[(heading+1)..limit].Where(s=>s.StartsWith(marker,StringComparison.Ordinal) &&
            s.EndsWith(suffix,StringComparison.Ordinal)).ToArray():[];
        string choice=evt?$" eventId={p.P("eventGuid").Value()} choice={p.P("choiceIndex").Value()}":"";
        string generic=$"{name} verified={rows.Length} F{frame}";
        bool culture=name is "advance_era" or "culture_transition" && rows.Length==1;
        bool movement=name=="move_army" && rows.Length==1 && action.S("ActionType")=="move_army";
        if(culture){
            string desired=p.S(name=="culture_transition"?"expectedCulture":"factionName");
            string phase=action.S("ActionType")=="cancel_culture_change"?"cleared":
                bool.TryParse(p.P("confirm").Value(),out var confirm) && !confirm?"reserved":"confirmed";
            choice=$" nextCulture={desired} reservation={phase}";
        }
        if(movement){
            var stage=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.S("ActionId")==action.S("ActionId") &&
                x.S("Stage")=="post_settle" && x.I("SandboxFrame")==frame).ToArray();
            if(stage.Length==1 && int.TryParse(p.P("tileIndex").Value(),out int tile)){
                var now=ReadView(stage[0].S("RelativePath"),t,e,frame,stage[0].S("Sha256"),false);
                var key=p.P("armyGuid").Value();
                var actor=now.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==key &&
                    a.I("OwnerEmpireIndex")==e).ToArray();
                int width=now.P("Meta").I("WorldWidth");
                if(width>0 && actor.Length==1){
                    var a=actor[0];
                    string status=a.I("TileIndex")==tile?"arrived":"in-transit";
                    choice=$" armyId={key} observed=({a.I("Column")},{a.I("Row")}) target=({tile%width},{tile/width}) {status}";
                }
            }
        }
        bool queue=name is "city_queue" or "research_queue";
        if(queue)choice=FinalEdits(tool,rows,frame);
        bool workers=name=="city_workers" && linked && rows.Length==1;
        if(workers)choice=LastWorkerDetail(t,e,frame,tool,action,next);
        bool expert=name=="city_admin" && linked && rows.Length==1 && action.S("OrderType")=="OrderSetAssignmentPolicyExpert";
        if(expert)choice=LastExpertDetail(t,e,frame,tool,action,next);
        var candidates=messages.Length==1 ? PriorSegments(messages[0][marker.Length..^suffix.Length]):Array.Empty<string>();
        bool info=name=="diplomacy" && linked && rows.Length==1 && p.S("action")=="ProposeInformationAgreement" &&
            candidates.Any(x=>x.StartsWith("diplomacy proposed Information=",StringComparison.Ordinal));
        if(info && EditMemoryHeader(openingDoc,t,e,candidates))choice=EarlierInformation(t,e,frame,tool,action,next);
        bool explore=name=="auto_explore" && linked && rows.Length==1 &&
            candidates.Any(x=>x.StartsWith("auto_explore armyId=",StringComparison.Ordinal));
        if(explore)choice=EarlierExplore(tool,action,frame,next,openingDoc,candidates,request,read);
        string expected=$"{name}{choice} verified={rows.Length} F{frame}";
        string? state=!next.Known()?(live?"Pending":m.I("LastRecordedTurn")<=t?"TerminalHorizon":"NoFollowingRequest"):
            messages.Length==0?"NotReported":messages.Length>1?"Ambiguous":null;
        var (accepted,details,ambiguous)=MatchPriorRow(candidates,name,frame,generic,expected);
        if(ambiguous)state="Ambiguous";
        if(next.Known() && !LaterResponse(tool.I("ProviderCallSequence"),next.I("CallSequence"))){
            state="InvalidSequence";accepted=false;details=false;
        }
        if(evt || !tool.B("Succeeded"))accepted=details;
        if(state==null && accepted && (!linked || !RememberBoundPrompt(tool,rows,frame,details))){
            state="UnboundOrder";accepted=false;details=false;
        }
        if(queue)priorEvidence.Add(new{Turn=t,Seat=e,Round=r,Frame=frame,Name=name,Sequence=tool.I("ProviderCallSequence"),
            NextCall=next.Known()?(int?)next.I("CallSequence"):null,OrderCount=rows.Length,Identified=choice!="",
            Status=state??(details?"Exact":accepted?"CountOnly":"Mismatch"),Partial=!tool.B("Succeeded")});
        CheckValue("NextPromptReceipt",t,e,r,frame,name,"bound",accepted?"bound":"different",state);
        bool genericCountOnly=state==null && accepted && !details;
        if(evt || movement || culture || queue || genericCountOnly || ((workers || expert || info || explore) && choice.Length>0))CheckValue("NextPromptDetail",t,e,r,frame,name,"specific",
            details?"specific":"different",state??(accepted&&!details?"CountOnly":null));
    }
}
