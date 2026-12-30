using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    // The lesser empire and independent peoples share the non-major index space.
    // The explicit, player-visible battle side flag survives when a strategic
    // army is absent from the map during a battle.
    public static bool ParticipantWildlife(EmpireCompleteHumanView? view,int actor)
    {
        if(view?.Meta is not { NumberOfMajorEmpires:>0, EmpireIndex:>=0 } m ||
            actor<m.NumberOfMajorEmpires || actor==m.EmpireIndex ||
            view.Military?.ActiveBattles==null ||
            view.Diplomacy?.KnownMinorFactions?.Any(p=>p?.MinorEmpireIndex==actor)==true ||
            view.Diplomacy?.MajorRelations?.Any(p=>p?.OtherEmpireIndex==actor)==true ||
            m.KnownFameStandings?.Any(p=>p?.EmpireIndex==actor)==true ||
            view.Military.VisibleForeignArmies?.Any(a=>a?.OwnerEmpireIndex==actor &&
                (a.IsMinorEmpireArmy==true || a.IsAnimal==false))==true)return false;
        bool observed=false;
        foreach(var battle in view.Military.ActiveBattles)
        {
            if(battle==null || battle.BattleGuid==0 || !TacticalGuard.Participant(battle,m.EmpireIndex) ||
                battle.AttackerEmpireIndex==battle.DefenderEmpireIndex ||
                battle.ViewerTurn!=null && battle.ViewerTurn.EmpireIndex!=m.EmpireIndex ||
                view.Military.ActiveBattles.Count(x=>x?.BattleGuid==battle.BattleGuid)!=1)continue;
            bool? flag=battle.AttackerEmpireIndex==actor?battle.AttackerIsWildlife:
                battle.DefenderEmpireIndex==actor?battle.DefenderIsWildlife:null;
            if(flag==false)return false;
            observed|=flag==true;
        }
        return observed;
    }
}
