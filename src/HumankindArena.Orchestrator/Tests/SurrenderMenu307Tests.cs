using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSurrenderMenu307Tests(Action<string,Action> run,Func<bool,EmpireCompleteHumanView> page)
    {
        const string name="surrender_terms";
        const string preflight="ERROR [InvalidTerms]: No order sent. ";
        static string Hint(string op)=>$"E2 {op}: draft only (submit=true blocked).";
        static DiplomaticActionOptionDto Button(EmpireCompleteHumanView v,string action)=>
            v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2).AvailableActions.Single(x=>x.Action==action);
        static void Block(DiplomaticActionOptionDto a,string flag)
        {
            a.IsAvailable=false;
            a.CanAfford=flag!="NotEnoughInfluence";
            a.FailureFlags=flag;
        }
        EmpireCompleteHumanView View(bool force=false,string? flag="NotEnoughInfluence")
        {
            var v=page(force);
            v.Diplomacy.GrievanceViewerEmpireIndex=v.Meta.EmpireIndex;
            foreach(var r in v.Diplomacy.MajorRelations)r.Conflict.EffectiveState="War";
            if(flag!=null)Block(Button(v,force?"DeclareSurrender":"ProposeToSurrender"),flag);
            return v;
        }
        static JsonElement Menu(EmpireCompleteHumanView v,bool wake=false)
        {
            var palette=SessionQuotaMenu.Show(EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),true,wake),
                new Dictionary<string,int>());
            return JsonSerializer.SerializeToElement(palette.OpenAiTools[palette.ActiveToolNames.IndexOf(name)])
                .GetProperty("function").GetProperty("parameters").GetProperty("properties");
        }
        static string Description(JsonElement schema)=>schema.GetProperty("op").GetProperty("description").GetString()!;
        static LlmToolCall Call(string op,bool submit,int peer=2)=>new(){Id="synthetic-choice",Name=name,
            ArgumentsJson=JsonSerializer.Serialize(new{empireId=peer,op,submit})};
        static ToolProcessOutcome Execute(EmpireCompleteHumanView v,LlmToolCall call)
        {
            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("https://fixture.invalid/")});
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var result=new SimulationOrderToolHandler().ExecuteDecisionAsync(ctx,call,TurnToolCatalog.AllSpecs[name],
                TurnToolCatalog.ParseArgumentsToStringMap(name,call.ArgumentsJson),v,
                SurrenderDecision.Capture(v,ctx.EmpireIndex,ctx.Turn),default).GetAwaiter().GetResult();
            Assert(wire.Requests.Count==0 && ReferenceEquals(v,result.UpdatedView),"Preflight sent a request or changed the view.");
            return result;
        }
        static string Rejection(EmpireCompleteHumanView v,LlmToolCall call)
        {
            var result=Execute(v,call);
            Assert(!result.Succeeded && result.ErrorCode=="InvalidTerms" && result.AuditedActions is [var a] &&
                a.Cmd.ActionType=="configure_surrender_terms" && a.Res.ActionId==call.Id &&
                a.Res.OrderType=="PreFlightValidation" && a.Res.OrderResponse=="InvalidTerms" &&
                !a.Res.Succeeded && a.Res.PostOrderResponse==null && a.Res.PostOrderResponseValue==null &&
                result.Feedback==a.Res.Message,"The rejection or its disposition changed.");
            return result.Feedback;
        }

        foreach(bool force in new[]{false,true})
        {
            string op=force?"force":"propose";
            run("R307 surrender menu preserves "+op+" editing and a different peer's submission",()=>
            {
                var v=View(force);
                var enabled=View(force,null);
                var before=Menu(enabled);
                var after=Menu(v);
                string original=Description(before),hint=Description(after);
                Assert(hint==original+" "+Hint(op) && !hint.Contains("E3 propose: draft only") &&
                    !hint.Contains(v.Diplomacy.SurrenderPropositions[0].OfferReference) &&
                    before.GetProperty("op").GetProperty("enum").GetRawText()==after.GetProperty("op").GetProperty("enum").GetRawText() &&
                    before.GetProperty("empireId").GetRawText()==after.GetProperty("empireId").GetRawText() &&
                    before.GetProperty("submit").GetRawText()==after.GetProperty("submit").GetRawText(),
                    "The final palette lost a restriction, changed a legal option, or disclosed a review.");
                foreach(var (snapshot,call) in new[]{(enabled,Call(op,true)),(v,Call("propose",true,3))})
                {
                    var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,name,
                        TurnToolCatalog.ParseArgumentsToStringMap(name,call.ArgumentsJson),snapshot);
                    Assert(error==null && cmd!=null && SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,snapshot)==null &&
                        SurrenderDecision.Capture(snapshot,1,snapshot.Meta.Turn).Check(cmd,snapshot)==null,
                        "An available submission was blocked.");
                }
                var read=Execute(v,Call(op,false));
                Assert(read.Succeeded && read.AuditedActions.Count==0 && read.Feedback.StartsWith("Read only.") &&
                    read.Feedback.Contains("Submit available=False"),"The existing draft should still be readable.");
            });
            run("R307 surrender preflight identifies only the selected "+op+" button",()=>
            {
                var v=View(force);
                var error=Rejection(v,Call(op,true));
                Assert(error==preflight+$"E2 {op}: submit=true blocked (NotEnoughInfluence). Check view_panel(tab=\"diplomacy\",targetId=\"2\").",
                    "A blocked submission lost its peer, disposition or button status.");
            });
        }
        run("R307 surrender stale force opening does not imply a rejected submission",()=>
        {
            var v=View(true,null);
            v.Diplomacy.SurrenderPropositions.RemoveAt(0);
            Block(Button(v,"AllowToForceOtherToSurrender"),"WrongForceOtherToSurrenderState");
            var error=Rejection(v,Call("force",false));
            Assert(error.StartsWith(preflight+"No current surrender control for E2 on your side.") &&
                error.Contains("Do not repeat") && !error.Contains("submit=true") && !error.Contains("NotEnoughInfluence") &&
                !Description(Menu(v)).Contains(Hint("force")),"A stale opening acquired a submission diagnosis.");
        });
        run("R307 surrender preflight does not suggest locked individual terms",()=>
        {
            var v=View(true,"BetterPropositionPossible");
            var draft=v.Diplomacy.SurrenderPropositions[0];
            draft.MustIncludeDemands=true;
            draft.SubmissionFailureFlags="NotEnoughWarScore";
            string error=Rejection(v,Call("force",true));
            Assert(error.StartsWith(preflight+"BetterPropositionPossible") && error.Contains("Review eligible additions.") &&
                !error.Contains("Add demands") && !error.Contains("vassalize=true"),"Unavailable additions were recommended.");
        });
        run("R307 surrender wake only labels the required peer and preserves cancellation",()=>
        {
            var v=View(true);
            Block(v.Diplomacy.MajorRelations[1].AvailableActions.Single(x=>x.Action=="ProposeToSurrender"),"NotEnoughInfluence");
            var menu=Menu(v,true);
            var ops=menu.GetProperty("op").GetProperty("enum").EnumerateArray().Select(x=>x.GetString()).ToArray();
            Assert(Description(menu).Contains(Hint("force")) && Description(menu).Contains("Required replies only.") &&
                !Description(menu).Contains("E3") && ops.Contains("force") && ops.Contains("cancel") && !ops.Contains("propose"),
                "A voluntary editor crossed the wake filter or the forced editor disappeared.");
        });
        run("R307 surrender preflight requires the reviewed draft and current viewer",()=>
        {
            var v=View();
            var call=Call("propose",true);
            var (_,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,name,
                TurnToolCatalog.ParseArgumentsToStringMap(name,call.ArgumentsJson),v);
            var error=SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,v)!;
            string Read(int seat,int turn)=>DiplomacyAgreementOptions.RecheckWar(
                new ToolSessionContext(turn,seat,new(),null!,null!,null!),cmd!,v,"InvalidTerms",error);
            Assert(error.StartsWith("ERROR [InvalidTerms]") && Read(1,v.Meta.Turn)!=error &&
                Read(3,v.Meta.Turn)==error && Read(1,v.Meta.Turn+1)==error,"Wrong submission scope.");
            v.Diplomacy.SurrenderPropositions[0].MoneyRetributionCount++;
            Assert(Read(1,v.Meta.Turn)==error,"The current terms differed from the submitted review.");
        });
        run("R307 surrender palette never clips the peer list to fit optional detail",()=>
        {
            var v=View();
            v.Meta.NumberOfMajorEmpires=6;
            Block(v.Diplomacy.MajorRelations[1].AvailableActions.Single(x=>x.Action=="ProposeToSurrender"),"NotEnoughInfluence");
            foreach(int id in new[]{4,5})
            {
                var other=View().Diplomacy;
                var r=other.MajorRelations[0];
                r.OtherEmpireIndex=id;r.Conflict.PartnerEmpireIndex=id;
                var draft=other.SurrenderPropositions[0];
                draft.WinnerEmpireIndex=id;draft.OfferReference=new string((char)('0'+id),64);
                v.Meta.KnownFameStandings.Add(new(){EmpireIndex=id,IsAlive=true});
                v.Diplomacy.MajorRelations.Add(r);v.Diplomacy.SurrenderPropositions.Add(draft);
                string text=Description(Menu(v));
                Assert(Enumerable.Range(2,id-1).All(n=>text.Contains($"E{n}:propose/cancel")) &&
                    text.Split("draft only (submit=true blocked)").Length==(id==4?4:1),
                    "The bounded note must fit as a whole or leave the original pairs intact.");
            }
        });
        run("R307 surrender menu omits unbound or incomplete submission evidence",()=>
        {
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.EmpireGuid=0,v=>v.Meta.LoadId="",
                v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(2)),
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.ObservationSequence=0,
                v=>v.Diplomacy.GrievanceViewerEmpireIndex=2,v=>v.Diplomacy.MajorRelations[0].IsFullyKnown=false,
                v=>v.Diplomacy.MajorRelations[0].Conflict.ViewerEmpireIndex=3,
                v=>v.Diplomacy.MajorRelations[0].AvailableActions.Remove(Button(v,"ProposeToSurrender")),
                v=>v.Diplomacy.MajorRelations[0].AvailableActions.Add(Button(v,"ProposeToSurrender")),
                v=>Button(v,"ProposeToSurrender").FailureFlags="None",
                v=>v.Diplomacy.SurrenderPropositions[0].IncludedTermsComplete=false,
                v=>v.Diplomacy.SurrenderPropositions[0].OfferReference=v.Diplomacy.SurrenderPropositions[1].OfferReference,
                v=>v.Diplomacy.SurrenderPropositions[0].TerritoryTerms.Add(v.Diplomacy.SurrenderPropositions[0].TerritoryTerms[0]),
                v=>v.Diplomacy.SurrenderPropositions.Add(page(true).Diplomacy.SurrenderPropositions[0])})
            {
                var v=View();change(v);
                Assert(!Description(Menu(v)).Contains("draft only (submit=true blocked)"),"Guessed a restriction from partial data.");
            }
        });
    }
}
