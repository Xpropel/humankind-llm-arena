using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// An outgoing proposal sends the whole private draft. A later read cannot prove
// that an earlier edit in this response succeeded, even if the button is enabled.
internal sealed partial class SurrenderDecision
{
    private sealed record GiftTerms(string Review,decimal Money,decimal Influence,ulong[] Assets)
    {
        internal bool Same(GiftTerms other)=>Review==other.Review && Money==other.Money &&
            Influence==other.Influence && Assets.SequenceEqual(other.Assets);
    }
    private sealed record GiftEdit(Stamp At,int Peer,string Id,string Op,GiftTerms? Before);
    private readonly Dictionary<int,(Stamp At,GiftTerms Terms)> gifts=new();
    private readonly HashSet<int> unconfirmedEdits=new();
    private GiftEdit? editing;

    private static MajorDiplomaticRelationDto? GiftPeer(EmpireCompleteHumanView view,int peer)
    {
        var m=view.Meta;
        if(peer<0 || peer==m.EmpireIndex || peer>=m.NumberOfMajorEmpires ||
            m.KnownFameStandings?.Count(x=>x?.EmpireIndex==peer)!=1 ||
            view.Diplomacy?.MajorRelations?.Where(r=>r?.OtherEmpireIndex==peer).Take(2).ToArray() is not
                [{OtherIsAlive:true} row] || row.Conflict is {} c &&
                (c.ViewerEmpireIndex!=m.EmpireIndex || c.PartnerEmpireIndex!=peer))return null;
        return row;
    }

    private static GiftTerms? GiftAt(EmpireCompleteHumanView view,MajorDiplomaticRelationDto row)
    {
        if(row.GiftDraft is not {Money:decimal money,Influence:decimal influence} d ||
            string.IsNullOrWhiteSpace(d.Review) || !GiftOfferRules.CanEdit(view,row))return null;
        return new(d.Review,money,influence,d.Entities.Order().ToArray());
    }

    private void CaptureGifts(EmpireCompleteHumanView view,Stamp stamp)
    {
        foreach(var row in view.Diplomacy.MajorRelations)
            if(row?.GiftDraft!=null && GiftPeer(view,row.OtherEmpireIndex)!=null && GiftAt(view,row) is {} terms)
                gifts[row.OtherEmpireIndex]=(stamp,terms);
    }

    private ToolProcessOutcome? CheckGift(GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        var p=cmd.Parameters;
        if(p?.GetValueOrDefault("op") is not ("open" or "amount" or "entity" or "propose") ||
            !current && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        string op=p["op"];
        ToolProcessOutcome Stop()=>new(false,"ERROR [GiftReviewChanged] No order sent for this call. "+
            "Draft or edit unconfirmed. Review this recipient's draft in view_panel(tab=\"diplomacy\") before proposing.",
            [],view,"GiftReviewChanged");
        if(!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
            atRequest==null || Stamp.Read(view) is not {} now || !atRequest.Covers(now) ||
            GiftPeer(view,peer) is not {} row || string.IsNullOrWhiteSpace(cmd.ActionId))return Stop();
        if(op=="open")
        {
            if(!GiftOfferRules.CanStart(view,row))return Stop();
            editing=new(now,peer,cmd.ActionId,op,null);
            return null;
        }
        if(!gifts.TryGetValue(peer,out var known) || !known.At.Covers(now) ||
            GiftAt(view,row) is not {} live || !known.Terms.Same(live) || p.GetValueOrDefault("review")!=live.Review)
            return Stop();
        if(op=="propose")return unconfirmedEdits.Contains(peer)?Stop():null;
        editing=new(now,peer,cmd.ActionId,op,live);
        return null;
    }

    private void ObserveGift(LlmToolCall call,ToolProcessOutcome result)
    {
        if(!current)return;
        var sent=editing;
        editing=null;
        // Local rejections can have no translated command and no ticket. Identify
        // those edits by the original action and recipient, never by error prose.
        if(call.Name!="diplomacy" || !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
            !int.TryParse(args.GetValueOrDefault("empireId"),NumberStyles.Integer,CultureInfo.InvariantCulture,out int peer) ||
            DiplomacyActionCanonicalizer.Resolve(args.GetValueOrDefault("action")) is not
                {Route:DiplomacyActionCanonicalizer.Route.ConfigureGift,Action:"open" or "amount" or "entity"} request)
        {
            if(sent!=null)unconfirmedEdits.Add(sent.Peer);
            return;
        }
        if(sent==null || sent.Peer!=peer || sent.Id!=call.Id || sent.Op!=request.Action ||
            !result.Succeeded || result.AuditedActions is not [var pair] ||
            pair.Cmd is not {ActionType:"configure_gift",Parameters:{} p} || pair.Cmd.ActionId!=sent.Id ||
            p.GetValueOrDefault("op")!=sent.Op || p.GetValueOrDefault("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            pair.Res is not {ActionType:"configure_gift",Succeeded:true,IsTimeout:false,OrderResponse:"Valid",
                PostOrderResponse:"Valid",PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied} ||
            pair.Res.ActionId!=sent.Id || !string.IsNullOrEmpty(pair.Res.FailureCode) || pair.Res.EngineFailureFlags is {Count:>0} ||
            Stamp.Read(result.UpdatedView) is not {} after || !sent.At.Covers(after) || after.Frame<=sent.At.Frame ||
            GiftPeer(result.UpdatedView,peer) is not {} rel || GiftAt(result.UpdatedView,rel) is not {} next ||
            !ExactGiftEdit(sent,args,p,pair.Res.OrderType,next))
        {
            unconfirmedEdits.Add(peer);
            if(sent!=null)unconfirmedEdits.Add(sent.Peer);
            return;
        }
        // A second successful edit does not erase a previous failure. Only a
        // new model decision can authorize sending that partial draft.
        gifts[peer]=(after,next);
    }

    private static bool ExactGiftEdit(GiftEdit sent,Dictionary<string,string> args,
        Dictionary<string,string> p,string? order,GiftTerms next)
    {
        if(sent.Op=="open")return order=="OrderDiplomaticAction" && sent.Before==null &&
            args.Count==2 && p.Count==2 && next.Money==0 && next.Influence==0 && next.Assets.Length==0;
        if(sent.Before is not {} old || p.GetValueOrDefault("review")!=old.Review ||
            next.Review==old.Review || args.Count!=4 || p.Count!=5)return false;
        if(sent.Op=="amount")
        {
            var currency=p.GetValueOrDefault("currency");
            if(order!="OrderUpdateGiftFimsInfo" || !string.Equals(currency,args.GetValueOrDefault("currency")?.Trim(),
                    StringComparison.OrdinalIgnoreCase) ||
                !decimal.TryParse(args.GetValueOrDefault("amount"),NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out var value) || p.GetValueOrDefault("amount")!=value.ToString(CultureInfo.InvariantCulture) ||
                !next.Assets.SequenceEqual(old.Assets))return false;
            return currency=="Money" && value!=old.Money && next.Money==value && next.Influence==old.Influence ||
                currency=="Influence" && value!=old.Influence && next.Influence==value && next.Money==old.Money;
        }
        if(sent.Op!="entity" || order!="OrderUpdateGiftInfo" || next.Money!=old.Money || next.Influence!=old.Influence ||
            !ulong.TryParse(args.GetValueOrDefault("giftEntityId"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            p.GetValueOrDefault("entityGuid")!=id.ToString(CultureInfo.InvariantCulture) ||
            !bool.TryParse(args.GetValueOrDefault("include"),out var include) || p.GetValueOrDefault("include")!=include.ToString())return false;
        var expected=old.Assets.ToHashSet();
        return (include?expected.Add(id):expected.Remove(id)) && expected.SetEquals(next.Assets);
    }
}
