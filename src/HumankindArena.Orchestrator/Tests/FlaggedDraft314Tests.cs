using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFlaggedDraft314Tests(Action<string,Action> run,Func<bool,EmpireCompleteHumanView> page)
    {
        const string tool="surrender_terms", id="synthetic-choice";
        const string flags="NotAvailable, NotEnoughToFulfillDemands";
        const string caution="E2 propose: selected vassalization flagged.";
        static SurrenderPropositionDto Draft(EmpireCompleteHumanView view)=>view.Diplomacy.SurrenderPropositions[0];
        static DiplomaticActionOptionDto Button(EmpireCompleteHumanView view,string name)=>
            view.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2).AvailableActions.Single(x=>x.Action==name);
        EmpireCompleteHumanView Read(bool later=false,decimal charge=6.5m,bool force=false)
        {
            var v=page(force);
            v.Meta.ObservationSequence=later?103:101;
            v.Meta.SeatObservationSequence=later?13:11;
            if(later)v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddMilliseconds(50);
            v.Diplomacy.GrievanceViewerEmpireIndex=v.Meta.EmpireIndex;
            foreach(var r in v.Diplomacy.MajorRelations)r.Conflict.EffectiveState="War";
            var d=Draft(v);
            d.WinnerWarScore=0;d.WinnerWarScoreExact=0;
            d.OverallDemandCost=0;d.IncludedDemandCost=0;d.IncludedTerritoriesCost=0;
            d.MustIncludeDemands=true;d.MoneyRetributionCount=0;d.MoneyRetributionWarCostPer=1;
            d.SubmissionIncluded=true;d.SubmissionWarCost=(float)charge;d.SubmissionWarCostExact=charge;
            d.SubmissionFailureFlags=flags;
            return v;
        }
        static JsonElement Menu(EmpireCompleteHumanView v)
        {
            var menu=SessionQuotaMenu.Show(EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),true,false),
                new Dictionary<string,int>());
            return JsonSerializer.SerializeToElement(menu.OpenAiTools[menu.ActiveToolNames.IndexOf(tool)])
                .GetProperty("function").GetProperty("parameters").GetProperty("properties");
        }
        static string Description(JsonElement menu)=>menu.GetProperty("op").GetProperty("description").GetString()!;
        static LlmToolCall Pick(bool submit)=>new(){Name=tool,Id=id,ArgumentsJson=submit?
            """{"empireId":2,"op":"propose","submit":true}""":
            """{"empireId":2,"op":"propose","submit":false,"vassalize":false}"""};
        static GameActionCommandDto Translate(LlmToolCall call,EmpireCompleteHumanView v)
        {
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson);
            var (error,command)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,tool,args,v);
            Assert(error==null && command!=null && SimulationOrderToolHandler.ValidateAgainstLiveState(command,v)==null &&
                SurrenderDecision.Capture(v,v.Meta.EmpireIndex,v.Meta.Turn).Check(command,v)==null,
                "The existing guard rejected a previously legal choice.");
            return command!;
        }

        foreach(decimal charge in new[]{0m,6.5m})
        {
            run("R314 surrender distinguishes an enabled proposal from selected term flags "+charge,()=>{
                var v=Read(charge:charge);
                var original=Read(charge:charge);
                Draft(original).SubmissionFailureFlags="None";
                var plain=Menu(original);var current=Menu(v);
                string detail=SurrenderBalance.DraftStatus(v,Draft(v));
                Assert(Description(current)==Description(plain)+" "+caution+" An enabled submit button does not validate the terms." &&
                    !Description(current).Contains("E3 propose: selected") &&
                    !Description(current).Contains(Draft(v).OfferReference) &&
                    plain.GetProperty("op").GetProperty("enum").GetRawText()==current.GetProperty("op").GetProperty("enum").GetRawText() &&
                    new[]{"empireId","submit","vassalize"}.All(k=>plain.GetProperty(k).GetRawText()==current.GetProperty(k).GetRawText()),
                    "The warning affected permissions, identity or another contact.");
                Assert(detail.Contains("Submit button enabled. Cancel available=True.") && detail.Contains("[ClientEstimate]") &&
                    detail.Contains("vassalize=false") && detail.Contains("op=cancel") &&
                    !detail.Contains("To send the reviewed draft") &&
                    SurrenderBalance.DraftStatus(original,Draft(original)).Contains("To send the reviewed draft") &&
                    SurrenderBalance.DraftStatus(v,v.Diplomacy.SurrenderPropositions[1]).Contains("To send the reviewed draft"),
                    "An estimate was promoted to a native result or unrelated actions changed.");
                foreach(bool send in new[]{false,true}){
                    var cmd=Translate(Pick(send),v);
                    Assert(cmd.Parameters.ContainsKey("vassalize")!=send &&
                        cmd.Parameters["review"]==SurrenderSelection.Review(Draft(v)),"The reviewed choice changed.");
                }
                var cancel=Translate(new(){Id=id,Name=tool,ArgumentsJson="""{"empireId":2,"op":"cancel"}"""},v);
                Assert(cancel.Parameters["op"]=="cancel","A cancellation became a term edit.");
            });
        }
        run("R314 surrender keeps a matching selection read-only",()=>{
            var v=Read();
            var call=new LlmToolCall{Id=id,Name=tool,
                ArgumentsJson="""{"empireId":2,"op":"propose","submit":false,"vassalize":true}"""};
            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("https://fixture.invalid/")});
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var outcome=new SimulationOrderToolHandler().ExecuteDecisionAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),v,
                SurrenderDecision.Capture(v,ctx.EmpireIndex,ctx.Turn),default).GetAwaiter().GetResult();
            Assert(outcome.Succeeded && outcome.AuditedActions.Count==0 && wire.Requests.Count==0 &&
                outcome.Feedback.StartsWith("Read only.") && outcome.Feedback.Contains("op=cancel") &&
                outcome.Feedback.EndsWith("No order sent."),"Reading the draft sent or suggested an order.");
        });

        static void BlockSubmit(EmpireCompleteHumanView v,bool warScore=false)
        {
            var button=Button(v,"ProposeToSurrender");
            button.IsAvailable=false;
            button.CanAfford=warScore;
            button.FailureFlags=warScore?"NotEnoughWarScore":"NotEnoughInfluence";
        }
        run("R314 surrender disabled submit stays blocked while the selected term remains editable",()=>{
            var v=Read(charge:0m);BlockSubmit(v);
            var original=Read(charge:0m);BlockSubmit(original);Draft(original).SubmissionFailureFlags="None";
            string detail=SurrenderBalance.DraftStatus(v,Draft(v));
            var menu=Menu(v);
            Assert(menu.GetRawText()==Menu(original).GetRawText() &&
                Description(menu).Contains("E2 propose: draft only (submit=true blocked).") &&
                !Description(menu).Contains(caution) && detail.Contains("Submit available=False, cancel available=True.") &&
                detail.Contains("Submission blocked (NotEnoughInfluence).") && !detail.Contains("Submit button enabled.") &&
                SurrenderBalance.FlaggedVoluntaryDraft(v,2)==null,"The blocked proposal acquired an enabled warning.");
            var edit=Translate(Pick(false),v);
            var cancel=Translate(new(){Id=id,Name=tool,ArgumentsJson="""{"empireId":2,"op":"cancel"}"""},v);
            Assert(edit.Parameters["review"]==SurrenderSelection.Review(Draft(v)) &&
                cancel.Parameters["op"]=="cancel","A disabled proposal affected an independent edit or cancellation.");
            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("https://fixture.invalid/")});
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var call=Pick(true);
            var result=new SimulationOrderToolHandler().ExecuteDecisionAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),v,
                SurrenderDecision.Capture(v,ctx.EmpireIndex,ctx.Turn),default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode=="InvalidTerms" && wire.Requests.Count==0 &&
                result.AuditedActions is [var action] && action.Res.OrderType=="PreFlightValidation" &&
                action.Res.PostOrderResponse==null && result.Feedback.Contains("No order sent.") &&
                result.Feedback.Contains("submit=true blocked (NotEnoughInfluence)") && !result.Feedback.Contains("Removal rejected."),
                "A disabled submission was sent or described as a removal.");
        });

        run("R314 surrender war score distinguishes a removal request from a submission",()=>{
            var v=Read();BlockSubmit(v,warScore:true);
            string detail=SurrenderBalance.DraftStatus(v,Draft(v));
            string menu=Description(Menu(v));
            Assert(detail.Contains("Submit available=False, cancel available=True.") &&
                detail.Contains("Submission blocked (NotEnoughWarScore).") &&
                detail.Contains("With submit=false, vassalize=false requests removal. Check the result.") &&
                detail.Contains("op=cancel") && !detail.Contains("to remove it.") &&
                menu.Contains("E2 propose: draft only (submit=true blocked).") && !menu.Contains(caution) &&
                SurrenderBalance.FlaggedVoluntaryDraft(v,2)==null,"The panel promised removal or enabled submission.");
            var edit=Translate(Pick(false),v);
            var cancel=Translate(new(){Id=id,Name=tool,ArgumentsJson="""{"empireId":2,"op":"cancel"}"""},v);
            Assert(!bool.Parse(edit.Parameters["vassalize"]) && !bool.Parse(edit.Parameters["submit"]) &&
                edit.Parameters["review"]==SurrenderSelection.Review(Draft(v)) && cancel.Parameters["op"]=="cancel" &&
                new SurrenderSelection{Other=2,Op="propose",Submit=true}.Check(v)!=null,
                "An edit was submitted or an independent cancellation was lost.");
        });

        string Probe(string mode,bool send=false,bool unavailable=false,decimal charge=6.5m,bool blocked=false,bool warScore=false)
        {
            var a=Read(charge:charge);var b=Read(true,charge);
            if(blocked && !send){BlockSubmit(a,warScore);BlockSubmit(b,warScore);}
            var call=Pick(send);var cmd=Translate(call,a);
            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("https://fixture.invalid/")});
            var ctx=new ToolSessionContext(a.Meta.Turn,a.Meta.EmpireIndex,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var r=new GameActionResultDto{
                ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderResponse="Invalid",PostOrderResponse="Invalid",
                PostOrderResponseValue=2,OrderType=send?"OrderDiplomaticAction":"OrderChangeSurrenderSubmissionState",
                Succeeded=false,IsTimeout=false,OutcomeKind=OrderOutcomeKind.Failed,Message="Original result.",
                ValidationStatus=unavailable?"Unavailable":"Rechecked",ValidationFrame=unavailable?null:a.Meta.SandboxFrame,
                EngineFailureFlags=unavailable?[]:send?["NotEnoughWarScore"]:["NotAvailable","NotEnoughToFulfillDemands"],
                ValidationReadings=unavailable?[]:[new(){Source=send?
                    "DepartmentOfForeignAffairs.GetDiplomaticActionFailureFlags":"SurrenderSubmissionDemand.FailureFlags"}]};
            if(unavailable)b.Meta.SandboxFrame++;
            if(blocked && !unavailable)
            {
                // The synthetic mask checks cardinality without assigning native bit values.
                var mask=new EngineFlags{EnumType="SyntheticTermFlags",MaskHex="0xA",
                    Names=["NotAvailable","NotEnoughToFulfillDemands"]};
                var term=new OrderValidationReading{Source="SurrenderSubmissionDemand.FailureFlags",Masks=[mask]};
                var check=new OrderValidationReading{Source="DepartmentOfForeignAffairs.ValidateOrderChangeSurrenderSubmissionState",
                    Accepted=false};
                r.ValidationReadings=[term,check];
                switch(mode){
                    case "empty-list":check.Masks=[];break;
                    case "term-only":r.ValidationReadings.RemoveAt(1);break;
                    case "verdict-only":r.ValidationReadings.RemoveAt(0);break;
                    case "accepted":check.Accepted=true;break;
                    case "unknown-verdict":check.Accepted=null;break;
                    case "foreign":check.Source="DepartmentOfForeignAffairs.ValidateOrderDiplomaticAction";break;
                    case "wrong-mask":term.Source="SurrenderTerritoryInfo.FailureFlags";break;
                    case "mask-verdict":term.Accepted=false;break;
                    case "mask-price":mask.Names=["NotEnoughInfluence"];r.EngineFailureFlags=["NotEnoughInfluence"];break;
                    case "wrong-flags":r.EngineFailureFlags=["NotAvailable"];break;
                    case "empty-mask":mask.MaskHex="0x0";break;
                    case "single-bit":mask.MaskHex="0x2";break;
                    case "extra-bit":mask.MaskHex="0xB";break;
                    case "reverse":Array.Reverse(mask.Names);r.EngineFailureFlags.Reverse();break;
                    case "mask-duplicate":term.Masks.Add(mask);break;
                    case "extra":r.ValidationReadings.Add(check);break;
                    case "wrong-button":Button(b,"ProposeToSurrender").FailureFlags="NotEnoughWarScore";break;
                    case "available":Button(b,"ProposeToSurrender").IsAvailable=true;break;
                    case "affordable":Button(b,"ProposeToSurrender").CanAfford=true;break;
                    case "unaffordable":Button(b,"ProposeToSurrender").CanAfford=false;break;
                    case "mixed-flags":Button(b,"ProposeToSurrender").FailureFlags="NotEnoughWarScore, NotAvailable";break;
                    case "other-block":BlockSubmit(b);break;
                    case "crossed-block":BlockSubmit(b);Draft(b).SubmissionWarCostExact=0;Draft(b).SubmissionWarCost=0;break;
                    case "cost-mirror":Draft(b).SubmissionWarCost=3;break;
                    case "cost-missing":Draft(b).SubmissionWarCostExact=null;break;
                    case "re-enabled":b=Read(true,charge);break;
                    case "previously-enabled":a=Read(charge:charge);break;
                    case "duplicate":b.Diplomacy.MajorRelations[0].AvailableActions.Add(Button(b,"ProposeToSurrender"));break;
                    case "submit":BlockSubmit(a);BlockSubmit(b);break;
                }
            }
            switch(mode){
                case "pending":r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                case "success":r.Succeeded=true;break;
                case "timeout":r.IsTimeout=true;break;
                case "post":r.PostOrderResponseValue=null;break;
                case "order":r.OrderType="OrderDiplomaticAction";break;
                case "id":r.ActionId="other";break;
                case "command":cmd.ActionId="other";break;
                case "review":cmd.Parameters["review"]="other";break;
                case "peer":call.ArgumentsJson="""{"empireId":3,"op":"propose","submit":false,"vassalize":false}""";break;
                case "add":call.ArgumentsJson="""{"empireId":2,"op":"propose","submit":false,"vassalize":true}""";break;
                case "origin":call.Name="diplomacy";break;
                case "flag-conflict":r.ValidationStatus="Unavailable";break;
                case "recheck":r.ValidationFrame=b.Meta.SandboxFrame+1;break;
                case "no-recheck":r.ValidationReadings.Clear();break;
                case "slot":Draft(b).ReceivesEdits=false;break;
                case "another":b.Diplomacy.SurrenderPropositions.Add(Draft(b));break;
                case "offer":Draft(b).OfferReference=new string('F',64);break;
                case "changed":Draft(b).SubmissionWarCostExact=3m;Draft(b).SubmissionWarCost=3;break;
                case "removed":Draft(b).SubmissionIncluded=false;break;
                case "missing":b.Diplomacy.SurrenderPropositions.Clear();break;
                case "disabled":Button(b,"ProposeToSurrender").IsAvailable=false;break;
                case "uncertain":Button(b,"CancelSurrenderProposition").FailureFlags="Unknown";break;
                case "wrong-side":Draft(b).EmpireToFill=2;break;
                case "prior-war":b.Diplomacy.MajorRelations[0].WarStartingTurn--;break;
                case "contact":b.Diplomacy.MajorRelations[0].IsFullyKnown=false;break;
                case "roster":b.Meta.EmpireGuid++;break;
                case "observer":b.Meta.ObservationSequence=a.Meta.ObservationSequence;break;
                case "seat-clock":b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                case "frame":b.Meta.SandboxFrame--;break;
                case "stamp":b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                case "offset":b.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1));break;
                case "game":b.Meta.GameId+="-changed";break;
                case "load":b.Meta.LoadId+="-changed";break;
                case "turn":b.Meta.Turn++;break;
                case "seat":b.Meta.EmpireIndex++;break;
                case "old":b.Meta.BridgeVersion="0.6.19";break;
                case "failed":ctx.MarkRefreshFailed();break;
            }
            string prior=JsonSerializer.Serialize(new{cmd,r});
            string note=DiplomacyAgreementOptions.RejectedSurrender(ctx,call,cmd,r,a,mode=="no-read"?null:b);
            Assert(wire.Requests.Count==0 && prior==JsonSerializer.Serialize(new{cmd,r}),
                "Reading the two observations changed the command or receipt.");
            return note;
        }
        foreach(var item in new[]{("zero",false,false,0m),
            ("remove",false,false,6.5m),("send",true,false,6.5m),("unknown",false,true,6.5m)}){
            run("R314 surrender refused "+item.Item1,()=>{
                var (label,send,lost,cost)=item;
                string line=Probe(label,send,lost,cost);
                Assert(line.Length is >0 and <=180 && line.Contains("vassalization still selected and flagged") &&
                    line.Contains(send?"Proposal rejected.":"Removal rejected. No proposal sent.") &&
                    line.Contains("Reason unconfirmed.")==lost && !line.Contains("NotEnough") &&
                    !line.Contains("submit=true") && line.Contains("Cancel is separate."),"The order and term were conflated.");
            });
        }
        foreach(string mode in new[]{"rechecked","empty-list","reverse"})
            run("R314 surrender disabled submit keeps its own rejection separate "+mode,()=>{
                string note=Probe(mode,charge:0m,blocked:true);
                Assert(note.Length is >0 and <=180 && note.StartsWith(" Removal rejected. No proposal sent. E2 draft F") &&
                    note.Contains("vassalization still selected and flagged. Submit blocked separately.") &&
                    note.EndsWith("Recheck the draft. Cancel is separate.") &&
                    !note.Contains("Influence") && !note.Contains("NotEnough") && !note.Contains("No order sent.") &&
                    !note.Contains("Proposal rejected."),"A blocked proposal was conflated with the rejected edit.");
            });
        foreach(string mode in new[]{"term-only","verdict-only","accepted","unknown-verdict","foreign","wrong-mask",
            "mask-verdict","mask-price","wrong-flags","empty-mask","mask-duplicate","extra","wrong-button","available",
            "affordable","re-enabled","previously-enabled","duplicate","submit","positive-charge","unavailable",
            "review","offer","roster","load","prior-war","observer","seat-clock","stamp","recheck","post","order",
            "id","failed","no-read","uncertain","removed","slot","old","single-bit","extra-bit"})
            run("R314 surrender rejects an unbound blocked-submit removal "+mode,()=>{
                string note=Probe(mode,send:mode=="submit",unavailable:mode=="unavailable",
                    charge:mode=="positive-charge"?6.5m:0m,blocked:true);
                Assert(note=="","A blocked submission supplied evidence for the edit: "+mode);
            });
        foreach(string mode in new[]{"rechecked","empty-list","reverse"})
            run("R314 surrender war score reports a rejected removal separately "+mode,()=>{
                string note=Probe(mode,blocked:true,warScore:true);
                Assert(note.Length<=180 && note==$" Removal rejected. No proposal sent. E2 draft F{Read().Meta.SandboxFrame}: "+
                    "vassalization still selected and flagged. Submit blocked separately. Recheck the draft. Cancel is separate.",
                    "The failed edit was lost or the submission flags were used as its cause.");
            });
        foreach(string mode in new[]{"zero-cost","cost-mirror","cost-missing","changed","crossed-block","other-block",
            "mixed-flags","unaffordable","available","re-enabled","previously-enabled","duplicate","term-only",
            "verdict-only","accepted","unknown-verdict","wrong-mask","foreign","wrong-flags","single-bit","extra-bit",
            "unavailable","pending","timeout","recheck","no-read","seat-clock","stamp","offer","review","slot","removed"})
            run("R314 surrender war score withholds an unbound removal "+mode,()=>{
                string note=Probe(mode,unavailable:mode=="unavailable",charge:mode=="zero-cost"?0m:6.5m,blocked:true,warScore:true);
                Assert(note=="","Unbound removal under a war score block: "+mode);
            });
        foreach(string mode in new[]{"pending","success","timeout","post","order","id","command","review",
            "peer","add","origin","flag-conflict","recheck","no-recheck","slot","another","offer","changed",
            "removed","missing","disabled","uncertain","wrong-side","prior-war","contact","roster","observer",
            "seat-clock","frame","stamp","offset","game","load","turn","seat","old","failed","no-read"})
            run("R314 surrender withholds unbound note "+mode,()=>Assert(Probe(mode)=="","Unbound draft: "+mode));
        foreach(string mode in new[]{"force","unknown","missing","partial","price","score","debt","old","unselected",
            "unread","twin","occupied","frozen","wrong-side","reversed"}){
            run("R314 surrender keeps other draft cases "+mode,()=>{
                var v=Read(force:mode=="force");var d=Draft(v);
                switch(mode){
                    case "unknown":d.SubmissionFailureFlags="NotAvailable, Other";break;
                    case "missing":d.SubmissionFailureFlags="";break;
                    case "partial":d.IncludedTermsComplete=false;break;
                    case "price":d.SubmissionWarCost=5;break;
                    case "score":d.WinnerWarScore=3;d.WinnerWarScoreExact=3;break;
                    case "debt":d.MoneyRetributionCount=1;break;
                    case "old":v.Meta.BridgeVersion="0.6.19";break;
                    case "unselected":d.SubmissionIncluded=false;break;
                    case "unread":v.UnavailableSections.Add("Domain10.Diplomacy");break;
                    case "twin":v.Diplomacy.SurrenderPropositions.Add(d);break;
                    case "occupied":d.IncludedTerritoryIndices.Add(4);d.TerritoryTerms.Single().Included=true;break;
                    case "frozen":d.ReceivesEdits=false;break;
                    case "wrong-side":d.LoserEmpireIndex=3;break;
                    case "reversed":d.SubmissionFailureFlags="NotEnoughToFulfillDemands, NotAvailable";break;
                }
                Assert((SurrenderBalance.FlaggedVoluntaryDraft(v,2)!=null)==(mode=="reversed"),
                    "A different or incomplete term acquired the warning.");
            });
        }
    }
}
