using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Synthetic player views and the real palette path. No bridge or order submission.
public static class R280ResearchLinkTests
{
    private const string Key = "research_queue";
    private static string Name(int n) => "Demo_" + n;
    private static EmpireCompleteHumanView Make(int[] order, params (int parent, int child)[] edges)
    {
        var v = new EmpireCompleteHumanView {
            Meta = new() { GameId="game", LoadId="load", Turn=62, EmpireIndex=0, EmpireGuid=901,
                NumberOfMajorEmpires=4, BridgeVersion="0.6.20", IsAlive=true, SandboxFrame=80,
                SeatObservationSequence=44, CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(80) }
        };
        var sample = new TechnologyCompleteState {
            QueueSource=ResearchVisibility.Department, QueueViewerEmpireIndex=0, CurrentResearchStock=0,
            ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock",
            QueueConstraints=edges.Select(e => new ResearchQueueLink { Parent=Name(e.parent), Child=Name(e.child) }).ToList()
        };
        foreach (int n in order.Union(new[] { 504,507 }))
        {
            var parents = edges.Where(e => e.child==n).Select(e => Name(e.parent)).ToList();
            // The public definition offers both paths even when only one path is currently linked.
            if (n==507) parents=[Name(502),Name(504)];
            if (n==504) parents=[Name(411)];
            var node = new TechnologyNodeDto { DefinitionName=Name(n), LocalizedName="Same",
                State=parents.Count==0 ? "Available" : "LockedByTechnology", Prerequisites=parents, PublicEffects=[] };
            ResearchVisibility.RecordPrerequisite(node, parents.Count==0);
            v.Technology.AllTechnologies.Add(node);
        }
        foreach (int n in order)
            sample.Queue.Add(new() { QueueIndex=sample.Queue.Count, DefinitionName=Name(n), LocalizedName="Same",
                EraIndex=n/100, Cost=900, CostExact=900, InvestedScience=0, InvestedScienceExact=0 });
        var membership = v.Technology.AllTechnologies.ToDictionary(n=>n.DefinitionName,
            n=>sample.Queue.Any(q=>q.DefinitionName==n.DefinitionName),StringComparer.Ordinal);
        if (!ResearchVisibility.TryPublish(v,sample,membership) || !ResearchVisibility.Scoped(v) ||
            !EditableQueueToolHandler.ResearchObservation(v)) throw new InvalidOperationException("Fixture scope");
        return v;
    }

    private static JsonObject Menu(EmpireCompleteHumanView v, object? input=null, bool reply=false)
    {
        var palette = new DynamicToolPaletteSnapshot { ActiveToolNames=[Key],
            OpenAiTools=[input ?? TurnToolCatalog.AllSpecs[Key].OpenAiDefinition] };
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette,v,replyOnly:reply);
        return (JsonObject)palette.OpenAiTools.Single();
    }

    private static string Line(JsonObject tool) => tool["function"]!["description"]!.GetValue<string>();
    private static string[] Move(EmpireCompleteHumanView v,int from,int to) =>
        EditableQueueToolHandler.SimulateMoveTechnologyInQueue(v.Technology.Queue.Select(q=>q.DefinitionName).ToList(),
            v.Technology.QueueConstraints,from,to).ToArray();

    public static int Run(bool patched)
    {
        int checks=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidOperationException("ResearchLinks280 "+label);
            checks++;
        }
        var spec=TurnToolCatalog.AllSpecs[Key];
        string original=spec.ShortDescription, template=JsonSerializer.Serialize(spec.OpenAiDefinition);
        int[] order=[411,502,504,507,410,506,508,509,512];
        EmpireCompleteHumanView Linked()=>Make(order,(504,507),(411,504),(411,502));
        var before=Make([411,502,410,506,504,507,508,509,512],(411,502),(411,504),(504,507));
        var v=Linked();
        var key=QueueIdentity.For(v,null);
        string expected="Parent:child slots now 0:1,0:2,2:3.";
        var menu=Menu(v);
        string cue=Line(menu);
        void Visible(string line,string text,string tag)=>Check(patched?line.Contains(text,StringComparison.Ordinal):line==original,tag);
        Visible(Line(Menu(before)),"Parent:child slots now 0:1,0:4,4:5.","before");
        Visible(cue,expected,"slot pairs before swap and removal");
        Visible(cue,"Links may move both or undo a swap. Removal can cascade. Recheck.","risk");
        Check(Move(before,5,2).SequenceEqual(order.Select(Name)) && Move(v,2,3).SequenceEqual(order.Select(Name)) &&
            Move(v,3,2).SequenceEqual(order.Select(Name)),"same position from each direction");
        Check(!Move(v,4,5).SequenceEqual(order.Select(Name)) &&
            EditableQueueToolHandler.ValidateResearchQueueMove(v,2,3)==null,"no execution veto");
        Check(key!=null && key==QueueIdentity.For(v,null) && cue.Contains("QueueChanged") &&
            !cue.Contains("Demo_") && !cue.Contains("Same"),"no names or identity mutation");

        var after=Make([411,502,410,506,508,509,512],(411,502));
        var readded=Make([411,502,410,506,508,509,512,507],(411,502),(502,507));
        Visible(Line(Menu(after)),"Parent:child slots now 0:1.","after removal");
        var changed=Line(Menu(readded));
        Visible(changed,"Parent:child slots now 0:1,1:7.","new path");
        Check(!changed.Contains("2:3") && Move(readded,7,2)[2]==Name(507),"alternative can move independently");
        var alternate=Make(order,(411,502),(411,504),(502,507));
        Visible(Line(Menu(alternate,menu)),"Parent:child slots now 0:1,0:2,1:3.","same rows different links");
        Check(QueueIdentity.For(alternate,null)!=key && Move(alternate,2,3)[2]==Name(507),"no permanent claim");
        Check(Line(Menu(v,menu))==cue && Line(Menu(v,menu,true))==original,"no repetition or reply-only leak");

        var noLinks=Make(order);
        var baseline=Menu(noLinks);
        Check(Line(baseline)==original && Line(Menu(noLinks,menu))==original,"definitions alone");
        Check(JsonNode.DeepEquals(menu["function"]!["parameters"],baseline["function"]!["parameters"]) &&
            cue.Length<=original.Length &&
            JsonSerializer.SerializeToUtf8Bytes(menu).Length<=JsonSerializer.SerializeToUtf8Bytes(baseline).Length,
            "same operations, arguments and bounded size");
        var oldBudget=EmpireTurnToolSession.MeasureSystemAndToolOverhead("",new object[]{baseline});
        var newBudget=EmpireTurnToolSession.MeasureSystemAndToolOverhead("",new object[]{menu});
        Check(newBudget.ToolSchemaChars<=oldBudget.ToolSchemaChars &&
            newBudget.EstimatedSystemAndToolTokens<=oldBudget.EstimatedSystemAndToolTokens,"host budget");
        var overflow=Make(order,(411,502),(411,504),(504,507),(507,508));
        string longCue=Line(Menu(overflow));
        Visible(longCue,"Queue links can change.","general warning");
        Check(!longCue.Contains("slots now") && longCue.Length<=original.Length,"never show partial links");
        var multi=Make([411,502,504,507,410,506,508,509,512,513,514],(411,502),(411,504),(507,514));
        Visible(Line(Menu(multi)),"Queue links can change.","two digit slots");
        var custom=menu.DeepClone().AsObject();
        custom["function"]!["description"]="Custom";
        Check(Line(Menu(v,custom))=="Custom","custom catalog retained");
        var direct=JsonNode.Parse(template)!.AsObject();
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject>{direct},v);
        Check(Line(direct)==cue,"list overload");
        Check(JsonSerializer.Serialize(spec.OpenAiDefinition)==template,"catalog unchanged");

        void Skip(Action<EmpireCompleteHumanView> change,string tag)
        {
            var test=Linked();
            change(test);
            Check(Line(Menu(test))==original && Line(Menu(test,menu))==original,tag);
        }
        Skip(x=>x.Technology.QueueSource=ResearchVisibility.Ai,"AI");
        Skip(x=>x.Technology.QueueConstraints=null!,"unobserved links");
        Skip(x=>x.Technology.QueueObserved=false,"unobserved queue");
        Skip(x=>x.Technology.QueueViewerEmpireIndex=1,"wrong seat");
        Skip(x=>x.Meta.EmpireGuid=0,"unknown identity");
        Skip(x=>x.Meta.IsAlive=false,"eliminated");
        Skip(x=>x.Meta.CapturedAtUtc=default,"missing time");
        Skip(x=>x.Meta.SeatObservationSequence=null,"missing ordinal");
        Skip(x=>x.Meta.BridgeVersion="0.6.19","legacy");
        Skip(x=>x.Meta.LoadId="","no load");
        Skip(x=>x.UnavailableSections.Add("Technology"),"partial view");
        Skip(x=>x.Technology.Queue.Reverse(),"order disagrees");
        Skip(x=>x.Technology.Queue[3].QueueIndex=2,"duplicate slot");
        Skip(x=>x.Technology.Queue[3].DefinitionName=Name(504),"duplicate definition");
        Skip(x=>x.Technology.QueueConstraints.Add(new(){Parent=Name(502),Child=Name(507)}),"two parents");
        Skip(x=>x.Technology.QueueConstraints[0].Child=Name(411),"back edge");
        Skip(x=>x.Technology.QueueConstraints[0].Parent=Name(411),"not a prerequisite");
        Skip(x=>x.Technology.AllTechnologies.Single(n=>n.DefinitionName==Name(507)).PrerequisiteSatisfied=true,"unlocked");
        Skip(x=>x.Technology.AllTechnologies.Single(n=>n.DefinitionName==Name(507)).State="Available","stale link");
        if(patched && SwapForecast()!=36)throw new InvalidOperationException("Missing research forecast controls.");
        return checks;
    }

    // Independent regression for the queue as printed just before each decision.
    public static int SwapForecast()
    {
        int count=0;
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("ResearchSwap281 "+label);
            count++;
        }
        const string forecast="Likely no-op swaps ";
        const string oldUsage="Exact IDs. add(tech|techs),top(tech). move(from,to)/remove(index) 1/reply "+
            "(QueueChanged). No reorder op. Stop on error. ";
        const string risk="Links may move both or undo a swap. Removal can cascade. Recheck.";
        int[] first=[411,502,410,504,506,507,508,509,512], next=[411,502,504,507,410,506,508,509,512];
        static EmpireCompleteHumanView At(int[] rows,int frame,long observation)
        {
            var v=Make(rows,(411,502),(411,504),(504,507));
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;v.Meta.SandboxFrame=frame;
            v.Meta.SeatObservationSequence=observation;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            return v;
        }
        var a=At(first,94,34);var b=At(next,97,35);var c=At(next,100,38);
        void Preview(EmpireCompleteHumanView v,string pairs,string expected)
        {
            string key=QueueIdentity.For(v,null);
            var tool=Menu(v);
            string line=Line(tool),tail="Parent:child slots now "+pairs+". ";
            Check(line.EndsWith(tail+forecast+expected+". "+risk,StringComparison.Ordinal) &&
                line.Contains("1 move/remove per reply (QueueChanged). No reorder. Stop on error.") &&
                !line.Contains("Demo_") && !line.Contains("Same"),"current slots "+pairs);
            Check(key==QueueIdentity.For(v,null) && Line(Menu(v,tool))==line,"read-only "+pairs);
            var old=tool.DeepClone().AsObject();old["function"]!["description"]=oldUsage+tail+risk;
            long Size(JsonObject z)=>JsonSerializer.SerializeToUtf8Bytes(z).Length;
            var before=EmpireTurnToolSession.MeasureSystemAndToolOverhead("",new object[]{old});
            var after=EmpireTurnToolSession.MeasureSystemAndToolOverhead("",new object[]{tool});
            Check(line.Length<=Line(old).Length && Size(tool)<=Size(old) &&
                after.ToolSchemaChars<=before.ToolSchemaChars &&
                after.EstimatedSystemAndToolTokens<=before.EstimatedSystemAndToolTokens,"no budget growth "+pairs);
            var palette=new DynamicToolPaletteSnapshot{ActiveToolNames=[Key],OpenAiTools=[tool]};
            var prior=palette;
            var state=new ToolSessionContext(62,0,null!,null!,null!,null!);state.MarkRefreshFailed();
            Check(DynamicActionSchemaPersonalizer.MarkEarlierResearch(state,ref palette) &&
                !ReferenceEquals(prior,palette) && Line((JsonObject)prior.OpenAiTools[0])==line &&
                palette.OpenAiTools[0] is JsonObject stale && !Line(stale).Contains(forecast) &&
                !Line(stale).Contains("slots now") && Line(stale).Contains("Last read.") &&
                Size(stale)<=Size(tool) && Line(Menu(v,stale))==line,"cached and refreshed "+pairs);
        }
        Preview(a,"0:1,0:3,3:5","0:1");
        Preview(b,"0:1,0:2,2:3","0:1,2:3");
        Preview(Make(next,(411,502)),"0:1","0:1");
        Preview(Make([411,502,507,508,509,512,504],(411,502),(502,507),(507,508)),"0:1,1:2,2:3","0:1,1:2,2:3");
        Preview(Make([..next,513,514],(513,514)),"9:10","9:10");
        Check(!Line(Menu(Make(next,(411,504)),Menu(b))).Contains(forecast),"only nonadjacent");
        Check(!Line(Menu(Make(next),Menu(b))).Contains(forecast),"no published links");
        Check(!Line(Menu(Make(next,(411,502),(411,504),(504,507),(507,508)),Menu(b))).Contains(forecast),
            "no partial list for four edges");
        Check(!Line(Menu(b,Menu(b),true)).Contains(forecast),"reply-only");
        var changed=Make(next,(411,502),(411,504),(502,507));
        Check(Line(Menu(changed,Menu(b))).Contains(forecast+"0:1. ") &&
            !Move(changed,2,3).SequenceEqual(next.Select(Name)),"same names, different department link");
        foreach(var (from,to) in new[]{(0,1),(1,0),(2,3),(3,2)})
            Check(Move(b,from,to).SequenceEqual(next.Select(Name)) &&
                EditableQueueToolHandler.ValidateResearchQueueMove(b,from,to)==null,"both directions remain legal");
        Check(Move(a,5,2).SequenceEqual(next.Select(Name)),"a longer move may reposition the linked pair");

        int sent=0;
        ToolProcessOutcome Apply(EmpireCompleteHumanView start,EmpireCompleteHumanView finish,string from,string to)
        {
            var plan=EditableQueueToolHandler.MakeQueuePlan(start,"test"+from+to,
                new(){{"op","move"},{"from",from},{"to",to}},true);
            return EditableQueueToolHandler.ExecuteSteps(start,plan,(_,_)=>Task.CompletedTask,cmd=>{
                sent++;
                Check(cmd.Parameters["fromIndex"]==from && cmd.Parameters["toIndex"]==to &&
                    cmd.Parameters[QueueIdentity.Field]==QueueIdentity.For(start,null),"original selection");
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    OrderType="OrderMoveTechnologyInQueue",Succeeded=true,OrderResponse="Valid",
                    PostOrderResponse="Valid",PostOrderResponseValue=1});
            },_=>Task.FromResult<EmpireCompleteHumanView?>(finish),default).GetAwaiter().GetResult();
        }
        var adjusted=Apply(a,b,"5","2");var noChange=Apply(b,c,"2","3");
        void Verify(ToolProcessOutcome outcome,string status,bool unchanged)
        {
            var ticket=outcome.AuditedActions.Single().Res;
            Check(outcome.Succeeded && ticket.OutcomeKind==OrderOutcomeKind.Applied &&
                ticket.VerificationMessage is {Length:>0} vm && vm.StartsWith("OK (no-op:",StringComparison.Ordinal)==unchanged &&
                outcome.Feedback.StartsWith("SUCCESS Research order accepted. Queue order "+status+
                    " Attempted 1/1. Matched replies 1.\n"+vm+"\n- **Live Research Queue (",StringComparison.Ordinal) &&
                !outcome.Feedback.Contains(forecast),"unchanged receipt contract");
        }
        Verify(adjusted,"changed. Requested slot [2], actual [3].",false);
        Verify(noChange,"unchanged. Requested slot [3], actual [2].",true);
        var staleRead=At(next,97,35);var pending=Apply(b,staleRead,"2","3");
        Check(sent==3 && !pending.Succeeded && pending.ErrorCode=="PendingOrUnverified" &&
            !pending.Feedback.Contains("Research order accepted.") && !pending.Feedback.Contains(forecast),
            "prediction never proves acceptance or replays an order");
        return count;
    }

    // Run false with this test patch alone, true after the host patch.
    // Only local DTOs and callbacks. No game, network, profiles or files.
    public static int MenuClock(bool patched)
    {
        int n=0;
        void Check(bool ok,string key){
            if(!ok)throw new InvalidOperationException("MenuClock "+(n+1)+" "+key);
            n++;
        }
        var guard=typeof(DynamicActionSchemaPersonalizer).GetMethod("MarkEarlierResearch",
            System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        Check((guard!=null)==patched,"mode");
        static ToolSessionContext Clean()=>new(62,0,null!,null!,null!,null!);
        static EmpireCompleteHumanView Stamp(EmpireCompleteHumanView view,int frame,long seq)
        {
            view.Meta.WorldWidth=76;view.Meta.WorldHeight=43;
            view.Meta.SandboxFrame=frame;view.Meta.SeatObservationSequence=seq;
            view.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(seq);
            return view;
        }
        var first=Stamp(Make([411,502,410,504,506,507,508,509,512],(411,502),(411,504),(504,507)),94,34);
        int[] after=[411,502,504,507,410,506,508,509,512];
        EmpireCompleteHumanView Follow(long seq)=>Stamp(Make(after,(411,502),(411,504),(504,507)),97,seq);
        var next=Follow(35);
        var sameFrame=Follow(36);
        var alternative=Stamp(Make(after,(411,502),(411,504),(502,507)),97,36);
        var removed=Make([411,502,410,506,508,509,512],(411,502));
        var readded=Make([411,502,410,506,508,509,512,507],(411,502),(502,507));
        var later=Make([411,502,507,410,506,508,509,512],(411,502),(502,507));
        var last=Make([411,502,507,410,506,508,509,511,512],(411,502),(502,507),(507,512));
        var shifted=Make([411,502,507,512,410,506,508,509,511],(411,502),(502,507),(507,512));
        static DynamicToolPaletteSnapshot Palette(JsonObject item)=>new(){
            ActiveToolNames=["view_panel",Key],OpenAiTools=[new{same="unchanged"},item],
            ExcludedToolsWithReason=new(){{"send_feedback","CallLimitReached"}}};
        bool Protect(ToolSessionContext context,ref DynamicToolPaletteSnapshot menu){
            if(guard==null)return false;
            object?[] args=[context,menu];
            bool changed=(bool)guard.Invoke(null,args)!;
            menu=(DynamicToolPaletteSnapshot)args[1]!;
            return changed;
        }
        static string Title(DynamicToolPaletteSnapshot menu)=>Line((JsonObject)menu.OpenAiTools[1]);
        void Current(EmpireCompleteHumanView v,string slots){
            var p=Palette(Menu(v));var same=p;
            Check(!Protect(Clean(),ref p) && ReferenceEquals(p,same) &&
                Title(p).Contains("Parent:child slots now "+slots+".",StringComparison.Ordinal),"current "+slots);
        }
        Current(first,"0:1,0:3,3:5");Current(next,"0:1,0:2,2:3");Current(sameFrame,"0:1,0:2,2:3");
        Current(alternative,"0:1,0:2,1:3");Current(removed,"0:1");Current(readded,"0:1,1:7");
        Current(later,"0:1,1:2");Current(last,"0:1,1:2,2:8");Current(shifted,"0:1,1:2,2:3");
        var selection=EditableQueueToolHandler.DecisionQueues.Capture(next);
        static EditableQueueToolHandler.QueuePlan Plan(EmpireCompleteHumanView v,bool initial=false)=>
            EditableQueueToolHandler.MakeQueuePlan(v,"fixture",new(){{"op","move"},
                {"from",initial?"5":"2"},{"to",initial?"2":"3"}},true);
        Check(selection.Matches(Plan(sameFrame)) && !selection.Matches(Plan(alternative)) &&
              !selection.Matches(Plan(first,true)),"decision binds names, order and links");
        Check(Move(first,5,2).SequenceEqual(after.Select(Name)) &&
              Move(next,2,3).SequenceEqual(after.Select(Name)),"linked movement");
        var state=Clean();
        int sends=0,reads=0;
        var pending=EditableQueueToolHandler.ExecuteSteps(first,Plan(first,true),(_,_)=>Task.CompletedTask,cmd=>{
            sends++;
            return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                Succeeded=true,OrderType="OrderMoveTechnologyInQueue",OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1});
        },_=>{reads++;state.MarkRefreshFailed();return Task.FromResult<EmpireCompleteHumanView?>(null);},
        default).GetAwaiter().GetResult();
        bool observed=true;
        var finalized=EmpireTurnToolSession.FinalizeSequentialToolView(state,false,first,pending,ref observed);
        string body=finalized.Outcome.Feedback;
        Check(sends==1 && reads==1 && !observed && ReferenceEquals(finalized.NextView,first) &&
            !finalized.Outcome.Succeeded && finalized.Outcome.ErrorCode=="PendingOrUnverified" &&
            finalized.Outcome.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.PendingOrUnverified &&
            body.Contains("Do not resubmit.") && state.LastRefreshFailed && state.NeedsFreshViewBeforeNextMutation,
            "accepted, no later read");
        void Prior(EmpireCompleteHumanView view,ToolSessionContext ctx){
            var previous=Palette(Menu(view));var outgoing=previous;
            string exact=JsonSerializer.Serialize(previous);
            string key=QueueIdentity.For(view,null);
            bool modified=Protect(ctx,ref outgoing);
            Check(modified==patched && ReferenceEquals(previous,outgoing)!=patched,"remeasure only if changed");
            Check(!Title(outgoing).Contains("slots now")==patched &&
                Title(outgoing).Contains("Last read. Check view_panel(tab=research).")==patched &&
                Title(outgoing).Contains("Removal can cascade."),"stale numbers");
            string wire=JsonSerializer.Serialize(outgoing.OpenAiTools);
            Check(wire.Contains("Live research ops: ")!=patched,"old ops");
            if(ReferenceEquals(view,readded))
                Check(wire.Contains("At last read: Available: ")==patched,"prior availability qualified");
            var limited=outgoing;
            Check(!Protect(ctx,ref limited) && ReferenceEquals(limited,outgoing),"repeated send");
            Check(JsonSerializer.Serialize(previous)==exact && QueueIdentity.For(view,null)==key &&
                ReferenceEquals(outgoing.OpenAiTools[0],previous.OpenAiTools[0]) &&
                previous.ActiveToolNames.SequenceEqual(outgoing.ActiveToolNames) &&
                previous.ExcludedToolsWithReason.SequenceEqual(outgoing.ExcludedToolsWithReason),"isolation");
            static JsonObject Contract(DynamicToolPaletteSnapshot p){
                var item=((JsonObject)p.OpenAiTools[1]).DeepClone().AsObject();
                var fn=item["function"]!.AsObject();
                fn.Remove("description");
                foreach(var k in new[]{"op","techs"})
                    fn["parameters"]!["properties"]![k]!.AsObject().Remove("description");
                return item;
            }
            Check(JsonNode.DeepEquals(Contract(previous),Contract(outgoing)),"same input permissions");
            var x=EmpireTurnToolSession.MeasureSystemAndToolOverhead("",previous.OpenAiTools);
            var y=EmpireTurnToolSession.MeasureSystemAndToolOverhead("",outgoing.OpenAiTools);
            Check(y.ToolSchemaChars<=x.ToolSchemaChars && y.EstimatedSystemAndToolTokens<=x.EstimatedSystemAndToolTokens &&
                JsonSerializer.SerializeToUtf8Bytes(outgoing.OpenAiTools).Length<=
                JsonSerializer.SerializeToUtf8Bytes(previous.OpenAiTools).Length,"budget");
            Check(Line(Menu(next,outgoing.OpenAiTools[1]))==Line(Menu(next)),"freshly personalised");
        }
        Prior(finalized.NextView,state);
        var mustRead=Clean();mustRead.NeedsFreshViewBeforeNextMutation=true;
        Prior(readded,mustRead);
        Check(sends==1 && reads==1 && finalized.Outcome.Feedback==body && selection.Matches(Plan(sameFrame)),
            "no command replay, no feedback or selection mutation");
        var other=Palette(Menu(first));other.ActiveToolNames[1]="city_queue";
        Check(!Protect(state,ref other),"wrong key");
        var alias=Palette(Menu(first));alias.ActiveToolNames[0]=Key;
        Check(!Protect(state,ref alias),"duplicate");
        var custom=Menu(first);custom["function"]!["description"]="custom";
        var third=Palette(custom);
        Check(!Protect(state,ref third) && Line(custom)=="custom","custom");
        var none=Palette(Menu(Make(after)));
        Check(!Protect(state,ref none),"no slots");
        var generic=Palette(Menu(Make(after,(411,502),(411,504),(504,507),(507,508))));
        Check(!Protect(state,ref generic),"already generic");
        Current(next,"0:1,0:2,2:3");
        return n;
    }
}
