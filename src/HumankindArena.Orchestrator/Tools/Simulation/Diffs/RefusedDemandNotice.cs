using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class RefusedDemandNotice
{
    // This is an optional account of a prior offer. Never alter the disposition,
    // calculate a payment from a button, or use CanAfford as a cash comparison.
    internal static string Quote(int viewer,int peer,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(viewer is <0 or >3 || peer is <0 or >3 || viewer==peer || cmd.ActionType!="diplomatic_action" ||
           cmd.Parameters is not {Count:3} p || p.Keys.Any(k=>k is not ("action" or "otherEmpireIndex" or "review")) ||
           p.GetValueOrDefault("action")!="RefuseDemands" || p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("review") is not {Length:64} review || string.IsNullOrWhiteSpace(cmd.ActionId) ||
           ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType || ticket.OrderType!="OrderDiplomaticAction" ||
           !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
           ticket.PostOrderResponseValue!=1 || ticket.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(ticket.FailureCode) ||
           !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta is not {} a || after.Meta is not {} b ||
           a.EmpireIndex!=viewer || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
           string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
           a.Turn<1 || a.SandboxFrame<0 || b.SandboxFrame<=a.SandboxFrame || a.CapturedAtUtc==default ||
           a.CapturedAtUtc>=b.CapturedAtUtc || a.SeatObservationSequence is not >0 || !(a.SeatObservationSequence<b.SeatObservationSequence) ||
           before.Economy?.MoneyStockExact is not decimal stock || stock<0)return "";
        DemandDto[]? old=null;
        MajorDiplomaticRelationDto? initial=null;
        foreach(var view in new[]{before,after}){
            bool last=ReferenceEquals(view,after);var meta=view.Meta;
            if(meta.BridgeVersion!="0.6.20" || meta.IsReady!=false || !meta.IsAlive || meta.WorldSeed.HasValue ||
               meta.NumberOfMajorEmpires!=4 || meta.KnownFameStandings?.Count(x=>x?.EmpireIndex==peer)!=1 ||
               view.UnavailableSections?.Count!=0 || view.Economy is not {FixedPointScale:1000,MoneyStockRaw:not null} economy ||
               economy.MoneyStockExact!=stock || !BalanceReading.Consistent(economy.MoneyStock,stock,economy.MoneyStockRaw,1000) ||
               view.Diplomacy?.GrievanceViewerEmpireIndex!=viewer ||
               view.Diplomacy.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var rel] ||
               !DiplomaticViewerRules.ConflictVisible(meta,rel) || rel.IsFullyKnown!=true || rel.OtherIsAlive!=true ||
               rel.IsAtWar!=false || rel.DiplomaticState!="Peace" || rel.TurnWhenStateBegun is not >=0 || rel.TurnWhenStateBegun>meta.Turn ||
               rel.TheirWarSupportKnown!=true || rel.MyWarSupport is not float mine || rel.TheirWarSupport is not float theirs ||
               !float.IsFinite(mine) || !float.IsFinite(theirs) || mine is <0 or >100 || theirs is <0 or >100 ||
               mine!=(int)mine || theirs!=(int)theirs || rel.ExternalTrade?.TradeFailureFlags!="OnGoingCrisis" ||
               rel.Conflict is not {EffectiveState:"Peace",DemandSourcesRead:true,MustAnswerEnforcedDemand:false,Treaty:null} c ||
               c.HasStalled!=(!last) || c.CrisisStatus!=(last?"DemandRefused":"OnGoing") ||
               (last?c.LastRefuserEmpireIndex!=viewer:c.LastRefuserEmpireIndex.HasValue) ||
               rel.AvailableActions is not {} actions || actions.Any(x=>x==null) ||
               view.Diplomacy.Demands is not {Count:>=2 and <=16} all || all.Any(x=>x==null))return "";
            if(initial!=null && (initial.MyWarSupport!=mine || initial.TheirWarSupport!=theirs ||
               initial.TurnWhenStateBegun!=rel.TurnWhenStateBegun))return "";
            initial=rel;
            bool Button(string key,bool ready,string status)=>actions.Where(x=>x.Action==key).Take(2).ToArray() is [var button] &&
                button.IsAvailable==ready && (!ready || button.CanAfford) && button.FailureFlags==status;
            string reason=last?"DemandRefused":"None";
            if(!Button("AcceptDemands",!last,reason) || !Button("RefuseDemands",!last,reason) ||
               !Button("StallForTime",false,last?"WrongTreatyStatus":"AlreadyStalling"))return "";
            var locked=actions.Where(x=>x.Action?.StartsWith("Propose",StringComparison.Ordinal)==true &&
                x.FailureFlags?.Split(['|',',',' '],StringSplitOptions.RemoveEmptyEntries).Contains("OtherHasDemand")==true).ToArray();
            if(locked.Length==0 || locked.Any(x=>x.IsAvailable))return "";
            var rows=all.OrderBy(x=>x.Index).ToArray();
            if(rows.Select(x=>x.IncomingReference).Distinct().Count()!=rows.Length ||
               rows.Any(x=>x.InitiatorEmpireIndex!=peer || x.TargetEmpireIndex!=viewer || x.TurnCreated!=meta.Turn ||
                   x.GrievanceType!="UnprovokedAttack" || x.GrievanceCount!=1 || x.Status!="Valid" ||
                   x.TargetGainType!="Money" || !string.IsNullOrEmpty(x.TargetGainParamName) || x.TargetTerritoryIndex!=-1 ||
                   x.ConversionGain!=null || x.ConversionGainExact!=null ||
                   x.MoneyValueExact is not decimal unit || unit<=0 || unit>int.MaxValue || decimal.Truncate(unit)!=unit ||
                   x.MoneyValue!=(float)unit || (decimal)(float)unit!=unit || x.MoneyValueExact!=rows[0].MoneyValueExact ||
                   x.IncomingReference is not {Length:64} reference || !reference.All(char.IsAsciiHexDigitUpper) ||
                   !DemandIdentity.Valid(meta,x)) || DemandBundle.Review(meta,rows,peer,"RefuseDemands")!=review ||
               old!=null && (old.Length!=rows.Length || old.Zip(rows).Any(x=>x.First.Index!=x.Second.Index ||
                   x.First.IncomingReference!=x.Second.IncomingReference || x.First.TargetGainParamName!=x.Second.TargetGainParamName ||
                   x.First.WarScoreCost!=x.Second.WarScoreCost || x.First.WarScoreCostExact!=x.Second.WarScoreCostExact ||
                   x.First.MoneyValueExact!=x.Second.MoneyValueExact)))return "";
            old=rows;
        }
        if(old==null || DemandBundle.Payment(before,peer) is not {IncludesOtherTerms:false,MoneyDueOnAcceptance:decimal due} bill ||
           bill.ViewerEmpireIndex!=viewer || bill.ClaimantEmpireIndex!=peer || bill.MoneyTerms!=old.Length ||
           bill.Grievances!=old.Length || bill.CurrentStock!=stock || bill.AfterMoneyTerms!=stock-due ||
           due!=old.Length*old[0].MoneyValueExact || DemandBundle.Payment(after,peer)!=null)return "";
        return FormattableString.Invariant($" Prior AcceptDemands quote for {old.Length} terms: {due:G29} Money. Treasury {stock:G29} → {stock:G29}. No net debit observed. Individual charges cannot be inferred.");
    }
}
