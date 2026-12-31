using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOsmosisScienceChecks(Action<string,Action> run)
    {
        string id="osmosis:"+new string('a',32);
        EmpireCompleteHumanView Frame(bool post)
        {
            var v=FieldView(2);var m=v.Meta;m.EmpireIndex=2;m.IsAlive=true;m.NumberOfMajorEmpires=4;
            m.GameId="g";m.LoadId="l";m.Turn=6;m.SandboxFrame=post?970:967;m.SeatObservationSequence=post?52:51;
            m.BridgeVersion=ArenaRelease.Current;m.KnownFameStandings=[new(){EmpireIndex=2},new(){EmpireIndex=3}];
            v.UnavailableSections.Clear();
            v.Settlements=[new(){SettlementGuid=736,MainTerritoryIndex=41,Status="City"}];
            v.CultureAndCivics.OsmosisListComplete=true;
            v.CultureAndCivics.ActiveOsmosisEvents=post?[]:[new(){PlayerEventId=id,OsmosisType="TechnologyForSale",Receiver=2,
                InfluencerEmpireIndex=3,ItemName="Tech_B",DiscardScienceBoostExact=36,DiscardScienceBoost=36,
                DiscardInfluenceCostExact=0,DiscardInfluenceCost=0,DiscardFailureFlags="None",DiscardOrderValid=true,
                PurchaseOrderValid=false,IsChoice=true,SettlementGuid=736,TerritoryIndex=41}];
            v.Economy=new(){FixedPointScale=1000,MoneyStockRaw=16000,MoneyStock=16,MoneyStockExact=16,
                InfluenceStockRaw=13000,InfluenceStock=13,InfluenceStockExact=13};
            v.Technology=new(){CompletedCount=post?3:0,ResearchStockExact=0,CurrentResearchStock=0,
                ResearchStockSource="Simulation.TechnologyQueue.CurrentResourceStock",QueueViewerEmpireIndex=2,
                QueueObserved=true,QueueSource="Simulation.TechnologyQueue"};
            foreach(var (key,cost,previous,next) in new[]{("Tech_A",9,8,9),("Tech_B",9,0,9),("Tech_C",25,0,25),("Tech_D",45,0,1)}){
                int spent=post?next:previous;bool queued=spent!=cost;
                v.Technology.AllTechnologies.Add(new(){DefinitionName=key,Cost=cost,CostExact=cost,IsInQueue=queued,
                    State=queued?"Available":"Completed",InvestedScience=spent,InvestedScienceExact=spent});
                if(queued)v.Technology.Queue.Add(new(){DefinitionName=key,Cost=cost,CostExact=cost,
                    QueueIndex=v.Technology.Queue.Count,InvestedScience=spent,InvestedScienceExact=spent});
            }
            return v;
        }
        var c=new GameActionCommandDto{ActionType="resolve_osmosis_event",ActionId="e",Parameters=new(){
            ["playerEventId"]=id,["decision"]="discard"}};
        var r=new GameActionResultDto{ActionId="e",ActionType=c.ActionType,Succeeded=true,OrderType="OrderDiscardCulturalOsmosisEvent",
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        string Show(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>SimulationOrderToolHandler.OsmosisResearchEvidence(c,r,a,b);
        EmpireCompleteHumanView Shakedown(bool post){
            var v=Frame(post);var m=v.Meta;
            m.WorldWidth=76;m.WorldHeight=43;m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            v.CultureAndCivics.Civics=[new(){DefinitionName="Civics_Justice01",Status="Enacted",
                ActiveChoiceName="Civics_Justice01_Choice01",Choices=[new(){Name="Civics_Justice01_Choice01",ChoiceIndex=0},
                    new(){Name="Civics_Justice01_Choice02",ChoiceIndex=1}]}];
            if(!post){
                var e=v.CultureAndCivics.ActiveOsmosisEvents[0];
                e.OsmosisType="CivicsShakedown";e.ItemName="Civics_Justice01";e.CivicChoiceName="Civics_Justice01_Choice02";
                e.EffectsDefinition="OsmosisEffectsCivicsShakedown";
                e.DiscardScienceBoost=0;e.DiscardScienceBoostExact=0;e.CivicsPublicOrderPenalty=-50;e.CivicsPublicOrderPenaltyExact=-50;
            }
            var town=v.Settlements[0];town.TileIndex=1193;town.Column=53;town.Row=15;
            town.StabilityCurrent=51.5f;town.StabilityTarget=post?0:49;
            town.LiveMeasures=new(){ExactYields=new(){StabilityCurrent=51.5m,StabilityTarget=post?0:49}};
            town.StabilityBreakdown=[new(){DescriptorName="District",Gain=-50,GainRaw=-50000,GainExact=-50}];
            if(post)town.StabilityBreakdown.Add(new(){DescriptorName="Effect_Status_City_Defiant",SourceType="Settlement",
                Operation="Sub",Gain=-50,GainRaw=-50000,GainExact=-50});
            return v;
        }
        run("R300 osmosis. Preview an event rule using the same popup on both panels",()=>{
            const string pointer="Event rule. Preview via view_panel(tab=\"events\", targetId=eventId).";
            foreach(var v in new[]{Shakedown(false),Frame(false)}){
                var row=v.CultureAndCivics.ActiveOsmosisEvents[0];
                if(row.OsmosisType=="TechnologyForSale")row.EffectsDefinition="OfferEffects";
                foreach(string tab in new[]{"events","cultures"}){
                    var text=EnginePanelInspector.InspectPanel(v,tab,null);
                    Assert(text.Contains(row.EffectsDefinition) && text.Contains($"eventId=\"{id}\"") &&
                        text.Split(pointer,StringSplitOptions.None).Length==2 &&
                        text.Contains("resolve_event(") && text.Contains("discard"),"lost preview or choice on "+tab);
                }
            }
        });
        run("R300 osmosis. Withhold preview advice without an observed, scoped offer",()=>{
            for(int n=0;n<8;n++){
                var v=Shakedown(false);
                var row=v.CultureAndCivics.ActiveOsmosisEvents[0];
                switch(n){
                    case 0:row.IsChoice=false;break;
                    case 1:row.EffectsDefinition=" ";break;
                    case 2:v.CultureAndCivics.OsmosisListComplete=false;break;
                    case 3:row.OsmosisType="ScientificOsmosis";break;
                    case 4:row.Receiver=1;break;
                    case 5:row.PlayerEventId="osmosis:0";break;
                    case 6:v.CultureAndCivics.ActiveOsmosisEvents.Add(row);break;
                    default:v.Meta.BridgeVersion="0.6.19";break;
                }
                foreach(string tab in new[]{"events","cultures"})
                    Assert(!EnginePanelInspector.InspectPanel(v,tab,null).Contains("Event rule. Preview via"),
                        "unbound preview on "+tab+" case "+n);
            }
        });
        run("SR37 civic pressure distinguishes a retained law, Defiant penalty, current and target stability",()=>{
            var v=Shakedown(false);var w=Shakedown(true);
            string text=SimulationOrderToolHandler.OsmosisCivicEvidence(c,r,v,w);
            Assert(text==" Kept Civics_Justice01_Choice01. City 736 F967 -> F970 | New Defiant stability modifier -50 | Current 51.5 -> 51.5 | Target 49 -> 0." &&
                Show(v,w)=="" && SimulationOrderToolHandler.OsmosisCivicEvidence(c,r,Frame(false),Frame(true))=="","wrong effect "+text);
        });
        run("SR37 civic pressure rejects a changed offer, law, stale clock, unrelated district or missing exact value",()=>{
            for(int i=0;i<30;i++){
                var a=Shakedown(false);var b=Shakedown(true);var site=b.Settlements[0];var d=site.StabilityBreakdown.Last();
                var law=b.CultureAndCivics.Civics[0];var offer=a.CultureAndCivics.ActiveOsmosisEvents[0];
                switch(i){
                    case 0:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 1:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 2:b.Meta.GameId="else";break;
                    case 3:b.Meta.LoadId="other";break;
                    case 4:b.Meta.EmpireIndex=3;break;
                    case 5:b.Meta.WorldSeed=3;break;
                    case 6:offer.Receiver=3;break;
                    case 7:offer.CivicsPublicOrderPenalty=-49;break;
                    case 8:offer.DiscardScienceBoost=36;offer.DiscardScienceBoostExact=36;break;
                    case 9:offer.DiscardOrderValid=false;break;
                    case 10:law.ActiveChoiceName=offer.CivicChoiceName;break;
                    case 11:law.Choices.Clear();break;
                    case 12:law.Choices[0].ChoiceIndex=1;break;
                    case 13:law.Status="Available";break;
                    case 14:site.SettlementGuid++;break;
                    case 15:site.MainTerritoryIndex++;break;
                    case 16:site.StabilityTarget=49;break;
                    case 17:site.LiveMeasures.ExactYields.StabilityCurrent=null;break;
                    case 18:site.StabilityBreakdown.Add(d);break;
                    case 19:d.GainRaw=-49;break;
                    case 20:d.Operation="Add";break;
                    case 21:d.DescriptorName="District";break;
                    case 22:d.SourceType="Army";break;
                    case 23:a.Settlements[0].StabilityBreakdown.Add(d);break;
                    case 24:b.CultureAndCivics.OsmosisListComplete=false;break;
                    case 25:offer.EffectsDefinition="Other";break;
                    case 26:offer.CivicsPublicOrderPenaltyExact=null;break;
                    case 27:b.UnavailableSections.Add("Cities");break;
                    case 28:site.StabilityBreakdown.Remove(d);break;
                    case 29:b.CultureAndCivics.ActiveOsmosisEvents.Add(offer);break;
                }
                Assert(SimulationOrderToolHandler.OsmosisCivicEvidence(c,r,a,b)=="","unsupported effect "+i);
            }
        });
        run("SR37 nonzero stock retains the grant when no research is in progress",()=>{
            EmpireCompleteHumanView Saved(bool post){
                var x=Frame(false);
                x.Meta.SandboxFrame=post?18:15;x.Meta.SeatObservationSequence=post?27:24;
                x.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(x.Meta.SandboxFrame);
                x.Technology.ResearchStockExact=post?258:63;x.Technology.CurrentResearchStock=post?258:63;
                x.Technology.Queue.Clear();x.Technology.QueueConstraints=[];
                foreach(var item in x.Technology.AllTechnologies)item.IsInQueue=false;
                var card=x.CultureAndCivics.ActiveOsmosisEvents.Single();
                card.DiscardScienceBoostExact=195;card.DiscardScienceBoost=195;
                if(post)x.CultureAndCivics.ActiveOsmosisEvents.Clear();
                return x;
            }
            for(int i=0;i<27;i++){
                var a=Saved(false);var b=Saved(true);
                var x=a.Technology;var y=b.Technology;var u=x.AllTechnologies[1];var v=y.AllTechnologies[1];
                switch(i){
                    case 1:y.AllTechnologies.Reverse();break;
                    case 2:y.CurrentResearchStock=195;y.ResearchStockExact=195;break;
                    case 3:y.CurrentResearchStock=257.99f;y.ResearchStockExact=257.99m;break;
                    case 4:y.CurrentResearchStock=258.01f;y.ResearchStockExact=258.01m;break;
                    case 5:y.CurrentResearchStock=null;break;
                    case 6:x.ResearchStockExact=null;break;
                    case 7:y.QueueViewerEmpireIndex=3;break;
                    case 8:y.ResearchStockSource="AI";break;
                    case 9:y.QueueConstraints=null!;break;
                    case 10:y.CompletedCount++;break;
                    case 11:v.State="Completed";y.CompletedCount++;break;
                    case 12:y.AllTechnologies.Remove(v);break;
                    case 13:v.Cost=10;v.CostExact=10;break;
                    case 14:v.InvestedScience=1;v.InvestedScienceExact=1;break;
                    case 15:v.EraIndex++;break;
                    case 16:v.State="LockedByEra";break;
                    case 17:u.IsInQueue=null;break;
                    case 18:v.InvestedScienceExact=null;break;
                    case 19:v.Cost=null;break;
                    case 20:y.AllTechnologies.Add(v);break;
                    case 21:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 22:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 23:b.Economy.MoneyStockRaw++;break;
                    case 24:b.Meta.LoadId="different";break;
                    case 25:x.QueueSource="other";break;
                    case 26:b.Settlements[0].SettlementGuid++;break;
                }
                var receipt=Show(a,b);
                Assert(i<2?receipt==" Discard quote +195 Science matches the observed research change. Queue allocations [none]. Unspent Science 63 -> 258.":receipt=="","grant "+i);
            }
        });
        run("SR37 osmosis science reconciles three completions and a partial fourth row",()=>{
            var v=Frame(false);var w=Frame(true);string result=Show(v,w);
            Assert(result.Contains("Discard quote +36 Science matches") && result.Contains("Tech_A +1 (8 -> 9/9 completed)") &&
                result.Contains("Tech_B +9") && result.Contains("Tech_C +25") && result.Contains("Tech_D +1 (0 -> 1/45)") &&
                result.Contains("Unspent Science 0 -> 0.") && !result.Contains(id),"Partial allocation or sensitive lookup.");
            w.Technology.Queue.Clear();w.Technology.AllTechnologies.RemoveAt(3);
            v.Technology.Queue.RemoveAt(3);v.Technology.AllTechnologies.RemoveAt(3);
            w.Technology.CurrentResearchStock=1;w.Technology.ResearchStockExact=1;
            Assert(Show(v,w).Contains("Unspent Science 0 -> 1."),"Lost excess stock.");
        });
        run("SR37 osmosis science withholds contradictory transitions and cross-session totals",()=>{
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.GameId="x",v=>v.Meta.LoadId="x",v=>v.Meta.EmpireIndex=0,v=>v.Meta.Turn++,v=>v.Meta.SandboxFrame=967,
                v=>v.Economy.MoneyStockRaw=15000,v=>v.Economy.InfluenceStockExact=12,v=>v.Settlements[0].MainTerritoryIndex=40,
                v=>v.UnavailableSections.Add("Technology"),v=>v.Technology.QueueObserved=false,v=>v.Technology.QueueViewerEmpireIndex=3,
                v=>v.Technology.QueueSource="AI",v=>v.Technology.Queue[0].QueueIndex=2,v=>v.Technology.Queue[0].InvestedScienceExact=2,
                v=>v.Technology.Queue.Clear(),v=>v.Technology.AllTechnologies[1].State="Available",v=>v.Technology.CompletedCount=4,
                v=>v.Technology.AllTechnologies[0].CostExact=null,v=>v.Technology.AllTechnologies.Add(v.Technology.AllTechnologies[0]),
                v=>v.Technology.ResearchStockExact=1,v=>v.CultureAndCivics.OsmosisListComplete=false}){
                var v=Frame(true);change(v);Assert(Show(Frame(false),v)=="","Unverified science allocation.");
            }
            foreach(var change in new Action<CulturalOsmosisDto>[]{x=>x.DiscardScienceBoostExact=35,x=>x.DiscardScienceBoost=35,
                x=>x.DiscardInfluenceCost=1,x=>x.Receiver=1,x=>x.DiscardOrderValid=false,x=>x.ItemName="Tech_Z",
                x=>x.PlayerEventId="",x=>x.SettlementGuid=10,x=>x.IsChoice=false,x=>x.DiscardFailureFlags="Other"}){
                var v=Frame(false);change(v.CultureAndCivics.ActiveOsmosisEvents[0]);
                Assert(Show(v,Frame(true))=="","Unverified event.");
            }
        });
    }
}
