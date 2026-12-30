using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called only after VerifyGrievanceBatch has confirmed every selected ID.
    // A demand's MoneyValue is not a reported payment for renunciation.
    private static string TrespassReceipt(int viewer,GrievanceBatch review,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var a=before.Meta;var b=after.Meta;
        if(review.Action!=GrievanceBatch.Renounce || review.Rows.Count is <2 or >8 || result.PostOrderResponseValue!=1 ||
           result.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(result.FailureCode) ||
           a.BridgeVersion!="0.6.20" || a.BridgeVersion!=b.BridgeVersion || !b.IsAlive || a.Turn<=0 ||
           a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.SeatObservationSequence is not >0 ||
           !(b.SeatObservationSequence>a.SeatObservationSequence) || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.NumberOfMajorEmpires<=Math.Max(viewer,review.Other) ||
           viewer<0 || review.Other<0 || viewer==review.Other ||
           string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId))return "";
        var scope=new List<string>();
        foreach(var v in new[]{before,after}){
            var dip=v.Diplomacy;
            if(v.Meta.IsReady!=false || v.Meta.KnownFameStandings?.Count(s=>s?.EmpireIndex==review.Other)!=1 ||
               dip.Grievances?.Count!=review.Rows.Count || dip.Demands?.Count!=0 ||
               dip.MajorRelations.Where(x=>x?.OtherEmpireIndex==review.Other).Take(2).ToArray() is not [var other] ||
               other.IsAtWar!=false || other.IsFullyKnown!=true || other.OtherIsAlive!=true || other.DiplomaticState!="Peace" ||
               other.GrievanceOpportunities is not {} offers || v==after && offers.Count!=0)return "";
            if(v==before && offers.Count!=review.Rows.Count*2)return "";
            foreach(var old in review.Rows){
                if(dip.Grievances.Where(g=>g?.Index==old.Index).ToArray() is not [var g] ||
                   g.GrievanceType!="Trespassing" || g.IsCurrentlyValid!=true || g.LinkedDemandIndex!=-1 ||
                   g.TurnCreated<0 || g.TurnCreated>a.Turn || g.MaxDuration is not >0 ||
                   g.TargetTerritoryIndex!=-1 || g.TargetEntityGuid.HasValue || g.TargetGainParamName!="" ||
                   g.TargetGainType!="Money" || g.MoneyValueExact is not >0 || g.MoneyValue!=(float)g.MoneyValueExact.Value)return "";
                if(v==before){
                    foreach(string op in new[]{GrievanceBatch.Renounce,GrievanceBatch.Demand}){
                        if(offers.Where(x=>x.GrievanceIndex==old.Index && x.Action==op).ToArray() is not [var offered] ||
                           offered.GrievanceType!="Trespassing" || offered.Category!="Aggression" ||
                           offered.MaxDuration!=g.MaxDuration || offered.TurnObserved!=g.TurnCreated ||
                           !offered.IsAvailable || offered.BatchAvailable!=true || offered.FailureFlags!="None" ||
                           offered.NumberOfUsableGrievances!=review.Rows.Count)return "";
                    }
                    scope.Add(FormattableString.Invariant($"#{g.Index} (T{g.TurnCreated})"));
                }
            }
        }
        string detail=FormattableString.Invariant($" F{a.SandboxFrame} -> F{b.SandboxFrame}: Trespassing {string.Join(", ",scope)}. ")+
            "Each changed from Active to Renounced. No linked demand or remaining action for these IDs.";
        static decimal? Cash(EmpireCompleteHumanView v)=>v.Economy is {FixedPointScale:1000,MoneyStockRaw:>=0 and <int.MaxValue} e &&
            e.MoneyStockExact is {} value && value==e.MoneyStockRaw.Value/1000m && e.MoneyStock==(float)value ? value:null;
        if(Cash(before) is {} oldCash && Cash(after) is {} newCash)
            detail+=FormattableString.Invariant($" Treasury Money {oldCash:G29} -> {newCash:G29} (observed balances including concurrent changes).");
        return detail;
    }
}
