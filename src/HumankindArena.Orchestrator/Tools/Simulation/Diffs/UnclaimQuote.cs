using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The release has already been classified. Describe only the observed
    // change to this seat's claim threshold. No inference about cash flows.
    private static string UnclaimQuote(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,string name)
    {
        var a=before.Meta;var b=after.Meta;
        if(cmd.ActionType!="unclaim_wonder" || !BoundNativeChange(cmd,ticket,"OrderUnclaimArtificialWonder",before,after) ||
            !ConsistentNativeResult(ticket) || a.BridgeVersion!="0.6.20" || !IdentifiedObservation(before) ||
            a is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireGuid:>0,SeatObservationSequence:>0} ||
            b is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} || a.EmpireGuid!=b.EmpireGuid ||
            a.EmpireIndex>=a.NumberOfMajorEmpires || b.NumberOfMajorEmpires!=a.NumberOfMajorEmpires ||
            b.SeatObservationSequence<=a.SeatObservationSequence || a.CapturedAtUtc==default ||
            b.CapturedAtUtc<=a.CapturedAtUtc || name.Length>160 || !name.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal) ||
            !name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_') ||
            !Read(before,true,out decimal old,out decimal prior) || !Read(after,false,out decimal now,out decimal stock) ||
            old<=now || prior!=stock || stock>=now)return "";

        return FormattableString.Invariant($"\nObserved T{b.Turn} E{b.EmpireIndex} F{a.SandboxFrame} -> F{b.SandboxFrame} | Claim threshold {old:G29} -> {now:G29} Influence. Influence stock unchanged. ClaimableNow=0 at F{b.SandboxFrame}.");

        bool Read(EmpireCompleteHumanView v,bool claimed,out decimal price,out decimal balance)
        {
            price=balance=default;
            var wp=v.WondersAndProjects;
            if(wp is not {ClaimableWondersTotalCount:0,ClaimInfluenceExact:decimal n,ArtificialWonders:{} cards,
                    EmpireWideConstructions:{} projects} || n<=0m || n>(int.MaxValue-1m)/1000m ||
                n*1000m!=decimal.Truncate(n*1000m) || wp.WonderClaimInfluenceThreshold!=(float)n ||
                cards.Any(c=>c==null || c.CanClaimNow) ||
                cards.Where(c=>name.Equals(c.DefinitionName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                    is not [{IsInConstruction:false,IsBuilt:false,BuiltTileIndex:<0,PlacementSettlementGuid:0} w] ||
                w.DefinitionName!=name || PlayerViewBoundary.HiddenWonderCard(w) ||
                w.WonderInfluenceThreshold!=(float)n || w.IsClaimedByViewer!=claimed ||
                w.ClaimCheckKnown!=true || string.IsNullOrEmpty(w.ClaimFailureFlags) ||
                w.UnclaimAvailabilityKnown!=claimed || w.CanUnclaimNow!=claimed ||
                projects.Any(p=>p==null || name.Equals(p.DefinitionName,StringComparison.OrdinalIgnoreCase)) ||
                v.Economy is not {FixedPointScale:1000,InfluenceStockExact:decimal amount} e ||
                amount<0m || !BalanceReading.Consistent(e.InfluenceStock,amount,e.InfluenceStockRaw,e.FixedPointScale))
                return false;
            if(claimed){
                var flags=w.ClaimFailureFlags.Split([',','|',' '],StringSplitOptions.RemoveEmptyEntries);
                if(flags.Length!=2 || !flags.Contains("ArtificialWonderAlreadyClaimed") ||
                    !flags.Contains("NotEnoughWonderCulturalStock") || w.Status!="Claimed" ||
                    w.ClaimerEmpireIndex!=a.EmpireIndex || w.ClaimedByEmpireIndex!=a.EmpireIndex ||
                    w.CurrentEmpireIndex!=a.EmpireIndex || w.UnclaimFailureFlags!="None")return false;
            }else if(w.Status!="Unclaimed" || w.ClaimerEmpireIndex!=null || w.ClaimedByEmpireIndex!=null ||
                w.CurrentEmpireIndex!=null || !string.IsNullOrEmpty(w.UnclaimFailureFlags) ||
                w.ClaimFailureFlags!="NotEnoughWonderCulturalStock")return false;
            price=n;balance=amount;
            return true;
        }
    }
}
