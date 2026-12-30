using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Both paths invoke the production verifier. The normal architecture suite always expects the new note.
    internal static void RunProcessionFieldRead275(Action<string,Action> run,bool expectNotice=true)
    {
        const string annotation=" Faith above is the city's district field. At F25 and F28, the city total and the sum of 75 shown district rows were both 168/t. Cause unconfirmed.";
        const string aligned=" F25 -> F28 | Faith/t matches the city total, city district field and sum of 75 shown district rows at both frames.";
        const string disputed=" Own cityId=746 F25 -> F28 | Faith/t, city total 165 -> 168, 75 shown district rows 165 -> 168, city district field 165 -> 165. The field and rows differ. Recheck view_panel(tab=\"cities\",targetId=\"746:overview\").";
        string start="procession executed in **Fixture** (`cityId=746`) at T52. GainedStatus=[`Status_Settlement_Procession` (2/2t)], "+
            $"Money=`{100f:0.0##} -> {40f:0.0##}`, ";
        const string field="Faith=`+165.0 -> +168.0/t`, ";
        const string target="Stability target=`30% -> 36%`.";
        var original=start+field+target;

        // The clock pattern resembles a published observation. Neither the action nor this synthetic city is an AM record.
        static EmpireCompleteHumanView View(bool spent,int meter,int sum,int total)
        {
            const string effect="Status_Settlement_Procession";
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.IsAlive=true;m.NumberOfMajorEmpires=4;m.EmpireIndex=0;m.EmpireGuid=200;
            m.Turn=52;m.GameId="fixture";m.LoadId="load";m.BridgeVersion="0.6.20";
            m.SandboxFrame=spent?28:25;m.SeatObservationSequence=spent?33:30;m.ObservationSequence=spent?133:130;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);m.WorldWidth=10;m.WorldHeight=10;
            v.Economy.FixedPointScale=1000;
            v.Economy.MoneyStock=spent?40:100;v.Economy.MoneyStockExact=spent?40:100;v.Economy.MoneyStockRaw=spent?40000:100000;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=20,Column=0,Row=2,TerritoryIndex=4,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=4,OwnerEmpireIndex=0,SettlementGuid=746,
                SettlementStatus="City",SettlementCenterTileIndex=20,Claimed=true,IsOwnedByCity=true}];
            var c=new SettlementCompleteState{SettlementGuid=746,Name="Fixture",TileIndex=20,Column=0,Row=2,
                MainTerritoryIndex=4,Status="City",StabilityTarget=spent?36:30,
                LiveMeasures=new(){ExactYields=new(){Faith=meter,StabilityTarget=spent?36:30},
                    SumOfFaithInSettlementExact=total,SumOfFaithInSettlement=total},
                ProcessionAction=new(){StatusDefinitionName=effect,ActionName="Procession",EffectDurationTurns=2,
                    IsAvailable=!spent,FailureFlags=spent?"ActionNotReady":"None",EffectIsPermanent=false,
                    MoneyCost=60,MoneyCostExact=60,PopulationCostExact=0,InfluenceCostExact=0,
                    CooldownDuration=2,RemainingCooldown=spent?2:null}};
            c.Yields.Faith=meter;
            c.Districts=Enumerable.Range(20,75).Select(tile=>new DistrictCompleteState
            {
                DistrictGuid=(ulong)(1000+tile),TileIndex=tile,Column=tile%10,Row=tile/10,
                DefinitionName="District",Yields=new(){Faith=tile==20?sum-148:2}
            }).ToList();
            c.ActiveStatuses=[];
            if(spent)c.ActiveStatuses.Add(new(){DefinitionName=effect,State="Running",RemainingTurns=2,InitialDuration=2,TurnWhenApplied=52});
            v.Settlements=[c];
            return v;
        }

        static (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            Action<GameActionResultDto>? edit=null)
        {
            var cmd=new GameActionCommandDto{ActionId="case",ActionType="settlement_procession",Parameters=new(){["settlementGuid"]="746"}};
            var ticket=new GameActionResultDto{Succeeded=true,ActionType=cmd.ActionType,ActionId=cmd.ActionId,
                OrderType="OrderSettlementStartProcession",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            edit?.Invoke(ticket);
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
        }
        EmpireCompleteHumanView Earlier()=>View(false,165,168,168);
        EmpireCompleteHumanView Later()=>View(true,168,168,168);
        run("R281.Procession. A zero follower hint cannot establish a zero city-total change",()=>{
            static EmpireCompleteHumanView Base(bool after)
            {
                var v=View(after,165,165,165);
                v.Religion.StateReligionIndex=3;v.Religion.StateReligionName="Fixture Creed";
                v.Religion.KnownReligions=[new(){ReligionIndex=3,Name="Fixture Creed",FollowersCount=0}];
                var c=v.Settlements[0];
                c.StabilityTarget=30;c.LiveMeasures.ExactYields.StabilityTarget=30;
                c.LiveMeasures.FollowerCount=0;
                return v;
            }
            var a=Base(false);var b=Base(true);
            const string caution=" [Procession: Faith change unclear. Compare field and total in :overview.]";
            string expected=start+"Stability target=`30% -> 30%`.";
            string zero=global::HumankindArena.CliHost.EnginePanelInspector.FormatProcessionZeroFollowerWarning(b,b.Settlements[0],true);
            Assert(zero.Contains("`+0` Faith") && Read(a,b)==(OrderOutcomeKind.Applied,expected+zero),"Preserve complete zero-follower readings.");
            void NoZero(EmpireCompleteHumanView left,EmpireCompleteHumanView right,Action<GameActionResultDto>? edit=null)=>
                Assert(Read(left,right,edit)==(OrderOutcomeKind.Applied,expected+caution),"Unsupported zero claim or changed main receipt.");
            foreach(var n in new[]{164,166}){
                b=Base(true);
                b.Settlements[0].LiveMeasures.SumOfFaithInSettlement=n;
                b.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=n;
                NoZero(a,b); // Both district fields still read 165. Only the city total changed.
            }
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                v=>v.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=null,
                v=>v.Settlements[0].LiveMeasures.SumOfFaithInSettlement=166,
                v=>v.Settlements[0].Districts[0].Yields.Faith=null,
                v=>v.Settlements[0].Districts[1].DistrictGuid=v.Settlements[0].Districts[0].DistrictGuid,
                v=>v.Settlements[0].LiveMeasures.ExactYields.Faith=null,
                v=>v.Settlements[0].Yields.Faith=166,
                v=>v.Settlements[0].StabilityTarget=31,
                v=>v.Map.ExploredTerritories[0].Claimed=null,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                v=>v.Meta.SeatObservationSequence=30,
                v=>v.Meta.NumberOfMajorEmpires++,
                v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)),
                v=>v.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,
                v=>v.Economy.FixedPointScale=100,
                v=>v.Religion.StateReligionIndex=2}){
                b=Base(true);edit(b);NoZero(a,b);
            }
            NoZero(a,Base(true),t=>t.PostOrderResponseValue=null);
            a.Settlements[0].LiveMeasures.FollowerCount=1;NoZero(a,Base(true));a=Base(false);
            b=Base(true);b.Settlements[0].LiveMeasures.FollowerCount=1;
            Assert(Read(a,b)==(OrderOutcomeKind.Applied,expected),"No new zero warning for a positive count.");
            b=Base(true);b.Meta.EmpireGuid++;
            var rejected=Read(a,b);
            Assert(rejected.Outcome==OrderOutcomeKind.PendingOrUnverified && !rejected.Feedback.Contains("Procession:"),"Foreign receipt.");
        });
        run("R275.Only the city district field changed during procession",()=>{
            var a=Earlier();var b=Later();
            string wanted=original+(expectNotice?annotation:"");
            Assert(Read(a,b)==(OrderOutcomeKind.Applied,wanted),"Unexpected procession qualification.");
            b.Settlements[0].Districts.Reverse();
            Assert(Read(a,b)==(OrderOutcomeKind.Applied,wanted),"Row ordering is not a change of district identity.");
            Assert(Read(View(false,165,165,165),Later())==(OrderOutcomeKind.Applied,original+aligned),
                "An already aligned, changed city total must keep its original receipt.");
            Assert(Read(View(false,165,165,165),View(true,165,168,168))==(OrderOutcomeKind.Applied,start+target+disputed),
                "An unresolved field must keep all three old readings.");
            Assert(Read(View(false,165,168,167),Later())==(OrderOutcomeKind.Applied,original),
                "A changed total cannot be described as stable.");
            Assert(Read(Earlier(),View(true,168,168,167))==(OrderOutcomeKind.Applied,original),
                "The new field matching the rows cannot override a different total.");
        });
        run("R275.No new faith qualification on changed rows, missing data or unrelated status",()=>{
            void Reject(Action<EmpireCompleteHumanView> edit){
                var b=Later();edit(b);
                var result=Read(Earlier(),b);
                Assert(result.Outcome==OrderOutcomeKind.Applied && !result.Feedback.Contains("Faith above",StringComparison.Ordinal),
                    "A missing or contradictory meter changed the original status decision or produced a qualification.");
            }
            Reject(b=>{var rows=b.Settlements[0].Districts;rows[0].Yields.Faith=19;rows[1].Yields.Faith=3;});
            Reject(b=>b.Settlements[0].Districts[0].DefinitionName="Other");
            Reject(b=>b.Settlements[0].Districts[0].DistrictGuid=9988);
            Reject(b=>b.Settlements[0].Districts[0].DistrictGuid=b.Settlements[0].Districts[1].DistrictGuid);
            Reject(b=>b.Settlements[0].Districts[0].Yields.Faith=null);
            Reject(b=>b.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=null);
            Reject(b=>b.Settlements[0].LiveMeasures.ExactYields.Faith=null);
            Reject(b=>b.Settlements[0].LiveMeasures.SumOfFaithInSettlement=167);
            Reject(b=>b.Settlements[0].ProcessionAction.RemainingCooldown=1);
            Reject(b=>b.Settlements[0].ActiveStatuses[0].RemainingTurns=1);
            Reject(b=>b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged");
            Reject(b=>b.Map.ExploredTerritories[0].Claimed=null);
            Reject(b=>b.Map.ExploredTerritories[0].OwnerEmpireIndex=1);
            Reject(b=>b.UnavailableSections.Add("Map"));
            // A different known live empire invalidates the entire observation, including status changes.
            var foreign=Later();foreign.Meta.EmpireGuid++;
            var unbound=Read(Earlier(),foreign);
            Assert(unbound.Outcome==OrderOutcomeKind.PendingOrUnverified && !unbound.Feedback.Contains("Faith above",StringComparison.Ordinal),
                "A different live empire confirmed a procession or supplied its faith reading.");
            Reject(b=>b.Meta.NumberOfMajorEmpires=3);
            Reject(b=>b.Economy.FixedPointScale=100);
            Reject(b=>b.Meta.WorldSeed=42);
            Reject(b=>b.Map.ExploredHexTiles.Add(b.Map.ExploredHexTiles[0]));
            Reject(b=>b.Settlements.Add(new(){Name="Fixture",SettlementGuid=999,Status="City",
                MainTerritoryIndex=6,Column=8,Row=9,TileIndex=98,Districts=[b.Settlements[0].Districts[0]]}));
            Reject(b=>b.Meta.SeatObservationSequence=30);
            Reject(b=>b.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(25));
            Reject(b=>b.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
            foreach(var edit in new Action<EmpireCompleteHumanView>[]{
                b=>b.Meta.LoadId="other",b=>b.Meta.GameId="other",b=>b.Meta.EmpireIndex=1,b=>b.Meta.Turn++,
                b=>b.Meta.SandboxFrame=25,b=>b.Settlements[0].ActiveStatuses.Clear()}){
                var changed=Later();edit(changed);
                var miss=Read(Earlier(),changed);
                Assert(miss.Outcome==OrderOutcomeKind.PendingOrUnverified && !miss.Feedback.Contains("Faith above"),
                    "An unconfirmed or cross-scope order gained a faith notice.");
            }
            Assert(Read(Earlier(),Later(),x=>x.ActionId="other").Feedback==original,"Wrong native action.");
            Assert(Read(Earlier(),Later(),x=>x.PostOrderResponseValue=2).Feedback==original,"Conflicting native status.");
            Assert(Read(Earlier(),Later(),x=>x.PostOrderResponseValue=null).Feedback==original,"Missing native status.");
            Assert(Read(Earlier(),Later(),x=>x.EngineFailureFlags=["flag"]).Feedback==original,"Native failure flag.");
        });
    }
}
