using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using FaithSession = HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Exercise the real palette and candidate request serializer. No provider, file or game access.
    private static void RunOtherCityFaithWire281Tests(Action<string,Action> run,
        Func<CashLastCase> make,Func<CashLastCase,List<LlmChatMessage>> history)
    {
        const int slot=5;
        const string prefix=" Own faith/t, city ";
        const string clock="[T49 E2 turn response 13/80] 68 response(s) left including this one.";
        static DynamicToolPaletteSnapshot Menu(EmpireCompleteHumanView view) =>
            SessionQuotaMenu.Show(FaithSession.PlayerPalette(view,new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                manual:true,replies:false),new Dictionary<string,int>{{"read_manual",1}});
        static string Description(JsonNode root) =>
            root["tools"]!.AsArray().Single(x=>x!["function"]!["name"]!.GetValue<string>()=="view_panel")!
                ["function"]!["description"]!.GetValue<string>();
        static string N(decimal n)=>n.ToString("G29",CultureInfo.InvariantCulture);
        static void Values(EmpireCompleteHumanView v,decimal field,decimal total,int empire)
        {
            // Only row 0 changes. The other 70 rows in this fixture sum to 59.
            var town=v.Settlements.Single(c=>c.SettlementGuid==1204);
            town.Yields.Faith=(float)field;
            town.LiveMeasures.ExactYields.Faith=field;
            town.LiveMeasures.SumOfFaithInSettlementExact=total;
            town.LiveMeasures.SumOfFaithInSettlement=(float)total;
            town.Districts[0].Yields.Faith=(float)(total-59m);
            v.Economy.FaithTotalExact=empire;
            v.Economy.FaithTotal=empire;
            Assert(EnginePanelInspector.ListedDistrictFaith(town)==total,"Invalid synthetic district total");
        }

        void Probe(decimal first,decimal next,int frame,int length,bool expect,bool damage=false)
        {
            var f=make();
            var current=f.Released;
            Values(f.Input,first,first,7301);
            Values(f.Outcome.UpdatedView,first,next,7319);
            Values(current,next,next,7381);
            current.Meta.SandboxFrame=frame;
            var city=current.Settlements.Single(c=>c.SettlementGuid==1204);
            Assert((EnginePanelInspector.CurrentFaithChange(f.Input,f.Outcome.UpdatedView,1204)!=null)==(first!=next) &&
                EnginePanelInspector.CurrentFaithAgreement(current,city,next),"Check source eligibility separately from the menu cap");
            string line=FormattableString.Invariant($" Own faith/t, city 1204 T49 F320 O142 | FaithNetFromDistricts={N(first)}, 71 district rows sum={N(next)}, city total={N(next)}. T49 F{frame} O143 | all {N(next)}. Cause unknown. See cities 1204:overview.");
            Assert(line.Length==length,"Boundary fixture has drifted");
            var command=f.Batch.ToolCalls[slot];
            var ticket=f.Purchase;
            var outcome=f.Outcome;
            ticket.Observation=PlayerOrderObservation.Capture(2,49,f.Input,outcome);
            var signed=ToolDeliveryProof.Capture(outcome.Feedback,2,49,f.Input,outcome.UpdatedView,
                command.Name,command.ArgumentsJson,action:command.Id)!
                .WithFramedOrder(command,outcome,f.Input,2,49,outcome.Feedback);
            Assert(signed==ticket.Delivery && signed.HasFullBody(outcome.Feedback) && signed.OrderText==null,
                "The unprefixed paid result must retain its original signed body");
            var pending=new OtherCityFaithMenu();
            pending.Observe(f.Source,ticket,f.Input,outcome,outcome.Feedback,slot);

            var rows=history(f);
            var paid=rows.Single(m=>m.Role=="tool" && m.ToolCallId==command.Id);
            var last=rows[^1];
            string priorLast=last.Content!;
            var menu=Menu(current);
            Assert(menu.ActiveToolNames.Contains("end_turn") && menu.ActiveToolNames.Count>1 &&
                menu.ActiveToolNames.Count(n=>n=="view_panel")==1 && !ReferenceEquals(last,paid),"Ordinary full menu and nonfinal paid slot");
            var retired=FaithSession.ReportRemainingResponses(rows,current,2,49,13,80,false,true,f.Source.BudgetCheck,true);
            Assert(retired==null && last.HostClock is {} h && h.At==priorLast.Length+2 && h.Line==clock &&
                last.Content!.StartsWith(priorLast+"\n\n"+clock,StringComparison.Ordinal) &&
                paid.Content==outcome.Feedback && paid.HostClock==null,"Clock must be attached to the last sibling alone");
            string tick=last.Content!;
            FaithSession.ReportRemainingResponses(rows,current,2,49,13,80,false,true,f.Source.BudgetCheck,true);
            Assert(last.Content==tick,"Do not duplicate the host clock");
            if(damage)paid.Content+="\n\n"+clock;

            var xs=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
            string Wire(DynamicToolPaletteSnapshot p)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                xs,rows,false,p.OpenAiTools,"auto",true);
            string plain=Wire(menu);
            var original=JsonNode.Parse(plain)!;
            string old=Description(original);
            Assert(!plain.Contains(prefix,StringComparison.Ordinal),"Unexpected previous seat cue");
            var offered=pending.Take(menu,current,rows,2,49,13);
            Assert((offered!=null)==expect && pending.Take(menu,current,rows,2,49,13)==null,
                "Only one opportunity per batch, including after a withheld cue");
            Assert(Wire(menu)==plain && ticket.Delivery==signed && last.Content==tick,"The candidate changed the original request");
            if(!expect)return;
            var marked=offered!;
            string candidate=Wire(marked);
            var body=JsonNode.Parse(candidate)!;
            Assert(Description(body)==old+line && candidate.IndexOf(prefix,StringComparison.Ordinal)==
                candidate.LastIndexOf(prefix,StringComparison.Ordinal),"Only the own-city comparison belongs in the description");
            var all=body["messages"]!.AsArray();
            var retained=all.Single(x=>x!["tool_call_id"]?.GetValue<string>()==command.Id)!;
            Assert(retained["content"]!.GetValue<string>()==outcome.Feedback &&
                all[all.Count-1]!["content"]!.GetValue<string>()==tick,"Changed prior payment or last sibling");
            int panel=menu.ActiveToolNames.IndexOf("view_panel");
            body["tools"]![panel]!["function"]!["description"]=old;
            Assert(JsonNode.DeepEquals(original,body) && Wire(Menu(current))==plain,
                "Only the local description may change. Preserve every other wire field and the next fresh palette");

            var cost=FaithSession.MeasureSystemAndToolOverhead("Synthetic",marked.OpenAiTools);
            var baseCost=FaithSession.MeasureSystemAndToolOverhead("Synthetic",menu.OpenAiTools);
            var budget=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000,
                SystemAndToolSchemaReserveTokens=cost.EstimatedSystemAndToolTokens};
            var limits=FaithSession.ResolveSessionPromptPolicy(budget,null,xs,baseCost.EstimatedSystemAndToolTokens);
            int Input(string wire)=>checked((int)RequestBudgetCheck.Measure(limits,budget.ContextWindowTokens,xs,wire)!.EstimatedInputTokens);
            int cap=Input(candidate);
            Assert(cap>Input(plain) && cost.ToolSchemaChars-baseCost.ToolSchemaChars==length &&
                limits.EffectiveInputBudgetTokens>=cap,"Expected bounded extra cost for the exact new description");
            void Fit(int reserve,int input,bool allow)
            {
                budget.SystemAndToolSchemaReserveTokens=reserve;
                var selected=menu;
                int chars=baseCost.ToolSchemaChars,tokens=baseCost.EstimatedSystemAndToolTokens;
                FaithSession.FitSeatMenu("Synthetic",budget,xs,limits with {EffectiveInputBudgetTokens=input},
                    rows,marked,ref selected,ref chars,ref tokens);
                var measured=allow?cost:baseCost;
                Assert(ReferenceEquals(selected,allow?marked:menu) && Wire(selected)==(allow?candidate:plain) &&
                    chars==measured.ToolSchemaChars && tokens==measured.EstimatedSystemAndToolTokens &&
                    last.Content==tick && paid.Content==outcome.Feedback && ticket.Delivery==signed,"Budget, messages or receipt changed");
            }
            Fit(cost.EstimatedSystemAndToolTokens-1,cap,false);
            Fit(cost.EstimatedSystemAndToolTokens,cap-1,false);
            Fit(cost.EstimatedSystemAndToolTokens,cap,true);
        }

        run("OtherFaith281. Integer reads keep the clock on the final sibling and isolate the full dynamic menu",
            ()=>Probe(227m,228m,323,174,true));
        run("OtherFaith281. Fractional decrease keeps both observations separate from the empire",
            ()=>Probe(99.5m,98.5m,323,178,true));
        run("OtherFaith281. Exactly 180 characters fit when both budgets permit",
            ()=>Probe(999m,999.5m,323,180,true));
        run("OtherFaith281. A fourth frame digit makes 181 and omits the entire cue",
            ()=>Probe(999m,999.5m,1000,181,false));
        run("OtherFaith281. Fractional values must never be rounded down to fit",
            ()=>Probe(227.125m,228.125m,323,190,false));
        run("OtherFaith281. Changing the empire alone gives no city comparison",
            ()=>Probe(227m,227m,323,174,false));
        run("OtherFaith281. A copied clock on the paid reply invalidates its exact binding",
            ()=>Probe(227m,228m,323,174,false,true));
    }
}
