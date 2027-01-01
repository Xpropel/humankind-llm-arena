using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// One instance per model response. Store only value copies of the viewer's
// decision page. The execution page and the Bridge still check every order.
internal sealed partial class SurrenderDecision
{
    private sealed record Identity(string Game,string Load,string Version,int Turn,int Seat,ulong Empire,
        int Players,int Width,int Height,bool Wrap);
    private sealed record Stamp(Identity Scope,int Frame,long Sequence,DateTimeOffset Time)
    {
        internal static Stamp? Read(EmpireCompleteHumanView v)
        {
            if(v?.Meta is not {IsAlive:true,EmpireGuid:>0,EmpireIndex:>=0,Turn:>=0,SandboxFrame:>=0,
                WorldSeed:null,WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} m ||
                m.EmpireIndex>=m.NumberOfMajorEmpires || string.IsNullOrWhiteSpace(m.GameId) ||
                string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc==default ||
                m.CapturedAtUtc.Offset!=TimeSpan.Zero || v.UnavailableSections is not {Count:0})return null;
            return new(new(m.GameId,m.LoadId,m.BridgeVersion,m.Turn,m.EmpireIndex,m.EmpireGuid,
                m.NumberOfMajorEmpires,m.WorldWidth,m.WorldHeight,m.WorldWrap),m.SandboxFrame,
                m.SeatObservationSequence.Value,m.CapturedAtUtc);
        }
        internal bool Covers(Stamp now)=>Scope==now.Scope && Frame<=now.Frame &&
            (Sequence==now.Sequence ? Frame==now.Frame && Time==now.Time : Sequence<now.Sequence && Time<now.Time);
    }

    private sealed record Button(string? Flags,float? Money,decimal? ExactMoney,float? Influence,decimal? ExactInfluence);
    private sealed record War(int Start,int Initiator,int? Since,string? ScoreStatus,string Terms);
    private sealed record Pair(War Identity,Dictionary<string,Button> Enabled);
    private readonly bool current;
    private readonly Stamp? atRequest;
    private readonly Dictionary<int,Pair> pairs=new();
    private readonly HashSet<int> attempted=new();

    private SurrenderDecision(EmpireCompleteHumanView view,int seat,int turn)
    {
        current=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        if(!current || Stamp.Read(view) is not {} stamp || stamp.Scope.Seat!=seat || stamp.Scope.Turn!=turn ||
            view.Diplomacy?.MajorRelations is not {} rows)return;
        atRequest=stamp;
        CaptureReplies(view,stamp);
        CaptureGifts(view,stamp);
        CaptureTradeRoads(view);
        foreach(var r in rows)
            if(r is {IsAtWar:true} && Read(view,r.OtherEmpireIndex) is {} pair)pairs[r.OtherEmpireIndex]=pair;
    }

    internal static SurrenderDecision Capture(EmpireCompleteHumanView view,int seat,int turn)=>new(view,seat,turn);

    // Both the session guard and change alerts fingerprint the same two ordered selections.
    internal static bool HasUnambiguousTerms(SurrenderPropositionDto s) =>
        s.DemandTerms!=null && s.TerritoryTerms!=null && s.IncludedTerritoryIndices!=null &&
        s.TerritoryTerms.All(x=>x!=null && x.TerritoryIndex>=0) &&
        s.DemandTerms.All(x=>x!=null && x.DemandIndex>=0) &&
        s.DemandTerms.Select(x=>x.DemandIndex).Distinct().Count()==s.DemandTerms.Count &&
        s.TerritoryTerms.Select(x=>x.TerritoryIndex).Distinct().Count()==s.TerritoryTerms.Count &&
        s.IncludedTerritoryIndices.Order().SequenceEqual(s.TerritoryTerms.Where(x=>x.Included)
            .Select(x=>x.TerritoryIndex).Order());

    private static Pair? Read(EmpireCompleteHumanView v,int peer)
    {
        int me=v.Meta.EmpireIndex;
        if(peer<0 || peer==me || peer>=v.Meta.NumberOfMajorEmpires ||
            v.Meta.KnownFameStandings?.Count(x=>x?.EmpireIndex==peer)!=1 ||
            v.Diplomacy?.MajorRelations?.Where(r=>r?.OtherEmpireIndex==peer).Take(2).ToArray() is not
                [{IsAtWar:true,OtherIsAlive:true,DiplomaticState:"War",Conflict:{SurrenderSlotsRead:true,RelationState:"War"},
                  AvailableActions:{} actions} rel] ||
            !DiplomaticViewerRules.ConflictVisible(v.Meta,rel) || actions.Any(a=>a==null) || rel.WarStartingTurn<0 ||
            rel.WarStartingTurn>v.Meta.Turn || (rel.WarInitiatorEmpireIndex!=me && rel.WarInitiatorEmpireIndex!=peer) ||
            v.Diplomacy.SurrenderPropositions is not {} all || all.Any(x=>x==null))return null;

        var rows=all.Where(x=>x.WinnerEmpireIndex==peer || x.LoserEmpireIndex==peer).ToArray();
        var slots=new Dictionary<string,string>(StringComparer.Ordinal);
        bool voluntary=rows.Any(x=>x.EditorSlot=="CurrentSurrenderToOtherProposition");
        foreach(var s in rows)
        {
            if(!(s.WinnerEmpireIndex==me && s.LoserEmpireIndex==peer ||
                 s.WinnerEmpireIndex==peer && s.LoserEmpireIndex==me) ||
                !DiplomaticViewerRules.CanReadSurrender(me,s.WinnerEmpireIndex,s.LoserEmpireIndex,s.EmpireToFill,s.Status) ||
                !SurrenderBinding.IsPrivateOffer(s) || all.Count(x=>x.OfferReference==s.OfferReference)!=1 ||
                s.IncludedTermsComplete==null || !HasUnambiguousTerms(s))return null;
            if(s.EditorSlot==null)
            {
                if(s.ReceivesEdits!=null || s.ProposedAtTurn is not >=0 || s.ProposedAtTurn>v.Meta.Turn ||
                    SurrenderBinding.ReplyEmpire(s)==null)return null;
            }
            else
            {
                bool forced=s.WinnerEmpireIndex==me;
                if(s.EditorSlot!=(forced?"ForcedOtherToSurrenderProposition":"CurrentSurrenderToOtherProposition") ||
                    s.EmpireToFill!=me || s.Status!="None" || s.IsForced!=null || s.ProposedAtTurn!=null ||
                    s.ReceivesEdits!=(!forced || !voluntary))return null;
            }
            if(!slots.TryAdd(s.EditorSlot??"sent",SurrenderBinding.Review(s)))return null;
        }
        // Ignore row order, but compare the complete directed slot set including
        // the private offer identity. Never return the reviews to the caller.
        var war=new War(rel.WarStartingTurn,rel.WarInitiatorEmpireIndex,rel.TurnWhenStateBegun,
            rel.WarScoreStatus,string.Join(".",slots.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value)));
        var enabled=new Dictionary<string,Button>(StringComparer.Ordinal);
        foreach(var a in actions)
            if(a is {IsAvailable:true,CanAfford:true,Action:{Length:>0}} && actions.Count(x=>x?.Action==a.Action)==1)
                enabled.Add(a.Action,new(a.FailureFlags,a.MoneyCost,a.MoneyCostExact,a.InfluenceCost,a.InfluenceCostExact));
        return new(war,enabled);
    }

    private static bool Target(string tool,Dictionary<string,string> args,out int peer)
    {
        peer=-1;
        if(tool is not ("surrender_terms" or "diplomacy") ||
            !int.TryParse(args.GetValueOrDefault("empireId")?.Trim(),NumberStyles.Integer,
                CultureInfo.InvariantCulture,out peer) || peer<0)return false;
        // A rejected edit still makes a dependent submission unsafe in this response.
        if(tool=="surrender_terms")return true;
        string? raw=args.GetValueOrDefault("action")?.Trim();
        return string.Equals(raw,"StartToFillSurrenderProposition",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw,"CancelSurrenderProposition",StringComparison.OrdinalIgnoreCase) ||
            DiplomacyActionCanonicalizer.Resolve(raw).Action is
                "AcceptSurrender" or "RefuseSurrender" or "DeclareSurrender" or "ProposeToSurrender";
    }

    // Include failed preflights and uncertain attempts even when the display has
    // not changed. A successful no-order read does not consume a selection.
    internal void Observe(LlmToolCall call,ToolProcessOutcome result)
    {
        ObserveReply(call,result);
        ObserveGift(call,result);
        if(!current || call.Name is not ("surrender_terms" or "diplomacy") ||
            result.Succeeded && result.AuditedActions is {Count:0})return;
        if(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) &&
            Target(call.Name,args,out int peer))attempted.Add(peer);
    }

    internal ToolProcessOutcome? Check(GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        if(cmd.ActionType=="diplomatic_action")return CheckReply(cmd,view);
        if(cmd.ActionType=="configure_gift")return CheckGift(cmd,view);
        if(cmd.ActionType=="trade_resource")return CheckTradeRoad(cmd,view);
        if(cmd.ActionType!="configure_surrender_terms" ||
            !current && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        ToolProcessOutcome Stop()=>new(false,"ERROR [SurrenderReviewChanged] No order sent. "+
            "Review the current surrender terms and controls in view_panel(tab=\"diplomacy\") before a new decision.",
            [],view,"SurrenderReviewChanged");
        if(SurrenderBinding.ParsePlayerInput<SurrenderSelection>(cmd.Parameters) is not {} q || atRequest==null ||
            Stamp.Read(view) is not {} now || !atRequest.Covers(now) || attempted.Contains(q.Other) ||
            !pairs.TryGetValue(q.Other,out var old) || Read(view,q.Other) is not {} fresh ||
            old.Identity!=fresh.Identity || q.Check(view)!=null)return Stop();
        var d=q.Current(view);
        if(d==null ? cmd.Parameters.ContainsKey("review") || q.Submit || q.Edits ||
                (!q.Configuring && q.Op!="allow_ally") :
            cmd.Parameters.GetValueOrDefault("review")!=SurrenderBinding.Review(d))return Stop();
        if(d!=null && q.Configuring && !q.Submit && (!q.Edits || q.TermsMatch(d)))return Stop();
        string? action=q.Op switch
        {
            "accept"=>"AcceptSurrender", "refuse"=>"RefuseSurrender",
            "cancel"=>"CancelSurrenderProposition","allow_ally"=>"AllowToForceOtherToSurrenderToAlly",
            _ when q.Submit=>q.Force?"DeclareSurrender":"ProposeToSurrender",
            _ when d==null=>q.Force?"AllowToForceOtherToSurrender":"StartToFillSurrenderProposition",
            _=>null
        };
        if(action!=null && (!old.Enabled.TryGetValue(action,out var button) ||
            fresh.Enabled.GetValueOrDefault(action)!=button))return Stop();
        return null;
    }
}
