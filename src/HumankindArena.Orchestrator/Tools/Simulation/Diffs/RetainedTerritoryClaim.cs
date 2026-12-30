using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class RetainedTerritoryClaim
{
    // A historical observation of the viewer's own land. Do not infer an expiry,
    // acceptance, future ownership, or the native allocator's validity bit.
    internal static string Notice(int viewer,int peer,GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(viewer<0 || peer<0 || peer==viewer || cmd.ActionType!="diplomatic_action" ||
            cmd.Parameters is not {Count:3} p || p.GetValueOrDefault("action")!="StallForTime" ||
            p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("review") is not {Length:64} review ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || result.ActionId!=cmd.ActionId || result.ActionType!=cmd.ActionType ||
            result.OrderType!="OrderDiplomaticAction" || !result.Succeeded || result.IsTimeout ||
            result.PostOrderResponse!="Valid" || result.PostOrderResponseValue!=1 || result.OrderResponse!="Valid" ||
            !string.IsNullOrEmpty(result.FailureCode) || result.EngineFailureFlags is {Count:>0} ||
            before?.Meta is not {IsAlive:true,IsReady:false} a || after?.Meta is not {IsAlive:true,IsReady:false} b ||
            !PlayerViewBoundary.SameFrameScope(before,after) || a.EmpireIndex!=viewer || b.EmpireIndex!=viewer ||
            a.Turn<=0 || a.Turn!=b.Turn || string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
            a.GameId!=b.GameId || a.LoadId!=b.LoadId || a.BridgeVersion!=b.BridgeVersion ||
            a.SandboxFrame<0 || a.SandboxFrame>=b.SandboxFrame || b.CapturedAtUtc<=a.CapturedAtUtc ||
            a.SeatObservationSequence is not >0 || !(b.SeatObservationSequence>a.SeatObservationSequence))return "";
        DemandDto? published=null;
        foreach(var view in new[]{before,after}){
            if(view.UnavailableSections?.Count!=0 || !DemandIdentity.Current(view.Meta) ||
                view.Diplomacy?.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var rel] ||
                rel.OtherIsAlive!=true || rel.IsFullyKnown!=true || rel.IsAtWar!=false || rel.DiplomaticState!="Peace" ||
                rel.Conflict is not {DemandSourcesRead:true,CrisisStatus:"OnGoing"} ctx ||
                ctx.HasStalled!=(view==after) || view.Diplomacy.Demands is not {} terms ||
                terms.Any(d=>d==null) || terms.Where(d=>d.InitiatorEmpireIndex==peer && d.TargetEmpireIndex==viewer)
                    .Take(2).ToArray() is not [var row] ||
                row is not {Index:>=0,Status:"Valid",GrievanceType:"OppressingTheFaithful",GrievanceCount:1,
                    TargetGainType:"Territory",TargetTerritoryIndex:>=0,TurnCreated:>=0,MoneyValue:null,MoneyValueExact:null,
                    ConversionGain:null,ConversionGainExact:null,IncomingReference:{Length:64}} ||
                !string.IsNullOrEmpty(row.TargetGainParamName) || row.TurnCreated>view.Meta.Turn ||
                !DemandIdentity.Valid(view.Meta,row) || DemandBundle.Review(view.Meta,terms,peer,"StallForTime")!=review ||
                view.Map?.ExploredTerritories?.Where(x=>x?.TerritoryIndex==row.TargetTerritoryIndex).Take(2)
                    .ToArray() is not [var land] || land.OwnerEmpireIndex!=viewer ||
                published!=null && (published.Index!=row.Index || published.TargetTerritoryIndex!=row.TargetTerritoryIndex ||
                    published.IncomingReference!=row.IncomingReference || published.TurnCreated!=row.TurnCreated))return "";
            published=row;
        }
        return FormattableString.Invariant($" Retained claim to territory {published!.TargetTerritoryIndex}. Still shown as yours at F{b.SandboxFrame}. Stalling leaves the demand open.");
    }
}
