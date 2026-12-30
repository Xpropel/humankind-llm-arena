using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunMinorArmyOrderTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Make()
        {
            var v=FieldView(2);v.Meta.IsAlive=true;
            v.Economy.MoneyStock=500;
            v.Military.VisibleForeignArmies.Single(a=>a.ArmyGuid==500).OwnerEmpireIndex=4;
            v.Settlements.Add(new(){SettlementGuid=1550,Status="Camp",CityFlags="None",TileIndex=1,MainTerritoryIndex=21});
            v.Diplomacy.KnownMinorFactions.Add(new(){MinorEmpireIndex=4,CampRequests={
                new(){ArmyGuid=500,TileIndex=2,ViewerEmpireIndex=2,MinorEmpireIndex=4,FailureFlags="None | None",
                    CanAccept=true,OfferedCampGuids=new(){1550}}},RentableArmies={
                new(){ArmyGuid=500,Column=2,Row=0,RentCost=150,CanRentNow=true}}});
            return v;
        }
        static bool Confirm(EmpireCompleteHumanView before,EmpireCompleteHumanView after,bool give,bool ticket=true)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,new(){
                ActionType=give?"give_camp_to_minor":"rent_mercenary_army",
                Parameters=new(){{"minorEmpireIndex","4"},{"armyGuid","500"},{"settlementGuid","1550"}}},
                new(){Succeeded=ticket,OrderResponse=ticket?"Valid":"Rejected",
                    OrderType=give?"OrderGiveCampToMinorFaction":"OrderRentArmy"},before,after).Outcome==OrderOutcomeKind.Applied;
        Run("T62 the exact contact price and the current treaty group control the offer",()=>
        {
            var v=Make();v.EraAndCulture.CurrentEraIndex=2;
            var m=v.Diplomacy.KnownMinorFactions[0];
            m.CampRequests.Clear();m.RentableArmies.Clear();
            m.LiveTreatyQuotes=true;m.EnactedTreatiesKnown=true;
            m.PatronizeFailures="NotInContactWithMinor";
            m.EnactTreatyFailures.Add("OpenContact=None");m.EnactTreatyCosts.Add(66);
            v.Economy.InfluenceStock=65.999f;
            Assert(!ActionAvailabilityEvaluator.CanInteractWithMinorNow(v,m),"Below the actual price.");
            v.Economy.InfluenceStock=66;
            Assert(ActionAvailabilityEvaluator.CanInteractWithMinorNow(v,m),"Exact balance should suffice.");
            m.EnactedTreaties.Add("OpenContact");
            Assert(!ActionAvailabilityEvaluator.CanInteractWithMinorNow(v,m),"Already active.");
            m.EnactedTreaties.Add("TradingCharter");m.EnactTreatyFailures.Add("MercenaryCharter=None");m.EnactTreatyCosts.Add(131);
            m.PatronageGroups.Add(new(){Level=1,Treaties={"TradingCharter","MercenaryCharter"}});
            Assert(m.ReplacedBy("MercenaryCharter")=="TradingCharter" && m.ReplacedBy("OpenContact")=="" &&
                EnginePanelInspector.FormatMinorPatronagePanelDetail(m,5000).Contains("replaces TradingCharter"),
                "Missing charter replacement.");
        });
        Run("T18 camp offer needs a visible requesting independent army, a matching viewer, and the selected own camp",()=>
        {
            var v=Make();
            bool Can()=>MinorArmyRules.CanGive(v,4,500,1550);
            var row=v.Diplomacy.KnownMinorFactions[0].CampRequests[0];
            Assert(Can() && !MinorArmyRules.CanGive(v,5,500,1550) && !MinorArmyRules.CanGive(v,4,33,1550) &&
                !MinorArmyRules.CanGive(v,4,500,1589),"Camp ownership/recipient mismatch.");
            row.ViewerEmpireIndex=1;
            Assert(!Can() && !PlayerViewBoundary.HasSafeOperations(v,[0,1,2]),"Cross-seat request was used.");
            row.ViewerEmpireIndex=2;row.FailureFlags="None | IsLocked";
            Assert(!Can(),"Blocked request accepted.");
            row.FailureFlags="None | None";row.CanAccept=false;
            Assert(!Can(),"Text bypassed the native flag.");
            row.CanAccept=true;v.Settlements.Last().CityFlags="Captured, Besieged";
            Assert(!Can(),"Besieged camp was selectable.");
            v.Settlements.Last().CityFlags="None";v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Can() && MinorArmyRules.HireOffer(v,4,500)==null,"Fogged minor location used.");
        });
        Run("T18 fogged handover requires the matching border and a bilateral confirmation",()=>
        {
            var before=Make();var after=Make();after.Meta.SandboxFrame++;
            before.Map.ExploredTerritories.Add(new(){TerritoryIndex=21,OwnerEmpireIndex=2,SettlementGuid=1550,SettlementCenterTileIndex=1});
            before.Diplomacy.KnownMinorFactions[0].EnactedTreatiesKnown=true;
            after.Settlements.Clear();
            after.Map.ExploredTerritories.Add(new(){TerritoryIndex=21,OwnerEmpireIndex=4});
            after.Map.ExploredHexTiles[1].TerritoryIndex=21;
            after.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            var recipient=after.Diplomacy.KnownMinorFactions[0];
            recipient.CampRequests.Clear();
            recipient.TerritoryIndices.Add(21);
            recipient.EnactedTreatiesKnown=true;
            recipient.EnactedTreaties.Add("OpenContact");
            Assert(!Confirm(before,after,true),"A border change alone is insufficient.");
            recipient.MyPatronageStock=20;
            Assert(!Confirm(before,after,true),"An unobserved prior balance was treated as zero.");
            before.Diplomacy.KnownMinorFactions[0].MyPatronageStock=0;
            before.Diplomacy.KnownMinorFactions[0].MyPatronageStockExact=0;
            Assert(Confirm(before,after,true),"The ordinary player lost visibility on giving the camp.");
            after.Map.ExploredTerritories.Last().OwnerEmpireIndex=5;
            Assert(!Confirm(before,after,true),"Wrong border.");
        });
        Run("Mercenary terms reach renters, lenders and original lenders without global contract slots",()=>
        {
            var v=Make();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=2,IsSelf=true},new(){EmpireIndex=1}];
            var contract=new MercenaryInfoDto{ArmyGuid=500,LenderEmpireIndex=4,RenterEmpireIndex=2,
                NumberOfTurnRemaining=6,TurnWhenRentingStarted=v.Meta.Turn,BattleThirdPartyReinforcement=false};
            v.Economy.MercenaryInfos=[contract];
            string Render(int seat)=>string.Join(" ",V065FollowupRenderFacts.BuildMercenaryLines(v.Economy,seat));
            Assert(MercenaryScope.Valid(v) && Render(2).Contains("Renter=YOU") && Render(4).Contains("Lender=YOU") &&
                Render(2).Contains("Remaining=6t") && Render(4).Contains("Remaining=6t") &&
                !Render(2).Contains("Contract** #") && Render(1)=="","Contract terms crossed a seat boundary.");
            contract.MercenaryIndex=777;
            contract.PoolAllocationIndex=778;
            Assert(!MercenaryScope.Valid(v) && !Render(2).Contains("777") && !Render(4).Contains("778"),
                "An allocator slot entered an action card.");
            contract.MercenaryIndex=contract.PoolAllocationIndex=-1;
            contract.OriginalLenderEmpireIndex=4;
            contract.LenderEmpireIndex=2;
            contract.RenterEmpireIndex=1;
            contract.BattleThirdPartyReinforcement=true;
            contract.NumberOfTurnRemaining=0;
            Assert(MercenaryScope.Valid(v) && Render(4).Contains("OriginalLender=YOU") &&
                Render(2).Contains("ThirdPartyJoin=True") && Render(1).Contains("Remaining=0t") && Render(0)=="",
                "An active third-party loan was lost or sent to a bystander.");
            v.Meta.KnownFameStandings.RemoveAt(1);
            Assert(!MercenaryScope.Valid(v) && MercenaryScope.KnownParty(v,1)==-1,
                "An undisclosed major party was revealed.");
            contract.RenterEmpireIndex=-1;
            Assert(MercenaryScope.Valid(v) && Render(2).Contains("Renter=unknown"),
                "An unidentified counterparty suppressed the lender's own duration.");
            v.Diplomacy.KnownMinorFactions.Clear();
            Assert(!MercenaryScope.Valid(v) && MercenaryScope.KnownParty(v,4)==-1,
                "An unseen original lender leaked.");
            contract.OriginalLenderEmpireIndex=-1;
            contract.TurnWhenRentingStarted=v.Meta.Turn+1;
            Assert(!MercenaryScope.Valid(v),"Future contract authorized.");
            contract.TurnWhenRentingStarted=v.Meta.Turn;
            v.Economy.MercenaryInfos.Add(contract);
            Assert(!MercenaryScope.Valid(v) && Render(2)=="","Duplicate contract was accepted.");
            Assert(MercenaryScope.InForce(1,3,3,false) && MercenaryScope.InForce(0,3,3,true) &&
                !MercenaryScope.InForce(0,3,3,false) && !MercenaryScope.InForce(0,3,null,true) &&
                !MercenaryScope.InForce(1,3,4,true) && !MercenaryScope.InForce(1,-1,null,false),
                "A freed slot, unverified lock or stale army link changed contract lifetime.");
        });
        Run("A transfer requires a matching destination and active contract evidence, never a stock drop alone",()=>
        {
            var before=Make();var after=Make();after.Meta.SandboxFrame++;
            after.Settlements.Clear();after.Economy.MoneyStock-=150;
            Assert(!Confirm(before,after,true) && !Confirm(before,after,false),"Partial evidence was trusted.");
            after.Map.ExploredTerritories.Add(new(){TerritoryIndex=21,SettlementGuid=1550,OwnerEmpireIndex=5,SettlementCenterTileIndex=1});
            Assert(!Confirm(before,after,true),"Wrong donee.");
            after.Map.ExploredTerritories.Last().OwnerEmpireIndex=4;
            Assert(Confirm(before,after,true) && !Confirm(before,after,true,false),"Missing exact transfer or rejected order verified.");
            after.Military.VisibleForeignArmies.Clear();
            after.Military.OwnArmies.Add(new(){ArmyGuid=500,OwnerEmpireIndex=2,IsMercenary=true});
            after.Economy.MercenaryInfos.Add(new(){ArmyGuid=500,LenderEmpireIndex=5,RenterEmpireIndex=2,NumberOfTurnRemaining=6});
            Assert(!Confirm(before,after,false),"Wrong lessor.");
            after.Economy.MercenaryInfos[0].LenderEmpireIndex=4;
            Assert(Confirm(before,after,false),"Matching contract ignored.");
        });
    }
}
