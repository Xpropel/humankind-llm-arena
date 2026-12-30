using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // The siege panel and the map have separate visibility contracts. Route
    // an unresolved ID only from a current, unambiguous participant record.
    // Do not resolve a city, a coordinate, or a placement cursor from it.
    internal static string SiegePanelForUnresolvedCity(EmpireCompleteHumanView view,string? input)
    {
        var m=view?.Meta;
        if(m is not {IsAlive:true,WorldSeed:null,EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0} ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || m.NumberOfMajorEmpires<=m.EmpireIndex ||
           view!.UnavailableSections is not {Count:0} || view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null ||
           view.Military?.ActiveBattles is not {} battles || view.Military.ActiveSieges is not {} sieges ||
           !ulong.TryParse(input,NumberStyles.None,CultureInfo.InvariantCulture,out var city) || city==0 ||
           input!=city.ToString(CultureInfo.InvariantCulture) || view.Settlements==null ||
           view.Settlements.Any(t=>t==null || t.SettlementGuid==city))return "";
        if(sieges.Where(t=>t?.SettlementGuid==city).Take(2).ToArray() is not [var s] ||
           !s.IsVisibleToViewer || s.SiegeDataStale || s.SiegeState!="WaitTurn" || s.BattleGuid==0 ||
           s.ViewerRole!="Besieger" || s.BesiegerEmpireIndex!=m.EmpireIndex || s.DefenderEmpireIndex<0 ||
           s.DefenderEmpireIndex==m.EmpireIndex || s.DefenderEmpireIndex>=m.NumberOfMajorEmpires ||
           s.ViewerBattleSlot is not int slot || slot<0 || sieges.Count(z=>z?.BattleGuid==s.BattleGuid)!=1 ||
           !GetSafeActiveSieges(view).Contains(s))return "";
        if(battles.Where(t=>t?.BattleGuid==s.BattleGuid).Take(2).ToArray() is not [var b] ||
           b.IsFinished || b.BattleState!="Siege" || b.AttackerEmpireIndex!=m.EmpireIndex ||
           b.DefenderEmpireIndex!=s.DefenderEmpireIndex || slot!=b.ViewerBattleSlot ||
           battles.Count(z=>z?.ViewerBattleSlot==slot)!=1 ||
           b.ViewerTurn is not {OwnContenderVerified:true,ViewerRole:"Attacker",BattleState:"Siege"} viewer ||
           viewer.EmpireIndex!=m.EmpireIndex)return "";
        return FormattableString.Invariant($" Your siege panel lists this ID at F{m.SandboxFrame}. A city listed there can be outside map sight. For the siege, use view_panel(tab=\"military\", targetId=\"battle:{b.BattleGuid}\"). No city footprint returned.");
    }
}
