using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback) ProjectPurchaseEvidence(
        GameActionCommandDto command,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        OwnBuyoutCompletionDto proof,(OrderOutcomeKind Outcome,string Feedback) pending)
    {
        var m=before.Meta;
        bool direct=command.ActionType=="buyout_available_construction";
        string order=direct?"OrderBuyoutAvailableConstructionWithPopulation":"OrderBuyoutConstructionWithPopulationAt";
        if (!BuyoutPaymentGuard.Bound(command,proof) || proof.Project is not {} completed ||
            !BoundNativeChange(command,ticket,order,before,after) ||
            proof.ViewerEmpireIndex!=m.EmpireIndex || proof.Turn!=m.Turn ||
            string.IsNullOrWhiteSpace(m.LoadId) || proof.LoadId!=m.LoadId ||
            string.IsNullOrWhiteSpace(m.GameId) || proof.GameId!=m.GameId)return pending;
        ulong id=proof.SettlementGuid;
        SettlementCompleteState? Own(EmpireCompleteHumanView v) =>
            v.Settlements?.Where(s=>s?.SettlementGuid==id).Take(2).ToArray() is [{Status:"City"} c] &&
            c.ConstructionQueue is {} queue && c.ObservedConstructionQueueLength==queue.Count &&
            (queue.Count==0 || QueueIdentity.For(v,id)!=null) ? c : null;
        if (Own(before) is not {} initial || Own(after) is not {} final ||
            final.ConstructionQueue.Any(q=>q.ConstructionId==proof.ConstructionId))return pending;
        if (direct)
        {
            if (initial.AvailableConstructions?.Where(c=>c?.DefinitionName==proof.DefinitionName).Take(2).ToArray()
                    is not [{IsSharedParticipation:true,IsPositionable:false,Category:"EmpireWideConstructionParticipation"}] ||
                initial.ConstructionQueue.Any(q=>q.ConstructionId==proof.ConstructionId || q.DefinitionName==proof.DefinitionName) ||
                final.ConstructionQueue.Any(q=>q.DefinitionName==proof.DefinitionName))return pending;
        }
        else if(initial.ConstructionQueue.Where(q=>q.QueueIndex==0 || q.ConstructionId==proof.ConstructionId).Take(2).ToArray()
                is not [{QueueIndex:0,Category:"EmpireWideConstructionParticipation",TargetTileIndex:-1} head] ||
            head.ConstructionId!=proof.ConstructionId || head.DefinitionName!=proof.DefinitionName)return pending;
        bool Parent(EmpireWideConstructionDto p)=>p.IsAllocated && p.EmpireIndex==m.EmpireIndex &&
            (p.DefinitionName==completed.DefinitionName || p.ParticipationDefinitionName==proof.DefinitionName);
        bool Pair(EmpireWideConstructionDto p)=>p.VisibleSiteOnly==false &&
            p.DefinitionName==completed.DefinitionName && p.ParticipationDefinitionName==proof.DefinitionName;
        if (before.WondersAndProjects?.EmpireWideConstructions is not {} first ||
            after.WondersAndProjects?.EmpireWideConstructions is not {} last ||
            first.Any(p=>p==null) || last.Any(p=>p==null) ||
            first.Where(Parent).Take(2).ToArray() is not [var project] || !Pair(project) ||
            project.ParticipantsObserved!=true || project.Status!="InConstruction" ||
            // A direct purchase joins inside the native processor. A queued
            // purchase must already have the selected city among the funders.
            project.ParticipatingSettlementGuids is not {} members || members.Contains(id)==direct ||
            members.Contains(0UL) || members.Distinct().Count()!=members.Count)return pending;
        // A completed parent can be released from the native pool. A retained
        // one must still bind both definitions and the original project site.
        var remaining=last.Where(Parent).Take(2).ToArray();
        if (remaining.Length>1 || remaining is [var row] && (!Pair(row) ||
            row.Status!=completed.Status || row.TileIndex!=project.TileIndex))return pending;
        return (OrderOutcomeKind.Applied,
            $"Native project completion confirmed for {completed.DefinitionName} via {proof.DefinitionName} "+
            $"in settlement {id}. Native payment {proof.PopulationInvested} Population.");
    }

    private static bool HasCompleteBuyoutView(EmpireCompleteHumanView? view, ulong cityId,
        out SettlementCompleteState? target, out string queueIssue)
    {
        target = null;
        if (view?.Meta == null || view.UnavailableSections == null) { queueIssue = "unavailable-sections-null"; return false; }
        if (view.UnavailableSections.Count != 0) { queueIssue = "unavailable-sections-nonempty"; return false; }
        if (view.Settlements == null) { queueIssue = "settlements-null"; return false; }
        if (view.Settlements.Any(s => s == null)) { queueIssue = "settlement-row-null"; return false; }
        if (cityId == 0) { queueIssue = "invalid-city-id"; return false; }
        var matches = view.Settlements.Where(s => s.SettlementGuid == cityId).Take(2).ToArray();
        if (matches.Length != 1) { queueIssue = matches.Length == 0 ? "city-missing" : "city-ambiguous"; return false; }
        var city = matches[0];
        if (city.ConstructionQueue == null) { queueIssue = "queue-null"; return false; }
        if (city.ConstructionQueue.Any(q => q == null)) { queueIssue = "queue-row-null"; return false; }
        if (city.ObservedConstructionQueueLength is int obs &&
            (obs < 0 || obs != city.ConstructionQueue.Count))
        {
            queueIssue = $"queue-length-mismatch(observed={obs},actual={city.ConstructionQueue.Count})";
            return false;
        }
        target = city;
        queueIssue = "ok";
        return true;
    }

    private static string FormatUnverifiedBuyoutFeedback(
        GameActionResultDto? ticket, OwnBuyoutCompletionDto? proof, string completionStatus, string queueIntegrity)
    {
        string paymentStatus = proof == null
            ? "Unconfirmed(missing-receipt)"
            : (proof.MoneyPaidExact.HasValue || proof.InfluencePaidExact.HasValue || proof.PopulationInvested.HasValue
                ? "Observed"
                : "NotRecorded");
        if (ticket != null && (IsTimeoutResult(ticket) || !ticket.Succeeded ||
            ticket.OrderResponse != "Valid" || ticket.PostOrderResponse != "Valid"))
            paymentStatus = "Unconfirmed(" + (IsTimeoutResult(ticket) ? "timeout" : "ticket-not-valid") + ")";
        return "Purchase submitted. Completion of this exact purchase is unconfirmed. " +
               $"PaymentReceipt={paymentStatus} | CompletionProof={completionStatus} | QueueIntegrity={queueIntegrity}. " +
               "Inspect the settlement before any further purchase.";
    }

    private static (OrderOutcomeKind Outcome,string Feedback) BuyoutEvidence(GameActionCommandDto command,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var proof=ticket.ObservedBuyout;
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            FormatUnverifiedBuyoutFeedback(ticket, proof, proof == null ? "MissingReceipt" : "Unverified", "NotChecked"));
        if (proof==null)return (pending.Item1,PendingBuyoutReadback(command,ticket,before,after) ?? pending.Item2);
        if (!HasCompleteBuyoutView(before, proof.SettlementGuid, out var initialCity, out string beforeIssue))
            return (OrderOutcomeKind.PendingOrUnverified,
                FormatUnverifiedBuyoutFeedback(ticket, proof, "Unverified", "Before:" + beforeIssue));
        if (!HasCompleteBuyoutView(after, proof.SettlementGuid, out var finalCity, out string afterIssue))
            return (OrderOutcomeKind.PendingOrUnverified,
                FormatUnverifiedBuyoutFeedback(ticket, proof, "Unverified", "After:" + afterIssue));
        pending = (OrderOutcomeKind.PendingOrUnverified,
            FormatUnverifiedBuyoutFeedback(ticket, proof, "Unverified", "Ok"));
        if (proof.Project!=null)return ProjectPurchaseEvidence(command,ticket,before,after,proof,pending);
        var meta=before.Meta;
        if(!BuyoutPaymentGuard.Bound(command,proof) || !ticket.Succeeded || IsTimeoutResult(ticket) || ticket.PostOrderResponse!="Valid" ||
            ticket.OrderResponse!="Valid" || string.IsNullOrWhiteSpace(command.ActionId) ||
            proof.ActionId!=command.ActionId || ticket.ActionId!=command.ActionId || ticket.ActionType!=command.ActionType ||
            proof.ViewerEmpireIndex!=meta.EmpireIndex || proof.Turn!=meta.Turn ||
            string.IsNullOrEmpty(meta.LoadId) || proof.LoadId!=meta.LoadId ||
            string.IsNullOrEmpty(meta.GameId) || proof.GameId!=meta.GameId ||
            !PlayerViewBoundary.SameFrameScope(before,after) || after.Meta.SandboxFrame<=meta.SandboxFrame ||
            proof.ConstructionId==0 || proof.TileIndex<0 ||
            string.IsNullOrWhiteSpace(proof.DefinitionName) || proof.HasBeenBoughtOut!=true ||
            proof.Completed!=true || proof.FailureFlags!="None")return pending;
        var p=command.Parameters;
        string? currency=p.GetValueOrDefault("currency");
        bool population=currency=="Population";
        bool queued=command.ActionType=="buyout_construction";
        string native=queued
            ? (population?"OrderBuyoutConstructionWithPopulationAt":"OrderBuyoutConstructionAt")
            : (population?"OrderBuyoutAvailableConstructionWithPopulation":"OrderBuyoutAvailableConstruction");
        if(currency is not ("Money" or "Influence" or "Population") || proof.HasBeenBuyWith!=currency ||
            proof.OrderCurrencyType!=(population?null:currency) || ticket.OrderType!=native || proof.OrderType!=native ||
            !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || id!=proof.SettlementGuid)return pending;
        if(initialCity==null || finalCity==null || initialCity.Status!=finalCity.Status ||
            finalCity.ConstructionQueue.Any(q=>q.ConstructionId==proof.ConstructionId))return pending;
        if(queued)
        {
            if(!ulong.TryParse(p.GetValueOrDefault("constructionId"),NumberStyles.None,CultureInfo.InvariantCulture,out var key) ||
                key!=proof.ConstructionId || !int.TryParse(p.GetValueOrDefault("constructionIndex"),NumberStyles.None,
                    CultureInfo.InvariantCulture,out int index) || index!=0)return pending;
            var initialQueue=initialCity.ConstructionQueue;
            if(initialQueue.Count==0)return pending;
            var options=initialQueue.Where(q=>q.QueueIndex==index || q.ConstructionId==key).Take(2).ToArray();
            if(options.Length!=1)return pending;
            bool tileMatches = proof.TileIndex.HasValue
                ? options[0].TargetTileIndex == proof.TileIndex.Value
                : options[0].TargetTileIndex < 0;
            if(options[0].QueueIndex!=index || options[0].ConstructionId!=key ||
                options[0].DefinitionName!=proof.DefinitionName || !tileMatches)return pending;
        }
        else
        {
            if(command.ActionType!="buyout_available_construction" ||
                p.GetValueOrDefault("constructibleName")!=proof.DefinitionName ||
                initialCity.ConstructionQueue.Any(q=>q.ConstructionId==proof.ConstructionId) ||
                p.ContainsKey("tileIndex")!=proof.TileIndex.HasValue)return pending;
            if(proof.TileIndex is int site && (!int.TryParse(p["tileIndex"],NumberStyles.None,
                CultureInfo.InvariantCulture,out int tile) || site!=tile || !PurchaseSite(before,id,tile)))return pending;
            if(p.ContainsKey("review"))
            {
                // The outpost tool promises the specific extractor on the chosen site.
                if(OutpostPurchase.Match(before,p,out _)==null || !proof.TileIndex.HasValue ||
                    finalCity.Districts==null || finalCity.Districts.Count(d=>d!=null && d.TileIndex==proof.TileIndex && d.DefinitionName==proof.DefinitionName)!=1)
                    return pending;
            }
            else if(initialCity.AvailableConstructions==null || initialCity.AvailableConstructions.Count(c=>c!=null && c.DefinitionName==proof.DefinitionName &&
                c.IsPositionable==proof.TileIndex.HasValue)!=1)return pending;
        }
        // Payment observations are local to the native processor. A quote
        // or a later turn snapshot can include other effects and cannot replace them.
        var payments=new List<string>();
        if (proof.MoneyPaidExact is decimal money)payments.Add(money.ToString("G29",CultureInfo.InvariantCulture)+" Money");
        if (proof.InfluencePaidExact is decimal influence)payments.Add(influence.ToString("G29",CultureInfo.InvariantCulture)+" Influence");
        if (proof.PopulationInvested is int populationPaid)payments.Add(populationPaid+" Population");
        string paid=payments.Count==0?"":" Native payment "+string.Join(", ",payments)+".";
        var completionPayments=new List<string>();
        if (proof.CompletionMoneyPaidExact is decimal compMoney)
            completionPayments.Add(compMoney.ToString("G29",CultureInfo.InvariantCulture)+" Money");
        if (proof.CompletionPopulationInvestedExact is decimal compPop)
            completionPayments.Add(compPop.ToString("G29",CultureInfo.InvariantCulture)+" Population");
        string compPaid=completionPayments.Count==0?"":" Completion payment "+string.Join(", ",completionPayments)+".";
        return (OrderOutcomeKind.Applied,
            $"Native completion confirmed for {proof.DefinitionName} in settlement {id} using {currency}.{paid}{compPaid}"+
            ObservedExtractor.Detail(command,proof,before,after));
    }
}
