using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (bool VerifiedOk,string Feedback)? VerifyMinorArmyOrder(EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,Dictionary<string,string> p,bool give)
    {
        int me=before.Meta.EmpireIndex;
        if (!PlayerViewBoundary.SameFrameScope(before,after) || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            !int.TryParse(p.GetValueOrDefault("minorEmpireIndex"),out var minor) ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),out var army))return null;
        if (give)
        {
            if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"),out var id) ||
                !MinorArmyRules.CanGive(before,minor,army,id) ||
                after.Settlements.Any(s=>s.SettlementGuid==id))return null;
            var start=before.Settlements.Single(s=>s.SettlementGuid==id);
            var recipient=after.Diplomacy.KnownMinorFactions.SingleOrDefault(m=>m.MinorEmpireIndex==minor);
            var initial=before.Diplomacy.KnownMinorFactions.Single(m=>m.MinorEmpireIndex==minor);
            var delivered=after.Map.ExploredTerritories.SingleOrDefault(t=>t.TerritoryIndex==start.MainTerritoryIndex &&
                t.OwnerEmpireIndex==minor);
            if (delivered==null)return null;
            if (delivered.SettlementGuid==id && delivered.SettlementCenterTileIndex==start.TileIndex &&
                FieldOperationRules.Visible(after,start.TileIndex)!=null)
                return (true,$"Outpost {id} transferred to independent people {minor}, confirmed on your map in territory {start.MainTerritoryIndex}.");
            // Loss of the camp's sight can immediately hide its ID. In that case require
            // the original viewer-owned territory, matching public border change, closed
            // request AND independent bilateral evidence. Never ask for a hidden GUID.
            if (delivered.SettlementGuid!=0 || delivered.SettlementCenterTileIndex>=0 ||
                !before.Map.ExploredTerritories.Any(t=>t.TerritoryIndex==start.MainTerritoryIndex &&
                    t.OwnerEmpireIndex==me && t.SettlementGuid==id && t.SettlementCenterTileIndex==start.TileIndex) ||
                !after.Map.ExploredHexTiles.Any(h=>h.TileIndex==start.TileIndex && h.TerritoryIndex==start.MainTerritoryIndex &&
                    h.VisibilityState=="ExploredFogged") || recipient==null ||
                !recipient.TerritoryIndices.Contains(start.MainTerritoryIndex) || initial.TerritoryIndices.Contains(start.MainTerritoryIndex) ||
                recipient.CampRequests.Count!=0 || !initial.EnactedTreatiesKnown || !recipient.EnactedTreatiesKnown ||
                !recipient.EnactedTreaties.Contains("OpenContact") || !(DiplomacyNumbers.Patronage(recipient)>DiplomacyNumbers.Patronage(initial)))
                return null;
            return (true,$"Transferred outpost {id} in territory {start.MainTerritoryIndex} to independent people {minor}. " +
                $"Border and Open Contact confirmed. Patronage {DiplomacyNumbers.Amount(initial.MyPatronageStockExact,initial.MyPatronageStock,true)} -> {DiplomacyNumbers.Amount(recipient.MyPatronageStockExact,recipient.MyPatronageStock,true)}. The site has left live sight.");
        }
        if (MinorArmyRules.HireOffer(before,minor,army)==null || FieldOperationRules.Army(before,army)!=null ||
            FieldOperationRules.Army(after,army) is not {IsMercenary:true})return null;
        var contract=after.Economy.MercenaryInfos.FirstOrDefault(x=>x.ArmyGuid==army &&
            x.RenterEmpireIndex==me && x.LenderEmpireIndex==minor && x.NumberOfTurnRemaining>0);
        if (contract==null || before.Economy.MercenaryInfos.Any(x=>x.ArmyGuid==army && x.RenterEmpireIndex==me))return null;
        return (true,$"Hired army {army} from independent people {minor}. Your contract has {contract.NumberOfTurnRemaining} turns remaining. Treasury {before.Economy.MoneyStock:0.###} -> {after.Economy.MoneyStock:0.###}.");
    }
}
