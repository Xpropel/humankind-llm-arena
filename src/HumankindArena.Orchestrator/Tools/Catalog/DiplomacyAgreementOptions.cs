using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Advice from one seat snapshot only. This does not grant order or wake-up permission.
internal static class DiplomacyAgreementOptions
{
    private static readonly string[] Proposals = ["ProposeInformationAgreement", "ProposeCulturalAgreement",
        "ProposeEconomicalAgreement", "ProposeMilitaryAgreement"];
    private static readonly string[] Replies = ["SignAgreement", "IgnoreAgreement", "CounterAgreement", "InsultAgreement"];

    private static bool Scoped(EmpireCompleteHumanView v, MajorDiplomaticRelationDto r)
    {
        var m = v.Meta;
        int peer = r.OtherEmpireIndex;
        return DiplomaticTargets.Current(v) && m.WorldSeed == null && m.SandboxFrame > 0 && m.Turn > 0 &&
            m.SeatObservationSequence > 0 && m.CapturedAtUtc != default && v.UnavailableSections is {Count:0} &&
            PlayerViewBoundary.LeaderboardScope(m) && DiplomaticTargets.CanSuggest(v,peer) &&
            (r.ViewerAccess == null || DiplomaticViewerRules.ReadViewerAccess(m,r) != null) &&
            (r.Conflict == null || DiplomaticViewerRules.ConflictVisible(m,r));
    }

    private static bool Active(TurnMetaAndVictoryState m, MajorDiplomaticRelationDto r)
    {
        var p = r.PendingAgreementProposition;
        return p?.Category is "Information" or "Cultural" or "Economical" or "Military" &&
            p.TurnProposed >= 0 && p.TurnProposed <= m.Turn &&
            (p.Status == "Countered" || p.Status == "Proposed" && p.InitiatorEmpireIndex != p.SignerEmpireIndex) &&
            DiplomaticViewerRules.IsBilateralProposal(m.EmpireIndex,r.OtherEmpireIndex,p.InitiatorEmpireIndex,p.SignerEmpireIndex);
    }

    private static IEnumerable<string> Options(EmpireCompleteHumanView v, MajorDiplomaticRelationDto r)
    {
        var p = r.PendingAgreementProposition;
        bool incoming = Active(v.Meta,r) && p.SignerEmpireIndex == v.Meta.EmpireIndex;
        if (!incoming && p != null && p.Status is not ("None" or "Refused")) yield break;
        if (r.Conflict?.Agreement is {Status:"Proposed" or "Countered"} c &&
            (!incoming || p == null || p.Category != c.Category || p.Status != c.Status || p.TurnProposed != c.TurnProposed ||
             p.InitiatorEmpireIndex != c.InitiatorEmpireIndex || p.SignerEmpireIndex != c.SignerEmpireIndex)) yield break;
        foreach (string name in incoming ? Replies : Proposals)
        {
            var rows = r.AvailableActions.Where(a => string.Equals(a?.Action?.Trim(),name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (rows.Length != 1 || rows[0].Action != name || rows[0].FailureFlags is not ("None" or "") ||
                !ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(v,r,rows[0])) continue;
            if (rows[0].InfluenceCostExact is not decimal cost || cost < 0 ||
                cost > 0 && !(v.Economy?.InfluenceStockExact >= cost)) continue;
            if (name == "SignAgreement" && p?.Status == "Countered" &&
                !(v.Economy?.MoneyStockExact >= EmbassyBinding.SigningTransfer(v.Meta,r,name))) continue;
            yield return name;
        }
    }

    internal static string Describe(EmpireCompleteHumanView v, ISet<string> names, bool replyOnly)
    {
        string pooled = "Actions are dynamically derived from the native diplomacy state, with cheats excluded. Names are pooled across contacts. Check the action on that contact in the diplomacy overview.";
        if (replyOnly) return pooled + " Only current required replies apply.";
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20))
        {
            pooled = "Names are pooled across contacts. Skip names absent from this menu. Check the action on that contact in the diplomacy overview.";
            if (names.Any(Proposals.Contains))
                pooled += " For a pending agreement, check replies or wait before making another proposal.";
        }
        if (v.Diplomacy?.MajorRelations == null) return pooled;
        var groups = new List<string>();
        foreach (var r in v.Diplomacy.MajorRelations.Where(r => r?.AvailableActions != null && Scoped(v,r)).OrderBy(r => r.OtherEmpireIndex))
        {
            string options = string.Join("/",Options(v,r).Where(names.Contains));
            if (options.Length > 0) groups.Add($"empireId={r.OtherEmpireIndex} {options}");
        }
        string map = string.Join(". ",groups);
        return map.Length is > 0 and <= 480
            ? $"{pooled} T{v.Meta.Turn} F{v.Meta.SandboxFrame} agreement options. {map}. Refresh if an offer changes."
            : pooled;
    }

    // The ordinary menu pools strategic actions across contacts. Rebuild only the
    // current reply pairs, including when the last treaty has already been answered.
    private static void RequiredReplies(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView v,
        IReadOnlyList<MandatoryDecisionItem> pending)
    {
        const string tool="diplomacy";
        if(v?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireGuid:>0,EmpireIndex:>=0} m ||
           m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           v.Diplomacy?.GrievanceViewerEmpireIndex!=m.EmpireIndex || v.Diplomacy.MajorRelations is not {} relations ||
           menu.ActiveToolNames.Count!=menu.OpenAiTools.Count || menu.ActiveToolNames.Count(x=>x==tool)!=1 ||
           menu.ExcludedToolsWithReason.ContainsKey(tool) || !TurnToolCatalog.TryGetSpec(tool,out var spec))return;
        int i=menu.ActiveToolNames.IndexOf(tool);
        if(menu.OpenAiTools[i] is not JsonObject original || original.DeepClone() is not JsonObject copy ||
           copy["type"]?.ToString()!="function" || copy["function"] is not JsonObject fn || fn["name"]?.ToString()!=tool ||
           fn["parameters"] is not JsonObject args || args["type"]?.ToString()!="object" ||
           args["required"] is not JsonArray required || !required.Select(x=>x?.ToString()).SequenceEqual(["empireId","action"]) ||
           args["properties"] is not JsonObject fields || fields.Count!=6 ||
           fields["empireId"] is not JsonObject who || who["type"]?.ToString()!="integer" ||
           fields["action"] is not JsonObject what || what["type"]?.ToString()!="string" ||
           who["enum"] is not JsonArray ids || what["enum"] is not JsonArray names)return;
        string[] editor=["currency","amount","giftEntityId","include"];
        if(editor.Any(k=>fields[k] is not JsonObject))return;

        var duties=pending.Where(x=>x.Category is "DiplomaticProposal" or "DiplomaticGift" or "EnforcedDemand").ToArray();
        if(duties.Any(x=>!x.IsHardEngineLock || x.IsAdvisoryOnly || x.DiplomaticPeer is null or <0))return;
        string[] verbs=["SignTreaty","IgnoreTreaty","CounterTreaty","InsultTreaty",..Replies,
            "AcceptGift","RefuseGift","AcceptDemands","RefuseDemands"];
        var pairs=new SortedDictionary<int,List<string>>();
        foreach(var group in duties.GroupBy(x=>x.DiplomaticPeer!.Value))
        {
            int peer=group.Key;
            if(relations.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var r] ||
               !Scoped(v,r) || r.AvailableActions==null || r.AvailableActions.Any(x=>x==null) ||
               ids.Count(x=>x is JsonValue id && id.TryGetValue<int>(out int value) && value==peer)!=1 ||
               group.Any(x=>x.Category=="DiplomaticProposal" && !Published(x.ReferenceId,r)))return;
            string number=peer.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var options=new List<string>();
            foreach(string verb in verbs)
            {
                var rows=r.AvailableActions.Where(x=>string.Equals(x.Action?.Trim(),verb,StringComparison.OrdinalIgnoreCase))
                    .Take(2).ToArray();
                if(rows.Length==0)continue;
                if(rows is not [var row] || row.Action!=verb)return;
                // A counter signature also needs a reviewable price. This is the same check as the
                // visible reply list, independent of the category and signer gate used for dispatch.
                if(!ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(v,r,row) ||
                   !PlayerReplyScope.Allows(spec,new(){{"empireId",number},{"action",verb}},v))continue;
                if(names.Count(x=>x is JsonValue label && label.TryGetValue<string>(out var s) && s==verb)!=1)return;
                options.Add(verb);
            }
            if(options.Count>0)pairs.Add(peer,options);
        }
        if(pairs.Count==0)
        {
            // The obligation may still exist. Leave its panel, gate and other tools intact.
            menu.ExcludedToolsWithReason[tool]="NoConfirmedDiplomacyReply";
            menu.ActiveToolNames.RemoveAt(i);
            menu.OpenAiTools.RemoveAt(i);
            return;
        }
        fn["description"]=FormattableString.Invariant($"T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}. Required replies only. Send only empireId and action. Recheck if the offer changes.");
        who["enum"]=System.Text.Json.JsonSerializer.SerializeToNode(pairs.Keys.ToArray());
        who["description"]="Use the contact listed for this reply.";
        what["enum"]=System.Text.Json.JsonSerializer.SerializeToNode(verbs.Where(x=>pairs.Values.Any(a=>a.Contains(x))).ToArray());
        what["description"]="Use only these pairs. "+string.Join(". ",pairs.Select(x=>
            FormattableString.Invariant($"E{x.Key} {string.Join("/",x.Value)}")))+".";
        foreach(string key in editor)fields.Remove(key);
        var wire=OpenAiStreamingClient.CompactJsonOptions;
        string prior=System.Text.Json.JsonSerializer.Serialize(original,wire);
        bool Fits()
        {
            string current=System.Text.Json.JsonSerializer.Serialize(copy,wire);
            return current.Length<=prior.Length &&
                System.Text.Encoding.UTF8.GetByteCount(current)<=System.Text.Encoding.UTF8.GetByteCount(prior);
        }
        if(!Fits())
        {
            what["description"]="Names are pooled. Use only a reply shown for this contact in the diplomacy overview.";
            if(!Fits())return;
        }
        menu.OpenAiTools[i]=copy;

        bool Published(string reference,MajorDiplomaticRelationDto r)
        {
            bool Same(DiplomaticPropositionDto? other,string kind,string status,int from,int signer,int turn,
                float? price,decimal? exact)=>signer==m.EmpireIndex && turn>=0 && turn<=m.Turn &&
                (from!=signer || status=="Countered") && status is ("Proposed" or "Countered") &&
                DiplomaticViewerRules.IsBilateralProposal(m.EmpireIndex,r.OtherEmpireIndex,from,signer) &&
                !string.IsNullOrWhiteSpace(kind) && kind!="None" && BalanceReading.Consistent(price,exact) && !(exact<0) &&
                (other==null || other.Category==kind && other.Status==status && other.InitiatorEmpireIndex==from &&
                 other.SignerEmpireIndex==signer && other.TurnProposed==turn && other.TurnRefused==null &&
                 other.Bribe==price && other.BribeExact==exact);
            if(r.PendingTreatyPropositions is [var t] && t!=null &&
               reference==$"{r.OtherEmpireIndex}:Treaty:{t.PropositionStatus}")
                return Same(r.Conflict?.Treaty,t.TreatyType,t.PropositionStatus,t.InitiatorEmpireIndex,t.SignerEmpireIndex,
                    t.TurnProposed,t.Bribe,t.BribeExact);
            return r.PendingAgreementProposition is {TurnRefused:null} a &&
                reference==$"{r.OtherEmpireIndex}:Agreement:{a.Status}" &&
                Same(r.Conflict?.Agreement,a.Category,a.Status,a.InitiatorEmpireIndex,a.SignerEmpireIndex,
                    a.TurnProposed,a.Bribe,a.BribeExact);
        }
    }

    // Only called after PlayerReplyScope has filtered a wake palette. A pending
    // obligation can survive another reply even when its signature is unpriced.
    internal static void SingleReply(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView v,
        IReadOnlyList<MandatoryDecisionItem> pending)
    {
        if(!pending.Any(x=>x.Category is "DiplomaticProposal" or "DiplomaticGift" or "EnforcedDemand"))return;
        if(!TrySingleAgreement(menu,v,pending))RequiredReplies(menu,v,pending);
    }

    private static bool TrySingleAgreement(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView v,
        IReadOnlyList<MandatoryDecisionItem> pending)
    {
        const string tool="diplomacy";
        if (pending is not [{Category:"DiplomaticProposal",DiplomaticPeer:int peer,IsHardEngineLock:true,
                IsAdvisoryOnly:false} item] || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            v.Meta is not {IsAlive:true,EmpireIndex:>=0} m || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.CapturedAtUtc.Offset!=TimeSpan.Zero || v.Diplomacy is not {MajorRelations.Count:>0,PendingGifts.Count:0,Demands.Count:0} dip ||
            dip.MajorRelations.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var r] ||
            !Scoped(v,r) || !Active(m,r) || r.AvailableActions==null || r.AvailableActions.Any(x=>x==null) ||
            r.PendingAgreementProposition is not {TurnProposed:>0,TurnRefused:null} p || p.SignerEmpireIndex!=m.EmpireIndex ||
            item.ReferenceId!=$"{peer}:Agreement:{p.Status}" || r.Conflict?.Agreement is not {} other ||
            p.Category!=other.Category || p.Status!=other.Status || p.TurnProposed!=other.TurnProposed ||
            p.InitiatorEmpireIndex!=other.InitiatorEmpireIndex || p.SignerEmpireIndex!=other.SignerEmpireIndex ||
            p.TurnRefused!=other.TurnRefused || p.Bribe!=other.Bribe || p.BribeExact!=other.BribeExact ||
            p.Bribe.HasValue!=p.BribeExact.HasValue || p.BribeExact<0 || !BalanceReading.Consistent(p.Bribe,p.BribeExact) ||
            p.Status=="Countered" && !EmbassyBinding.SigningTransfer(m,r,"SignAgreement").HasValue ||
            menu.OpenAiTools.Count!=menu.ActiveToolNames.Count || menu.ActiveToolNames.Count(x=>x==tool)!=1 ||
            !TurnToolCatalog.TryGetSpec(tool,out var spec)) return false;

        int i=menu.ActiveToolNames.IndexOf(tool);
        if (menu.OpenAiTools[i] is not JsonObject original || original.DeepClone() is not JsonObject copy ||
            copy["type"]?.ToString()!="function" || copy["function"] is not JsonObject fn || fn["name"]?.ToString()!=tool ||
            fn["parameters"] is not JsonObject args || args["type"]?.ToString()!="object" ||
            args["required"] is not JsonArray required || !required.Select(x=>x?.ToString()).SequenceEqual(["empireId","action"]) ||
            args["properties"] is not JsonObject fields || fields.Count!=6 || fields["empireId"] is not JsonObject who ||
            fields["action"] is not JsonObject what || who["type"]?.ToString()!="integer" || what["type"]?.ToString()!="string" ||
            who["enum"] is not JsonArray ids || what["enum"] is not JsonArray names ||
            ids.Count(id=>id is JsonValue x && x.TryGetValue<int>(out int n) && n==peer)!=1) return false;
        string[] gifts=["currency","amount","giftEntityId","include"];
        if (gifts.Any(k=>fields[k] is not JsonObject)) return false;

        string target=peer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var choices=Options(v,r).ToArray();
        // Do not trim away a possible reply because an optional quote is missing.
        if (choices.Length==0 || !choices.ToHashSet(StringComparer.Ordinal).SetEquals(
            Replies.Where(a=>PlayerReplyScope.Allows(spec,new(){{"empireId",target},{"action",a}},v))) ||
            choices.Any(a=>names.Count(n=>n is JsonValue value && value.TryGetValue<string>(out var label) && label==a)!=1)) return false;

        fn["description"]=$"T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}. Answer the current agreement with E{peer}. "+
            "Send only empireId and action. The game supplies any counter price. Recheck changed terms.";
        who["enum"]=new JsonArray(peer);
        who["description"]="Contact awaiting your agreement reply.";
        what["enum"]=System.Text.Json.JsonSerializer.SerializeToNode(choices);
        what["description"]="Only current required replies apply.";
        foreach(string key in gifts)fields.Remove(key);
        menu.OpenAiTools[i]=copy;
        return true;
    }

    // A menu describes the request snapshot. A read in the same batch may refresh it.
    internal static string TermsSnapshot(EmpireCompleteHumanView v,string pairs,bool replies,bool editor,
        IReadOnlyDictionary<int,List<string>>? options=null)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20)) return pairs;
        var m=v.Meta;
        bool timed=m.EmpireIndex>=0 && m.EmpireIndex<m.NumberOfMajorEmpires && m.Turn>0 && m.SandboxFrame>0 &&
            m.SeatObservationSequence>0 && m.CapturedAtUtc!=default && m.IsAlive && m.WorldSeed==null &&
            !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
            v.Diplomacy?.GrievanceViewerEmpireIndex==m.EmpireIndex && v.UnavailableSections is {Count:0};
        string stamp=timed?$"T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} ":"";
        string note=replies ? " Required replies only." : editor ?
            " A new draft requires submit=false and no edits. Read it before submitting." : "";
        string text=stamp+pairs+". Only these pairs apply. Availability can change during the batch."+note;
        if (!timed || !editor || options==null || m.BridgeVersion!="0.6.20") return text;
        // Use only pairs already admitted by the current palette, including on a wake.
        string limits="",caution="";
        foreach (var (peer,choices) in options.OrderBy(x=>x.Key))
        {
            if (choices.Where(x=>x is "force" or "propose").Take(2).ToArray() is not [var op])continue;
            if(BlockedSubmission(v,peer,op)==null)
            {
                if(op=="propose" && choices.Contains("cancel") && SurrenderBalance.FlaggedVoluntaryDraft(v,peer)!=null)
                    caution+=$" E{peer} propose: selected vassalization flagged. An enabled submit button does not validate the terms.";
                continue;
            }
            limits+=$" E{peer} {op}: draft only (submit=true blocked).";
            if (limits.Length>160) return text;
        }
        return text+limits+(limits.Length+caution.Length<=160?caution:"");
    }

    // Describe the same visible draft after a definite rejection. The term mask
    // does not diagnose the rejected order, even if a later check repeats it.
    internal static string RejectedSurrender(ToolSessionContext ctx,LlmToolCall call,GameActionCommandDto cmd,
        GameActionResultDto result,EmpireCompleteHumanView before,EmpireCompleteHumanView? after)
    {
        bool unknown=result is {ValidationStatus:"Unavailable",ValidationFrame:null,
            EngineFailureFlags:null or {Count:0},ValidationReadings:null or {Count:0}};
        if(ctx.InputClosed || ctx.LastRefreshFailed || call.Name!="surrender_terms" ||
           string.IsNullOrWhiteSpace(call.Id) || cmd.ActionId!=call.Id || result.ActionId!=call.Id ||
           cmd.ActionType!="configure_surrender_terms" || result.ActionType!=cmd.ActionType ||
           result is not {Succeeded:false,IsTimeout:false,OrderResponse:"Invalid",PostOrderResponse:"Invalid",
               PostOrderResponseValue:2,OutcomeKind:OrderOutcomeKind.Failed} ||
           before?.Meta is not {} a || after?.Meta is not {} b || a.EmpireIndex!=ctx.EmpireIndex || a.Turn!=ctx.Turn ||
           !PlayerViewBoundary.SameFrameScope(before,after) || a.EmpireGuid!=b.EmpireGuid ||
           a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || b.SandboxFrame<a.SandboxFrame ||
           !unknown && (result is not {ValidationStatus:"Rechecked",ValidationFrame:int frame,ValidationReadings.Count:>0}
               || frame<a.SandboxFrame || frame>b.SandboxFrame) ||
           a.ObservationSequence is not >0 || b.ObservationSequence is not >0 ||
           b.ObservationSequence<=a.ObservationSequence || b.SeatObservationSequence<=a.SeatObservationSequence ||
           b.CapturedAtUtc<=a.CapturedAtUtc ||
           SurrenderBinding.ParsePlayerInput<SurrenderSelection>(cmd.Parameters) is not {Op:"propose"} q ||
           !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
           args.GetValueOrDefault("op")!="propose" || args.Count!=(q.Submit?3:4) || cmd.Parameters.Count!=args.Count+1 ||
           args.GetValueOrDefault("empireId")!=q.Other.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
           !bool.TryParse(args.GetValueOrDefault("submit"),out bool submit) || submit!=q.Submit ||
           (submit ? result.OrderType!="OrderDiplomaticAction" :
               result.OrderType!="OrderChangeSurrenderSubmissionState" || q.Submission!=false ||
               !bool.TryParse(args.GetValueOrDefault("vassalize"),out bool include) || include))return "";
        var old=SurrenderBalance.FlaggedVoluntaryDraft(before,q.Other);
        var now=SurrenderBalance.FlaggedVoluntaryDraft(after,q.Other);
        bool blocked=old==null && now==null && !submit && RemovalRechecked(result);
        if(blocked)
        {
            old=SurrenderBalance.FlaggedRemovalWithBlockedSubmit(before,q.Other);
            now=SurrenderBalance.FlaggedRemovalWithBlockedSubmit(after,q.Other);
        }
        if(old==null || now==null ||
           SurrenderWar(before,q.Other) is not {} first || SurrenderWar(after,q.Other) is not {} last ||
           first.WarStartingTurn!=last.WarStartingTurn || first.WarInitiatorEmpireIndex!=last.WarInitiatorEmpireIndex ||
           first.TurnWhenStateBegun!=last.TurnWhenStateBegun ||
           !SurrenderDecision.HasUnambiguousTerms(old) || !SurrenderDecision.HasUnambiguousTerms(now) ||
           !SurrenderBinding.SameOffer(old,now) || q.Check(before)!=null || q.Check(after)!=null ||
           cmd.Parameters.GetValueOrDefault("review")!=SurrenderBinding.Review(old) ||
           cmd.Parameters.GetValueOrDefault("review")!=SurrenderBinding.Review(now))return "";
        if(blocked)return $" Removal rejected. No proposal sent. E{q.Other} draft F{b.SandboxFrame}: "+
            "vassalization still selected and flagged. Submit blocked separately. Recheck the draft. Cancel is separate.";
        string step=submit?"Proposal rejected.":"Removal rejected. No proposal sent.";
        if(unknown)step+=" Reason unconfirmed.";
        return $" {step} Draft with E{q.Other} at F{b.SandboxFrame}: vassalization still selected and flagged. "+
            "Recheck before retrying. Cancel is separate.";
    }

    // Match the term mask and the independent negative edit verdict. Neither
    // explains why the edit failed. The proposal control checks a separate order.
    private static bool RemovalRechecked(GameActionResultDto result)
    {
        if(result.ValidationStatus!="Rechecked" || result.ValidationReadings is not
            [{Source:"SurrenderSubmissionDemand.FailureFlags",Accepted:null,Masks:[var mask],
                OwnUnitId:null,ProviderEmpireIndex:null,Conditions:null,CampPrice:null},
             {Source:"DepartmentOfForeignAffairs.ValidateOrderChangeSurrenderSubmissionState",Accepted:false,
                Masks:null or {Count:0},OwnUnitId:null,ProviderEmpireIndex:null,Conditions:null,CampPrice:null}] ||
            mask?.Names is not (["NotAvailable","NotEnoughToFulfillDemands"] or ["NotEnoughToFulfillDemands","NotAvailable"]) ||
            string.IsNullOrWhiteSpace(mask.EnumType) || mask.MaskHex is not {Length:>=3 and <=18} hex ||
            !hex.StartsWith("0x",StringComparison.Ordinal) ||
            !ulong.TryParse(hex.AsSpan(2),System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture,out ulong bits) || System.Numerics.BitOperations.PopCount(bits)!=2 ||
            hex!="0x"+bits.ToString("X",System.Globalization.CultureInfo.InvariantCulture))return false;
        return result.EngineFailureFlags?.SequenceEqual(mask.Names)==true;
    }

    private static MajorDiplomaticRelationDto? SurrenderWar(EmpireCompleteHumanView v,int peer)
    {
        var m=v.Meta;
        if (m.BridgeVersion!="0.6.20" || m.EmpireGuid==0 || m.WorldWidth<=0 || m.WorldHeight<=0 ||
            m.CapturedAtUtc.Offset!=TimeSpan.Zero || m.ObservationSequence is <=0 ||
            v.Diplomacy is not {MajorRelations:{} relations,SurrenderPropositions:{} offers} ||
            relations.Any(x=>x==null) || offers.Any(x=>x==null) ||
            relations.Where(x=>x.OtherEmpireIndex==peer).Take(2).ToArray() is not
                [{IsAtWar:true,DiplomaticState:"War",WarScoreStatus:"Direct",AvailableActions:{} actions,
                  Conflict:{RelationState:"War",EffectiveState:"War",SurrenderSlotsRead:true}} r] ||
            actions.Any(a=>a==null) || !Scoped(v,r) ||
            m.KnownFameStandings.Count(x=>x.IsSelf && x.IsAlive)!=1 ||
            r.WarStartingTurn<0 || r.WarStartingTurn>m.Turn ||
            r.WarInitiatorEmpireIndex!=peer && r.WarInitiatorEmpireIndex!=m.EmpireIndex) return null;
        return r;
    }

    // Opening or editing a draft and submitting it use different native buttons.
    // Missing controls, partial terms and simultaneous slots are inconclusive.
    private static DiplomaticActionOptionDto? BlockedSubmission(EmpireCompleteHumanView v,int peer,string op)
    {
        if (op is not ("propose" or "force") || SurrenderWar(v,peer) is not {} r) return null;
        var q=new SurrenderSelection{Other=peer,Op=op};
        var offers=v.Diplomacy.SurrenderPropositions;
        if (offers.Count(x=>x.WinnerEmpireIndex==peer || x.LoserEmpireIndex==peer)!=1 ||
            q.Current(v) is not {Status:"None",ReceivesEdits:true,IncludedTermsComplete:true,
                IsForced:null,ProposedAtTurn:null} draft ||
            !q.OwnDraft(v.Meta.EmpireIndex,draft) || !SurrenderBinding.IsPrivateOffer(draft) ||
            offers.Count(x=>x.OfferReference==draft.OfferReference)!=1 ||
            !SurrenderDecision.HasUnambiguousTerms(draft) || !SurrenderSelection.Confirmed(v,draft) ||
            q.Check(v)!=null) return null;
        string button=q.Force?"DeclareSurrender":"ProposeToSurrender";
        if (r.AvailableActions.Where(x=>string.Equals(x.Action?.Trim(),button,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [var a] || a.Action!=button || string.IsNullOrWhiteSpace(a.FailureFlags) ||
            a.IsAvailable!=(a.FailureFlags=="None") || a.IsAvailable && a.CanAfford) return null;
        q.Submit=true;
        return q.Check(v)!=null ? a : null;
    }

    // Called solely on the handler's rejection path before the bridge dispatch.
    internal static string RecheckWar(ToolSessionContext ctx, GameActionCommandDto cmd, EmpireCompleteHumanView v,
        string code, string error)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20)) return error;
        const string prefix="ERROR [InvalidTerms]: ";
        if (code=="InvalidTerms" && cmd.ActionType=="configure_surrender_terms" &&
            ctx.EmpireIndex==v.Meta.EmpireIndex && ctx.Turn==v.Meta.Turn && !ctx.InputClosed && !ctx.LastRefreshFailed &&
            error.StartsWith(prefix,StringComparison.Ordinal) && !error.Contains("No order sent.",StringComparison.Ordinal) &&
            SurrenderBinding.ParsePlayerInput<SurrenderSelection>(cmd.Parameters) is {Configuring:true,Edits:false} q)
        {
            string detail=error[prefix.Length..];
            if (!q.Submit && cmd.Parameters.Count==3 && SurrenderWar(v,q.Other)!=null &&
                q.Current(v)==null && detail.StartsWith($"No current surrender control for E{q.Other} on your side.",StringComparison.Ordinal))
                return prefix+"No order sent. "+detail;
            if (q.Submit && BlockedSubmission(v,q.Other,q.Op) is {} button &&
                cmd.Parameters.GetValueOrDefault("review")==SurrenderBinding.Review(q.Current(v)))
            {
                if (button is {FailureFlags:"NotEnoughInfluence",CanAfford:false} &&
                    detail=="Check the current diplomacy panel and choose the correct side and operation.")
                    detail=$"E{q.Other} {q.Op}: submit=true blocked (NotEnoughInfluence). Check view_panel(tab=\"diplomacy\",targetId=\"{q.Other}\").";
                if (button.FailureFlags=="BetterPropositionPossible")
                    detail=detail.Replace("Add demands, eligible territories, or vassalize=true (submit=false) and recheck native availability before submitting.",
                        "Review eligible additions. Use submit=false for one eligible edit.",StringComparison.Ordinal);
                return prefix+"No order sent. "+detail;
            }
        }
        bool opening=code=="InvalidTerms" && cmd.ActionType=="configure_surrender_terms" &&
            SurrenderSelection.Parse(cmd.Parameters) is { Op:"propose", Submit:false, Edits:false };
        bool truce=code=="DiplomacyUnavailable" && cmd.ActionType=="diplomatic_action" &&
            cmd.Parameters.GetValueOrDefault("action")=="ProposeEndWarTreaty";
        if (!opening && !truce) return error;
        if (ctx.EmpireIndex!=v.Meta.EmpireIndex || ctx.Turn!=v.Meta.Turn)
            return $"ERROR [{code}] No order sent. Refresh your current diplomacy panel.";
        if (!error.Contains("WrongForceOtherToSurrenderState",StringComparison.Ordinal)) return error;
        string result=error+" No order sent.";
        return result.Contains("view_panel(",StringComparison.Ordinal) ? result :
            result+" Recheck view_panel(tab=\"diplomacy\"). Wait until this action is available for that contact.";
    }

    // The validator is also used on a fresh view after a failed dispatch.
    // Only the original handler's local rejection can attest that no order was sent.
    internal static string Preflight(ToolSessionContext ctx, GameActionCommandDto cmd, EmpireCompleteHumanView v, string error)
    {
        if (cmd.ActionType != "diplomatic_action" || !Proposals.Contains(cmd.Parameters.GetValueOrDefault("action")) ||
            !DiplomaticTargets.Current(v)) return error;
        if (ctx.EmpireIndex != v.Meta.EmpireIndex || ctx.Turn != v.Meta.Turn)
            return "ERROR [DiplomacyUnavailable] No order sent. Refresh your current diplomacy panel.";
        return error + " No order sent.";
    }

    internal static string? Blocked(EmpireCompleteHumanView v, MajorDiplomaticRelationDto r, string action, string cooldown)
    {
        var m = v.Meta;
        if (!Proposals.Contains(action) || !DiplomaticTargets.Current(v)) return null;
        if (!Scoped(v,r)) return $" Only 1 pending bilateral agreement proposal per empire pair is allowed.{cooldown} Refresh your diplomacy panel before choosing an action.";
        int peer = r.OtherEmpireIndex;
        string note = $" Checked T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}. Refresh `view_panel(tab=\"diplomacy\", targetId=\"{peer}\")` before choosing.";
        if (!Active(m,r)) return note;
        var p = r.PendingAgreementProposition;
        if (p.SignerEmpireIndex != m.EmpireIndex)
            return note + $" **OUTBOUND AGREEMENT PROPOSAL to Empire #{peer}**. Awaiting their answer.{cooldown}";
        string replies = string.Join(" or ",Options(v,r).Select(name => $"`diplomacy(empireId={peer}, action=\"{name}\")`"));
        if (replies.Length == 0) return note + " No reply confirmed available.";
        return note + $" **INCOMING AGREEMENT PROPOSAL from Empire #{peer}**. `{p.Category}` [`{p.Status}`] awaits YOUR response." +
            $" Only 1 pending bilateral agreement proposal per empire pair is allowed.{cooldown} Current options include {replies}.";
    }
}
