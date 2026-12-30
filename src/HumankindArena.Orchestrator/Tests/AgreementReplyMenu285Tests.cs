using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using Session285=HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAgreementReplyMenu285(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page(bool first=false)
        {
            var v=new R283Signing().Before;
            var m=v.Meta;m.IsReady=false;m.SandboxFrame=first?23:82;m.SeatObservationSequence=first?3:26;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            foreach(var f in m.KnownFameStandings)f.IsAlive=true;
            v.Diplomacy.GrievanceViewerEmpireIndex=1;
            var r=v.Diplomacy.MajorRelations.Single();
            r.PendingAgreementProposition.Category=r.Conflict.Agreement.Category="Information";
            r.NextLevels.Information=r.MaximumLevels.Information="ShareMaps";
            r.AvailableActions[0].DestinationAgreements=r.ActiveAgreements.Replace("ShareCapitalPosition","ShareMaps");
            r.AvailableActions[0].InfluenceCost=0f;
            r.AvailableActions[0].InfluenceCostExact=0;
            foreach(string a in new[]{"IgnoreAgreement","CounterAgreement"})
                r.AvailableActions.Add(new(){Action=a,IsAvailable=true,CanAfford=true,FailureFlags="None",
                    DestinationState="Peace",InfluenceCost=0,InfluenceCostExact=0});
            if(first){r.PendingAgreementProposition=r.Conflict.Agreement=null!;r.AvailableActions.Clear();}
            return v;
        }
        static DynamicToolPaletteSnapshot Menu(EmpireCompleteHumanView v)=>
            SessionQuotaMenu.Show(Session285.PlayerPalette(v,new HashSet<string>(),true,false),new Dictionary<string,int>());
        static RequestBudgetCheck Prior(bool high=false)=>new("EqualBudgetResearch",1000,100,1200,1600,null,high?700:600,null){ActualInput=600};
        static List<LlmChatMessage> History(EmpireCompleteHumanView v,bool high=false,bool wake=false)
        {
            List<LlmChatMessage> m=[new(){Role="system",Content="Synthetic"},new(){Role="user",Content="Read"},
                new(){Role="assistant",ToolCalls=[new(){Id="p",Name="view_panel",ArgumentsJson="{\"tab\":\"military\"}"}]},
                new(){Role="tool",Name="view_panel",ToolCallId="p",Content="Panel sample\nHost menu sample"}];
            Session285.ReportRemainingResponses(m,v,1,5,4,20,wake,true,Prior(high),true);
            return m;
        }
        static DynamicToolPaletteSnapshot? Read(DynamicToolPaletteSnapshot palette,EmpireCompleteHumanView v,
            List<LlmChatMessage> history,bool high=false)=>
            AgreementReplyMenu.For(palette,Page(true),v,history,1,5,4,20,Prior(high));
        static LlmEndpointProfile Xs()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            MaxOutputTokens=393216,RequireServedModelMatch=true,ParallelToolCalls=true,Stream=false};

        run("R285 one ordinary agreement duty clarifies the terminal tool alone, including at 70 percent",()=>{
            foreach(bool high in new[]{false,true}){
                var v=Page();var m=History(v,high);var menu=Menu(v);
                string Wire(DynamicToolPaletteSnapshot p)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                    Xs(),m,false,p.OpenAiTools,"auto",true);
                string prior=Wire(menu);var clock=m[^1].HostClock;string? body=m[^1].Content;
                var change=Read(menu,v,m,high)??throw new InvalidOperationException("Missing current reply.");
                string actual=Wire(change);
                var node=JsonNode.Parse(actual)!;
                var fn=node["tools"]![menu.ActiveToolNames.IndexOf("end_turn")]!["function"]!;
                Assert(fn["description"]!.ToString()=="F82 E2 Information offer needs a reply. Signing optional. "+
                    "Clear all locks before end_turn. Call once, last, with non-empty summary. Success ends exchange. "+
                    "For review, send orders a batch earlier if able." && actual.Contains("SignAgreement") &&
                    actual.Contains("IgnoreAgreement") && actual.Contains("CounterAgreement"),"Misleading answer or missing action.");
                fn["description"]=TurnToolCatalog.AllSpecs["end_turn"].ShortDescription;
                Assert(JsonNode.DeepEquals(node,JsonNode.Parse(prior)) && Wire(menu)==prior && actual.Length<=prior.Length &&
                    Encoding.UTF8.GetByteCount(actual)<=Encoding.UTF8.GetByteCount(prior) &&
                    body==m[^1].Content && Equals(clock,m[^1].HostClock) && body!.Contains("70%")==high &&
                    !MandatoryDecisionService.EvaluateEndTurnGate(v,4,"Summary",ignoreSoftGates:true).AllowedToEndTurn,
                    "Changed history, budget, another tool or terminal authority.");
            }
        });
        run("R285 no inherited partner, quote, branch, hidden, stale, ambiguous or consumed offer",()=>{
            foreach(Action<EmpireCompleteHumanView,MajorDiplomaticRelationDto> change in new Action<EmpireCompleteHumanView,MajorDiplomaticRelationDto>[]{
                (v,r)=>v.Meta.EmpireGuid++,(v,r)=>v.Meta.EmpireIndex++,(v,r)=>v.Meta.Turn++,(v,r)=>v.Meta.GameId="other",
                (v,r)=>v.Meta.LoadId="other",(v,r)=>v.Meta.IsReady=true,(v,r)=>v.Meta.BridgeVersion="0.6.19",
                (v,r)=>v.Meta.SeatObservationSequence=3,(v,r)=>v.Meta.CapturedAtUtc=default,(v,r)=>v.Meta.SandboxFrame=23,
                (v,r)=>v.Diplomacy.GrievanceViewerEmpireIndex=2,(v,r)=>v.UnavailableSections.Add("Domain10.Diplomacy"),
                (v,r)=>v.Diplomacy.MajorRelations.Add(r),(v,r)=>r.IsFullyKnown=false,(v,r)=>r.Conflict.PartnerEmpireIndex=0,
                (v,r)=>r.PendingAgreementProposition.SignerEmpireIndex=2,(v,r)=>r.Conflict.Agreement.BribeExact++,
                (v,r)=>r.PendingAgreementProposition.Status=r.Conflict.Agreement.Status="Countered",
                (v,r)=>r.PendingAgreementProposition.Category=r.Conflict.Agreement.Category="HiddenFixture",
                (v,r)=>r.PendingAgreementProposition.TurnProposed=r.Conflict.Agreement.TurnProposed=4,
                (v,r)=>r.PendingAgreementProposition=r.Conflict.Agreement=null!,
                (v,r)=>r.AvailableActions.Add(r.AvailableActions[0]),(v,r)=>r.AvailableActions[1].CanAfford=false,
                (v,r)=>r.AvailableActions[1].FailureFlags="Blocked",(v,r)=>r.AvailableActions[0].IsAvailable=false
            }){
                var v=Page();var m=History(v);var menu=Menu(v);change(v,v.Diplomacy.MajorRelations[0]);
                Assert(Read(menu,v,m)==null,"An old response clock replaced the current contact.");
            }
        });
        run("R285 competing duties, pooled verbs, old menus, forged clocks and late rounds retain the original",()=>{
            var v=Page();var m=History(v);var menu=Menu(v);
            var other=Page().Diplomacy.MajorRelations.Single();
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=0,IsAlive=true});
            other.OtherEmpireIndex=other.Conflict.PartnerEmpireIndex=0;
            other.PendingAgreementProposition.InitiatorEmpireIndex=other.Conflict.Agreement.InitiatorEmpireIndex=0;
            v.Diplomacy.MajorRelations.Add(other);
            Assert(Read(Menu(v),v,m)==null,"A second pending decision was displaced.");
            v.Diplomacy.MajorRelations[0].AvailableActions[1].IsAvailable=false;
            other.PendingAgreementProposition=other.Conflict.Agreement=null!;
            Assert(Read(Menu(v),v,History(v))==null,"Borrowed a different contact's reply button.");
            v=Page();
            Assert(Read(menu,v,History(v,wake:true))==null && Read(menu,v,History(v,true))==null &&
                AgreementReplyMenu.For(menu,Page(true),v,m,1,5,1,20,Prior())==null &&
                AgreementReplyMenu.For(menu,Page(true),v,m,1,5,4,6,Prior())==null,"Wake, advisory, first or last rounds.");
            var stale=Menu(Page());
            ((JsonObject)stale.OpenAiTools[stale.ActiveToolNames.IndexOf("diplomacy")])["function"]!["description"]="stale";
            Assert(Read(stale,v,History(v))==null,"A stale contact menu was reused.");
            m[^1].HostClock=null;
            Assert(Read(menu,v,m)==null,"Text alone supplied a clock.");
            var altered=History(v);altered[^1].Content+=" old";
            Assert(Read(menu,v,altered)==null,"Arbitrary suffix accepted.");
            menu.OpenAiTools[menu.ActiveToolNames.IndexOf("end_turn")]=JsonSerializer.SerializeToNode(
                TurnToolCatalog.AllSpecs["end_turn"].OpenAiDefinition)!;
            Assert(Read(menu,v,History(v))==null,"A different terminal contract was overwritten.");
        });
        run("R285 response menu fits both the actual wire and the reserved schema",()=>{
            var v=Page();var m=History(v);var menu=Menu(v);var profile=Xs();
            var marked=Read(menu,v,m)??throw new InvalidOperationException("No template to measure.");
            var limits=new Session285.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,393216,570784,"EqualBudgetResearch");
            var cost=Session285.MeasureSystemAndToolOverhead("Synthetic",marked.OpenAiTools);
            string raw=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,m,false,marked.OpenAiTools,"auto",true);
            int estimate=checked((int)RequestBudgetCheck.Measure(limits,1000000,profile,raw)!.EstimatedInputTokens);
            void Probe(int reserve,int cap,bool ok){
                var budget=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000,
                    SystemAndToolSchemaReserveTokens=reserve};
                var selected=menu;int chars=7,tokens=8;
                Session285.FitSeatMenu("Synthetic",budget,profile,limits with{EffectiveInputBudgetTokens=cap},
                    m,marked,ref selected,ref chars,ref tokens);
                Assert(ReferenceEquals(selected,ok?marked:menu) && (ok || chars==7 && tokens==8),"Budget fallback failed.");
            }
            Probe(cost.EstimatedSystemAndToolTokens-1,estimate,false);
            Probe(cost.EstimatedSystemAndToolTokens,estimate-1,false);
            Probe(cost.EstimatedSystemAndToolTokens,estimate,true);
        });
    }
}
