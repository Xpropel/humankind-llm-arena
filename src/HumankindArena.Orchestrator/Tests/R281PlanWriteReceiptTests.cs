using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static int RunPlanWriteReceipt281Controls()
    {
        int n=0;
        void Check(bool ok,string name){Assert(ok,"PlanReceipt281 "+name);n++;}
        static string Part(string key,int n)=>key+new string('X',n-key.Length);
        const string legacy="SUCCESS: Updated [L4] Strategic Notebook (Turn=63, Pinned=1, Chronicle=1; omitted sections preserved).";
        const string exact="SUCCESS: [L4] Set only strategy, cityPlan, techAndSociety. No new pin/note. T63 Pinned=1, Chronicle=1.";
        const string tick="\n\n[T63 E0 turn response 9/80] 72 response(s) left including this one.";
        string? Sample(string edit)
        {
            var v=Batch2BaseView(0);
            var m=v.Meta;
            m.GameId="game";m.LoadId="load";m.EmpireGuid=5;m.EmpireIndex=0;
            m.Turn=63;m.SandboxFrame=40;m.SeatObservationSequence=15;m.BridgeVersion="0.6.20";
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(1);m.WorldSeed=null;m.IsAlive=true;
            v.UnavailableSections=[];
            v.MemoryScratchpad=new(){EmpireIndex=0,UpdatedTurn=62,StrategicGoals="old plan",
                GrudgeAndPromiseLedger="preserved ledger",RecentTurnNotes=["[T62] previous"]};
            string strategy=Part("strategy-secret",edit=="Limit"?2000:edit=="Soft"?2001:edit=="Hard"?3201:727);
            string city=Part("city-secret",1161),tech=Part("tech-secret",523);
            if(edit=="Trim")city="  "+city+"\t";
            if(edit=="Blank")tech=" ";
            if(edit=="Quoted")strategy="old [Prior buyout T] and a quoted heading\n### [L4.6]";
            if(edit=="Repeated")v.MemoryScratchpad.StrategicGoals=strategy;
            string raw=JsonSerializer.Serialize(new{techAndSociety=tech,cityPlan=city,strategy});
            var call=new LlmToolCall{Id="token",Name="save_notes",ArgumentsJson=raw};
            var args=TurnToolCatalog.ParseArgumentsToStringMap(call.Name,raw);
            // A null directory uses the in-memory producer and does not persist a notebook.
            var (book,warnings)=EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(null,v,m.Turn,strategy,city,tech);
            book.PinnedMilestones.Add("[T62] private milestone");
            var mirror=new GameActionCommandDto{ActionId=call.Id,ActionType="update_strategic_scratchpad",
                Parameters=new(){
                    ["strategicGoals"]="[STRATEGY] "+book.GrandStrategyAndEraPlan+"\n\n[CITIES] "+
                        book.CityAndEconomyPlan+"\n\n[TECH/SOCIETY] "+book.ResearchSocietyAndReligionPlan,
                    ["grudgeAndPromiseLedger"]=book.DiplomacyAndMilitaryLedger,["turnNote"]=""}};
            var ticket=new GameActionResultDto{ActionId=call.Id,ActionType=mirror.ActionType,Succeeded=true,
                OrderType="EmpireMemoryScratchpad",OrderResponse="NotGameOrder"};
            switch(edit){
                case "Field":book.CityAndEconomyPlan+="!";break;
                case "Arg":args["cityPlan"]="changed";break;
                case "Alias":call.ArgumentsJson=raw.Replace("\"strategy\":","\"goals\":");break;
                case "Case":call.ArgumentsJson=raw.Replace("\"strategy\":","\"Strategy\":");break;
                case "Note":call.ArgumentsJson=raw[..^1]+",\"note\":\"\"}";break;
                case "Pin":call.ArgumentsJson=raw[..^1]+",\"pinMilestone\":\"sentinel\"}";break;
                case "Ledger":call.ArgumentsJson=raw[..^1]+",\"diplomacy\":\"sentinel\"}";break;
                case "Unknown":call.ArgumentsJson=raw[..^1]+",\"author\":\"sentinel\"}";break;
                case "Drop":args.Remove("cityPlan");break;
                case "Double":call.ArgumentsJson=raw[..^1]+",\"strategy\":\"again\"}";break;
                case "Malformed":call.ArgumentsJson=raw[..^1];break;
                case "Type":call.ArgumentsJson=JsonSerializer.Serialize(new{techAndSociety=tech,cityPlan=city,strategy=1});break;
                case "OtherBook":book.EmpireIndex=1;break;
                case "Seat":m.EmpireIndex=1;break;
                case "Turn":m.Turn++;break;
                case "Past":book.LastUpdatedTurn--;break;
                case "Game":book.GameId="changed";break;
                case "Load":book.LoadId="changed";break;
                case "Old":m.BridgeVersion="0.6.19";break;
                case "Clock":m.CapturedAtUtc=default;break;
                case "UnknownOwner":m.EmpireGuid=0;break;
                case "Missing":v.UnavailableSections.Add("notes");break;
                case "OtherTool":call.Name="end_turn";break;
                case "OtherOrder":mirror.ActionId="another";break;
                case "WrongReceipt":ticket.ActionId="another";break;
                case "WrongAction":ticket.ActionType="other";break;
                case "OldMirror":mirror.Parameters["strategicGoals"]="old plan";break;
                case "Diplomacy":mirror.Parameters["grudgeAndPromiseLedger"]="other";break;
                case "TurnNote":mirror.Parameters["turnNote"]="authored";break;
                case "NoKey":mirror.Parameters.Remove("turnNote");break;
                case "Failed":ticket.Succeeded=false;break;
                case "Declined":ticket.Succeeded=false;ticket.OrderResponse="InvalidParameters";ticket.OrderType="";break;
                case "Pending":ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                case "Timeout":ticket.IsTimeout=true;break;
                case "Order":ticket.OrderType="OrderEmpireReady";break;
                case "Ready":ticket.OrderResponse="Valid";break;
                case "Post":ticket.PostOrderResponse="Valid";ticket.PostOrderResponseValue=1;break;
                case "Flag":ticket.EngineFailureFlags=["wrong"];break;
                case "Failure":ticket.FailureCode="wrong";break;
                case "Empty":book.PinnedMilestones.Clear();book.TurnChronicle.Clear();break;
            }
            string? Describe()=>PlanWriteReceipt.Describe(0,63,v,call,args,book,mirror,ticket);
            string? text=Describe();
            if(edit=="Exact"){
                Check(warnings.Count==0 && book.LastUpdatedTurn==63 &&
                    book.GrandStrategyAndEraPlan.Length==727 && book.CityAndEconomyPlan.Length==1161 &&
                    book.ResearchSocietyAndReligionPlan.Length==523,"three full local sections");
                Check(book.TurnChronicle is ["[T62] previous"] && book.CurrentTurnFragments.Count==0 &&
                    book.DiplomacyAndMilitaryLedger=="preserved ledger" && mirror.Parameters["turnNote"]=="","omissions");
                Check(OrderAudit.Kind(ticket)==OrderAudit.Meta && OrderAudit.VerifiedActions([ticket])==0,"meta only");
                Check(Describe()==text && text==exact && exact.Length==legacy.Length &&
                    exact.Length==102 && exact.Length+tick.Length==171,"one bounded line");
                var shown=EmpireTurnToolSession.FramePlayerPanel(call,v,exact);
                var signed=ToolDeliveryProof.Capture(shown,0,63,v,v,call.Name,call.ArgumentsJson)!;
                Check(shown==exact && signed.BodyChars==102 && signed.InputObservation==15 &&
                    signed.ReturnedObservation==15 && signed.HasFullBody(exact+tick),"new prefix and tail split");
                Check(!signed.HasFullBody(legacy+tick) && !signed.HasFullBody(exact+"X") &&
                    !ToolDeliveryProof.Capture(legacy,0,63,v,v)!.HasFullBody(exact+tick),"no historical substitution");
                EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(book,63,"summary",true);
                Check(book.TurnChronicle is ["[T62] previous","[T63] summary"] && book.CurrentTurnFragments is ["summary"],
                    "later end summary is independent");
            }
            return text;
        }
        foreach(string edit in new[]{"Exact","Trim","Limit","Quoted","Repeated"})
            Check(Sample(edit)==exact,"fixed non-disclosing text "+edit);
        Check(Sample("Empty")==exact.Replace("Pinned=1, Chronicle=1","Pinned=0, Chronicle=0"),"zero totals");
        foreach(string edit in new[]{"Field","Arg","Alias","Case","Blank","Soft","Hard","Note","Pin",
            "Ledger","Unknown","Drop","Double","Malformed","Type","OtherBook","Seat","Turn","Past","Game","Load",
            "Old","Clock","UnknownOwner","Missing","OtherTool","OtherOrder","WrongReceipt","WrongAction","OldMirror",
            "Diplomacy","TurnNote","NoKey","Failed","Declined","Pending","Timeout","Order","Ready","Post","Flag","Failure"})
            Check(Sample(edit)==null,"preserve existing response "+edit);
        return n;
    }
}
