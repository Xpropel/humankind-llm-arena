using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only before dispatch. The post-rejection refresh also uses ValidateAgainstLiveState.
    internal static string? ValidateDirectSiegePurchase(GameActionCommandDto cmd, EmpireCompleteHumanView v,
        int seat, int turn)
    {
        if (cmd?.ActionType!="buyout_available_construction" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("currency")!="Money" ||
            p.GetValueOrDefault("constructibleName") is not {Length:>0 and <=160} name ||
            !FormationButtonChecks.Identifier(name) ||
            !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || id.ToString(CultureInfo.InvariantCulture)!=p["settlementGuid"] ||
            v?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            seat<0 || m.EmpireIndex!=seat || seat>=m.NumberOfMajorEmpires || turn<1 || m.Turn!=turn ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || v.UnavailableSections is not {Count:0} ||
            v.Settlements==null || v.Settlements.Any(c=>c==null) ||
            v.Settlements.Where(c=>c.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
            city.Status!="City" || city.ActiveSiege is not {} siege || city.AvailableConstructions is not {} menu ||
            menu.Any(r=>r==null) || menu.Where(r=>r.DefinitionName==name).Take(2).ToArray() is not [var item])
            return null;

        // Do not generalize to other flags, channels, sites, shared projects, queue purchases or other units.
        const string pair="SettlementBesieged|ConstructionInsideBattle";
        if (item is not {Category:"Unit",ProviderEmpireIndex:-1,IsSharedParticipation:false,
                IsPositionable:false,IsAvailable:false,CanAffordMoneyBuyout:true,
                BuyoutInputs:{SettlementStatus:"City",Captured:false}} ||
            item.FailureFlags!=pair || item.FullFailureFlags!=pair ||
            CatalogBuyoutRules.EvaluateChannelEligible(item,"Money")!=true ||
            CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(item,"Money") is not
                ["SettlementBesieged","ConstructionInsideBattle"])return null;

        bool Linked(SiegeSummaryDto s) =>
            s is {SiegeGuid:>0,BattleGuid:>0,IsVisibleToViewer:true,NativeBattleIndex:null,ViewerBattleSlot:>=0,
                SiegeDataStale:false,SiegeDataSource:"Merged",ViewerRole:"Defender",SiegeState:"Assault",
                WaitingForBesiegerFirstAction:false} &&
            s.SettlementGuid==id && s.DefenderEmpireIndex==seat && s.BesiegerEmpireIndex>=0 &&
            s.BesiegerEmpireIndex!=seat && s.SiegeGuid==siege.SiegeGuid && s.BattleGuid==siege.BattleGuid &&
            s.BesiegerEmpireIndex==siege.BesiegerEmpireIndex && s.ViewerBattleSlot==siege.ViewerBattleSlot;
        if (!Linked(siege) || siege.ViewerBattleSlot is not int slot ||
            v.Settlements.Any(c=>c!=city && c.ActiveSiege is {} s &&
                (s.SettlementGuid==id || s.SiegeGuid==siege.SiegeGuid || s.BattleGuid==siege.BattleGuid)) ||
            v.Military?.ActiveSieges is not {} sieges || sieges.Any(s=>s==null) ||
            sieges.Where(s=>s.SettlementGuid==id || s.SiegeGuid==siege.SiegeGuid || s.BattleGuid==siege.BattleGuid)
                .Take(2).ToArray() is not [var active] || !Linked(active) ||
            v.Military.ActiveBattles is not {} battles || slot>=battles.Count || battles.Any(b=>b==null) ||
            battles.Count(b=>b.BattleGuid==siege.BattleGuid || b.ViewerBattleSlot==slot)!=1 ||
            battles[slot] is not {BattleType:"Siege",BattleState:"Confirmation",IsFinished:false,
                NativeBattleIndex:null,DefenderConfirmationReady:false,ViewerTurn:{BattleState:"Confirmation",
                    ViewerRole:"Defender",OwnGroupRole:"Defender",OwnContenderVerified:true,CurrentTurn:0,
                    PlayerControlEnabled:true,RequireManualBattles:true,ForceAIControl:false,
                    CanConfirmNow:true,OwnConfirmationReady:false}} battle ||
            battle.BattleGuid!=siege.BattleGuid || battle.ViewerBattleSlot!=slot ||
            battle.AttackerEmpireIndex!=siege.BesiegerEmpireIndex || battle.DefenderEmpireIndex!=seat ||
            battle.ViewerTurn.EmpireIndex!=seat)return null;

        return FormattableString.Invariant($"ERROR [DirectBuyoutSiege] No order sent. F{m.SandboxFrame} cityId={id} {name} reports {pair}. ")+
            "The catalog budget check passed. This unit is unavailable. "+
            FormattableString.Invariant($"Check view_panel(tab=\"cities\", targetId=\"{id}:catalog\"). ")+
            "Do not repeat this purchase until a new view shows the unit available and both flags clear.";
    }
}
