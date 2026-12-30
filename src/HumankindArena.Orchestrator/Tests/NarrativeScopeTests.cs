using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNarrativeScopeTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Opening(int seat=1)
        {
            var v=FieldView(seat);
            v.Meta.BridgeVersion="0.6.20";
            v.Meta.IsAlive=true;
            v.Settlements.Add(new(){ SettlementGuid=560,Name="Known City",Column=2,Row=0 });
            v.EventsAndNotifications.NarrativeListComplete=true;
            v.EventsAndNotifications.HasPendingNarrativeChoice=true;
            v.EventsAndNotifications.PendingNarrativeEvents=[new(){
                ViewerEmpireIndex=seat,ObservedAtTurn=v.Meta.Turn,ObservedLoadId=v.Meta.LoadId,
                EventGuid=902,DefinitionName="TestEvent",Title="Example event",Description="Synthetic",
                TriggerTurn=0,TargetEntityGuid=560,TargetColumn=0,TargetRow=0,
                LocalizationArgs=["0"],Choices=[
                    new(){ChoiceIndex=0,Title="Allowed",IsAvailable=true,FailureFlags="None"},
                    new(){ChoiceIndex=2,Title="Not available",IsAvailable=false,FailureFlags="Disable"}]
            }];
            return v;
        }
        static NarrativeEventDto Story(EmpireCompleteHumanView v)=>v.EventsAndNotifications.PendingNarrativeEvents.Single();
        static NativeEmpireQueryRequest Query(EmpireCompleteHumanView v,int? item=null)=>new(){
            Turn=v.Meta.Turn,Viewer=v.Meta.EmpireIndex,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
            Kind=EmpirePreviewChecks.NarrativeEventKind,NarrativeEventGuid=902,ChoiceIndex=item
        };

        run("Story20 an owned menu survives a dormant AI flag and an absent menu requires a complete list",()=>{
            var e=Opening().EventsAndNotifications;
            Assert(NarrativeScope.Pending(e,false)==true,"An active menu was dismissed by the AI bit.");
            e.PendingNarrativeEvents.Clear();
            Assert(NarrativeScope.Pending(e,false)==false,"Complete empty list lost native absence.");
            e.NarrativeListComplete=false;
            Assert(!NarrativeScope.Pending(e,false).HasValue && NarrativeScope.Pending(e,true)==true,
                "Missing list became a negative player answer.");
        });

        run("Story20 all four seats retain real turn and location zero, but never inherit a hidden or ambiguous anchor",()=>{
            for (int seat=0;seat<4;seat++)
            {
                var v=Opening(seat);
                string Panel()=>EnginePanelInspector.InspectPanel(v,"events",null);
                Assert(NarrativeScope.Scoped(v) && PlayerEventReadings.CanNarrative(v,902,0) &&
                    !PlayerEventReadings.CanNarrative(v,902,1) && !PlayerEventReadings.CanNarrative(v,902,2) &&
                    Panel().Contains("(0,0)") && Panel().Contains("triggered T0"),"Lost real zeros or enabled a discarded choice.");
                var item=Story(v);
                var compact=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(v))!;
                compact.EventsAndNotifications=NarrativeScope.WithoutSites(v.EventsAndNotifications);
                compact.Map.HexTilesIncluded=false;
                compact.Map.ExploredHexTiles.Clear();
                Assert(NarrativeScope.Scoped(compact) && Story(compact).TargetEntityGuid==560 &&
                    !Story(compact).TargetColumn.HasValue && !Story(compact).TargetRow.HasValue &&
                    item.TargetColumn==0 && item.TargetRow==0 &&
                    !EnginePanelInspector.InspectPanel(compact,"events",null).Contains("(2,0)"),
                    "Compact view mutated the shared original or reported current city coordinates as event location.");
                foreach (var change in new Action<NarrativeEventDto>[]{
                    x=>x.ViewerEmpireIndex=null,x=>x.ViewerEmpireIndex=(seat+1)%4,x=>x.ObservedAtTurn--,
                    x=>x.ObservedLoadId="reloaded",x=>x.TargetEntityGuid=0,x=>x.TargetEntityGuid=8888888,
                    x=>x.TargetEntityGuid=null,x=>x.TargetColumn=null,x=>x.TargetRow=-1,x=>x.TargetColumn=3,
                    x=>x.TriggerTurn=null,x=>x.TriggerTurn=v.Meta.Turn+1,x=>x.TriggerTurn=-1,
                    x=>x.Choices[1].ChoiceIndex=0,x=>x.Choices[0].FailureFlags="Discard",x=>x.Choices[1].IsAvailable=true})
                {
                    var bad=Opening(seat);
                    change(Story(bad));
                    Assert(!NarrativeScope.Scoped(bad) && !PlayerEventReadings.CanNarrative(bad,902,0) &&
                        !EmpirePreviewChecks.CanQuery(bad,Query(bad)) &&
                        !EnginePanelInspector.InspectPanel(bad,"events",null).Contains("Example event"),
                        "Bad actor, trigger, menu or target escaped.");
                }
                item.TargetColumn=item.TargetRow=null;
                item.TargetEntityGuid=null;
                Assert(NarrativeScope.Scoped(v) && Panel().Contains("Example event") &&
                    !Panel().Contains("Known City") && !Panel().Contains("(0,0)"),"Unanchored event could not be played safely.");
                item.TargetEntityGuid=560;
                v.Settlements.Add(new(){SettlementGuid=560});
                Assert(!NarrativeScope.Scoped(v),"Ambiguous anchor confirmed.");
            }
        });

        run("Story20 stale details cannot add a hidden choice or substitute a disabled one",()=>{
            var v=Opening();
            var detail=new NarrativeEventDetailsPreviewDto{NarrativeEventGuid=902,
                Choices=[new(){ChoiceIndex=0,FailureFlags="None"},new(){ChoiceIndex=2,FailureFlags="Disable"}]};
            Assert(EmpirePreviewChecks.CanQuery(v,Query(v,2)) && !EmpirePreviewChecks.CanQuery(v,Query(v,1)) &&
                NarrativeScope.DetailChoices(v,detail,null),"Visible disabled option or a discarded option treated incorrectly.");
            detail.Choices.RemoveAt(0);
            Assert(NarrativeScope.DetailChoices(v,detail,2) && !NarrativeScope.DetailChoices(v,detail,null),
                "Partial menu became full.");
            detail.Choices[0].FailureFlags="None";
            Assert(!NarrativeScope.DetailChoices(v,detail,2),"Disabled option silently became enabled.");
            detail.Choices[0].ChoiceIndex=1;
            Assert(!NarrativeScope.DetailChoices(v,detail,1),"Hidden option accepted.");
        });

        run("Story20 preview only accepts a current visible ruler movement, never a hidden declaration",()=>{
            var v=Opening();
            v.CultureAndCivics.IdeologicalAxes=[new(){AxisName="Order",Value=0,SectionIndex=1,OrientationName="Left"}];
            var menu=Story(v).Choices[0];
            menu.Effects=[new(){Kind=NarrativePreviewScope.AxisEffect,DefinitionNames=["Order"],Amount=1}];
            var effect=new NarrativeChoiceEffectDetailDto{EffectType=NarrativePreviewScope.AxisEffect,
                AxisName="Order",AxisDelta=1,Localization="Visible ruler"};
            var diff=new NarrativeIdeologyShiftDto{AxisName="Order",CurrentValue=0,CurrentSection=1,CurrentOrientation="Left",
                PreviewValue=1,PreviewSection=2,PreviewOrientation="Right"};
            var item=new NarrativeChoiceDetailDto{ChoiceIndex=0,FailureFlags="None",Effects=[effect],
                IdeologyShifts=[diff],NewEffectLines=["Visible bonus"]};
            var p=new NarrativeEventDetailsPreviewDto{NarrativeEventGuid=902,Choices=[item]};
            var req=Query(v,0);
            var response=new NativeEmpireQueryResponse{Selection=req,NarrativeEvent=p,Succeeded=true,
                SandboxFrame=v.Meta.SandboxFrame,RequestStatus="Completed"};
            bool Valid()=>NarrativeScope.DetailChoices(v,p,0);
            string Panel()=>NativeEmpirePreviewPanels.Format(v,response);
            Assert(Valid() && Panel().Contains("Visible bonus") && EmpirePreviewChecks.SafeResponse(v,v,req,response),
                "The current native tooltip was lost.");
            var stale=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(v))!;
            stale.CultureAndCivics.IdeologicalAxes.Single().Value=1;
            Assert(!EmpirePreviewChecks.SafeResponse(v,stale,req,response),"A late preview used a new ruler.");
            effect.Localization="";
            Assert(!Valid() && !Panel().Contains("Visible bonus"),"An empty icon authorized a prediction.");
            effect.Localization="Visible ruler";
            diff.AxisName="Hidden";
            Assert(!Valid(),"A nonpublic axis was predicted.");
            diff.AxisName="Order";diff.PreviewValue=0;
            Assert(!Valid(),"An unchanged ruler disclosed a hidden internal declaration.");
            diff.PreviewValue=1;
            item.IdeologyShifts.Add(diff);
            Assert(!Valid(),"Duplicate ruler accepted.");
            item.IdeologyShifts.RemoveAt(1);
            diff.PreviewOrientation="Left";diff.PreviewSection=1;
            Assert(!Valid(),"An aggregate was attributed to an unchanged section.");
            item.NewEffectLines.Clear();
            Assert(Valid(),"A real value change within the same section disappeared.");
            menu.Effects[0].Amount=0;
            Assert(!Valid(),"A stale delta passed.");
            effect.AxisDelta=0;
            Assert(!Valid(),"A declared zero enabled a movement.");
            item.IdeologyShifts.Clear();
            Assert(Valid() && Panel().Contains("No verified change"),"A visible zero delta was removed.");
            item.NewCostModifierLines.Add("Unavailable");
            Assert(!Valid(),"An unverified secondary aggregate passed.");
            item.NewCostModifierLines.Clear();
            item.Failure="Internal";
            Assert(!Valid() && !Panel().Contains("Internal"),"The internal diagnostic reached a player.");
        });

        run("Story20 status preview distinguishes a real zero from a permanent effect and absent duration",()=>{
            var v=Opening();
            var row=new NarrativeEffectDto{Kind="SimulationEventEffect_ApplyStatus",DefinitionNames=["TestStatus"],
                DurationIsPermanent=true};
            Story(v).Choices[0].Effects=[row];
            var effect=new NarrativeChoiceEffectDetailDto{EffectType=row.Kind,StatusName="TestStatus",StatusDurationIsPermanent=true};
            var item=new NarrativeChoiceDetailDto{ChoiceIndex=0,FailureFlags="None",Effects=[effect]};
            var p=new NarrativeEventDetailsPreviewDto{NarrativeEventGuid=902,Choices=[item]};
            var response=new NativeEmpireQueryResponse{Selection=Query(v,0),NarrativeEvent=p,Succeeded=true};
            bool Valid()=>NarrativeScope.DetailChoices(v,p,0);
            string Panel()=>NativeEmpirePreviewPanels.Format(v,response);
            Assert(Valid() && Panel().Contains("Duration=permanent"),"A permanent effect became a finite timer.");
            effect.StatusDuration=int.MaxValue;
            Assert(!Valid() && !Panel().Contains("2147483647"),"An impossible timer escaped.");
            effect.StatusDuration=0;
            Assert(!Valid(),"A permanent effect also had a duration.");
            row.DurationIsPermanent=effect.StatusDurationIsPermanent=false;
            row.EffectiveDurationTurns=0;
            Assert(Valid() && Panel().Contains("Duration="),"A valid zero was dropped.");
            effect.StatusDuration=null;effect.StatusDurationIsPermanent=null;
            Assert(!Valid(),"A missing timer overwrote an observation.");
            row.DurationIsPermanent=null;row.EffectiveDurationTurns=null;
            Assert(Valid() && !Panel().Contains("Duration="),"Unknown status duration became zero.");
            row.Kind=effect.EffectType="SimulationEventEffect_AddInfluence";
            Assert(!Valid(),"A non-status effect carried a stale status.");
        });

        run("Story20 model batches cannot double answer a single narrative or osmosis decision",()=>{
            string os=PlayerEventIdentity.Offer(1,120,0,2,456,"CivicsShakedown","test","choice");
            static LlmToolCall Pick(string id,string key,string option)=>new(){Id=id,Name="resolve_event",
                ArgumentsJson=JsonSerializer.Serialize(new{eventId=key,choice=option})};
            static bool Allowed(params LlmToolCall[] calls)=>
                EmpireTurnToolSession.ValidateRoundCalls(calls,out _,out _)==null;
            Assert(!Allowed(Pick("a","902","0"),Pick("b","0902","2")) &&
                !Allowed(Pick("a",os,"purchase"),Pick("b",os,"discard")) &&
                Allowed(Pick("a","902","0"),Pick("b","903","2"),Pick("c",os,"discard")),
                "Alternative answers in a single reply or an unrelated event were conflated.");
            static GameActionCommandDto Choice(string id)=>new(){ActionType="choose_narrative_event",
                Parameters=new(){{"eventGuid",id},{"choiceIndex","0"}}};
            static GameActionCommandDto Offer(string id)=>new(){ActionType="resolve_osmosis_event",
                Parameters=new(){{"playerEventId",id},{"decision","discard"}}};
            Assert(!PendingChoiceBatch.Distinct([Choice("902"),Choice(" 0902 ")]) &&
                !PendingChoiceBatch.Distinct([Offer(os),Offer(os)]) &&
                PendingChoiceBatch.Distinct([Choice("902"),Choice("903"),Offer(os)]) &&
                !PendingChoiceBatch.Distinct([Choice(os)]) && !PendingChoiceBatch.Distinct([Offer("902")]),
                "Bridge batch confused a player key and a narrative identity.");
        });

        run("Story20 current effects preserve signed deltas, real zeros and names without bridge-authored text",()=>{
            var v=Opening();
            var c=Story(v).Choices[0];
            c.Effects=[new(){Kind="SimulationEventEffect_ModifyIdeologicalAxis",DefinitionNames=["Axis_B"],Amount=-2},
                new(){Kind="SimulationEventEffect_AddInfluence",Amount=0}];
            var lines=NarrativeEffects.Lines(c,true);
            Assert(NarrativeScope.Scoped(v) && lines.Count==2 && lines[0].Contains("Axis_B -2") &&
                lines[1].Contains("Influence 0"),"A known zero or an ideological delta was lost.");
            c.EffectLines=["Untrusted"];
            Assert(!NarrativeScope.Scoped(v) && !PlayerEventReadings.CanNarrative(v,902,0),
                "A second projection supplied alternate live data.");
            c.EffectLines=null;c.IdeologyEffectSummary="Synthetic";
            Assert(!NarrativeScope.Scoped(v),"Legacy axis text passed through the live boundary.");
            c.IdeologyEffectSummary=null;c.Effects=null!;
            Assert(!NarrativeScope.Scoped(v),"Incomplete structured effects treated as a complete empty list.");
            c.EffectLines=["Old recording"];
            Assert(NarrativeEffects.Lines(c,false).Single()=="Old recording" && NarrativeEffects.Lines(c,true).Count==0,
                "Old recordings or current inputs read the wrong representation.");
        });

        run("Story20 old snapshots remain interpretable without authorizing a current player session",()=>{
            var v=Opening();
            v.Meta.BridgeVersion="0.6.19";
            var item=Story(v);
            item.ViewerEmpireIndex=item.ObservedAtTurn=null;
            item.ObservedLoadId=null;
            item.TargetColumn=item.TargetRow=-1;
            item.TargetEntityGuid=0;
            Assert(NarrativeScope.Scoped(v) && !NarrativeScope.Scoped(v,true),"Unbound legacy event became live.");
            v.Meta.BridgeVersion="0.6.20";
            Assert(!NarrativeScope.Scoped(v),"Old target sentinel or missing viewer passed as modern.");
        });
    }
}
