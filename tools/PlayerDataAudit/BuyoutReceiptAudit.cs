using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

internal static class BuyoutReceiptAudit
{
    public static int RunCli(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --audit-buyout <folder> [--require-payment] [--require-project] [--project-source direct|queued]");
            return 2;
        }
        string folder = Path.GetFullPath(args[2]);
        bool requirePayment = false;
        bool requireProject = false;
        string? projectSource = null;

        for (int i = 3; i < args.Length; i++)
        {
            if (args[i] == "--require-payment") requirePayment = true;
            else if (args[i] == "--require-project") requireProject = true;
            else if (args[i] == "--project-source" && i + 1 < args.Length)
            {
                projectSource = args[++i];
                if (projectSource != "direct" && projectSource != "queued")
                {
                    Console.Error.WriteLine("Invalid --project-source (expected direct or queued).");
                    return 2;
                }
            }
            else
            {
                Console.Error.WriteLine($"Unknown option: {args[i]}");
                return 2;
            }
        }

        try
        {
            var (counts, findings, samplesJson) = Audit(folder);
            var sb = new StringBuilder();
            sb.Append("{\"Counts\":");
            WriteCounter(sb, counts);
            sb.Append(",\"Findings\":");
            WriteCounter(sb, findings);
            sb.Append(",\"Samples\":[");
            sb.Append(string.Join(",", samplesJson));
            sb.Append("]}");
            Console.WriteLine(sb.ToString());

            if (projectSource != null)
            {
                requireProject = true;
                string key = projectSource == "direct" ? "DirectProjectEvents" : "QueuedProjectEvents";
                if (GetCount(counts, key) != 1) return 1;
            }
            if (requireProject && GetCount(counts, "BoundProjectEvents") != 1) return 1;
            int nativePayments = GetCount(counts, "NativePayments");
            int buyoutOrders = GetCount(counts, "BuyoutOrders");
            if (findings.Count > 0 || ((requirePayment || requireProject) && (nativePayments == 0 || nativePayments != buyoutOrders)))
                return 1;
            return 0;
        }
        catch (Exception ex) when (ex is ReceiptAuditError or IOException or UnauthorizedAccessException or FormatException or OverflowException or ArgumentException)
        {
            Console.Error.WriteLine("Unreadable receipt journal: " + ex.GetType().Name);
            return 1;
        }
    }

    private static (Dictionary<string, int> Counts, Dictionary<string, int> Findings, List<string> Samples) Audit(string folder)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var findings = new Dictionary<string, int>(StringComparer.Ordinal);
        var tools = new Dictionary<string, RVal>(StringComparer.Ordinal);
        var observed = new HashSet<string>(StringComparer.Ordinal);
        var samples = new List<string>();

        foreach (var item in ReceiptJson.ReadJournalLines(Path.Combine(folder, "tool_calls.jsonl"), allowBom: true))
        {
            ReceiptJson.Need(item.IsObj, "unexpected_row");
            string? rid = item.GetStr("ReceiptId");
            if (string.IsNullOrEmpty(rid)) continue;
            if (tools.ContainsKey(rid)) Inc(findings, "DuplicateTool");
            tools[rid] = item;
        }

        foreach (var entry in ReceiptJson.ReadJournalLines(Path.Combine(folder, "action_audit.jsonl"), allowBom: true))
        {
            ReceiptJson.Need(entry.IsObj, "unexpected_row");
            string? at = entry.GetStr("ActionType");
            if (at != "buyout_construction" && at != "buyout_available_construction") continue;
            string? rid = entry.GetStr("ReceiptId");
            if (rid != null && observed.Contains(rid))
            {
                Inc(findings, "RepeatedBuyoutReceipt");
                continue;
            }
            if (rid != null) observed.Add(rid);
            RVal? matchedTool = rid != null && tools.TryGetValue(rid, out RVal? tv) ? tv : null;
            string? sample = Inspect(entry, matchedTool, counts, findings);
            if (sample != null) samples.Add(sample);
        }

        foreach (var kv in tools)
        {
            RVal? orderRows = kv.Value.Get("OrderRows");
            bool truthyRows = orderRows != null && ((orderRows.IsInt && orderRows.IntVal != 0) || (orderRows.IsBool && orderRows.BoolVal));
            if (kv.Value.GetStr("ToolName") == "city_buyout" && truthyRows && !observed.Contains(kv.Key))
                Inc(findings, "MissingPurchaseOrder");
        }
        return (counts, findings, samples);
    }

    private static string? Inspect(RVal action, RVal? tool, Dictionary<string, int> counts, Dictionary<string, int> issues)
    {
        Inc(counts, "BuyoutOrders");
        if (tool == null || tool.Get("OrderRows") is not { IsInt: true } orVal || orVal.IntVal != 1 ||
            !NonBlankStr(action, "ReceiptId") || !NonBlankStr(action, "ToolCallId") || !NonBlankStr(action, "ActionId") ||
            !NonNegInt(tool, "Turn") || !NonNegInt(tool, "Round") || !NonNegInt(tool, "EmpireIndex") ||
            !NonNegInt(action, "Turn") || !NonNegInt(action, "Round") || !NonNegInt(action, "EmpireIndex") ||
            !ReceiptJson.Equal(tool.Get("ReceiptId"), action.Get("ReceiptId")) ||
            !ReceiptJson.Equal(tool.Get("ToolCallId"), action.Get("ToolCallId")) ||
            !ReceiptJson.Equal(tool.Get("Turn"), action.Get("Turn")) ||
            !ReceiptJson.Equal(tool.Get("Round"), action.Get("Round")) ||
            !ReceiptJson.Equal(tool.Get("EmpireIndex"), action.Get("EmpireIndex")))
        {
            Inc(issues, "UnboundTool");
            return null;
        }
        if (action.GetStr("Outcome") != "Applied")
        {
            Inc(counts, "UnconfirmedOrders");
            return null;
        }
        Inc(counts, "Applied");

        RVal p = action.Get("Parameters") is { IsObj: true } pObj ? pObj : RVal.FromObj(new());
        RVal receipt = action.Get("ObservedBuyout") is { IsObj: true } rObj ? rObj : RVal.FromObj(new());
        RVal record = tool.Get("Observation") is { IsObj: true } oObj ? oObj : RVal.FromObj(new());
        string actionId = action.GetStr("ActionId")!;
        RVal? a = Selected(record.Get("Input"), actionId);
        RVal? b = Selected(record.Get("Returned"), actionId);
        BigInteger seat = action.Get("EmpireIndex")!.IntVal;
        BigInteger turn = action.Get("Turn")!.IntVal;
        bool direct = action.GetStr("ActionType") == "buyout_available_construction";
        string? mode = p.GetStr("currency");
        string order = !direct
            ? (mode == "Population" ? "OrderBuyoutConstructionWithPopulationAt" : "OrderBuyoutConstructionAt")
            : (mode == "Population" ? "OrderBuyoutAvailableConstructionWithPopulation" : "OrderBuyoutAvailableConstruction");

        RVal? project = receipt.Get("Project");
        bool hasProject = project != null && !project.IsNull;
        if (hasProject)
        {
            RVal earlier = a?.Get("Project") is { IsObj: true } eo ? eo : RVal.FromObj(new());
            RVal later = b?.Get("Project") is { IsObj: true } lo ? lo : RVal.FromObj(new());
            bool bHasProjectKey = b != null && b.Has("Project");
            RVal? bProj = b?.Get("Project");
            bool bProjOk = bProj == null || bProj.IsNull ||
                           (bProj.IsObj &&
                            bProj.Get("EmpireIndex") is { IsInt: true } lEmp && lEmp.IntVal == seat &&
                            ReceiptJson.Equal(later.Get("DefinitionName"), project!.Get("DefinitionName")) &&
                            ReceiptJson.Equal(later.Get("ParticipationDefinitionName"), receipt.Get("DefinitionName")) &&
                            ReceiptJson.Equal(later.Get("TileIndex"), earlier.Get("TileIndex")) &&
                            later.GetStr("Status") == "Finished");

            bool receiptNulls = new[] { "Completed", "HasBeenBoughtOut", "FailureFlags", "HasBeenBuyWith", "TileIndex" }
                .All(k => IsMissingOrNull(receipt, k));
            decimal? projPopPaid = project!.Get("PopulationBoughtOutPaidExact")?.AsExactDecimal();
            RVal? recPopInv = receipt.Get("PopulationInvested");
            bool bQueueOk = b?.Get("Queue") is { IsArr: true } bq &&
                            bq.ArrVal.All(q => !ReceiptJson.Equal(q.Get("ConstructionId"), receipt.Get("ConstructionId")));

            if (!project.IsObj || mode != "Population" || a == null || b == null ||
                !ProjectQueue(a) || !ProjectQueue(b) || !SelectedParticipation(a, b, receipt, direct, p) ||
                earlier.Get("EmpireIndex") is not { IsInt: true } eEmp || eEmp.IntVal != seat ||
                receipt.Get("ViewerEmpireIndex") is not { IsInt: true } || receipt.Get("Turn") is not { IsInt: true } ||
                a.Get("SettlementGuid") is not { IsInt: true } || b.Get("SettlementGuid") is not { IsInt: true } ||
                record.Get("EmpireIndex") is not { IsInt: true } || record.Get("Turn") is not { IsInt: true } ||
                !bHasProjectKey || !bProjOk || !receiptNulls ||
                project.GetStr("Status") != "Finished" || project.GetStr("BuyOutType") != mode || project.GetStr("FailureFlags") != "None" ||
                recPopInv is not { IsInt: true } || !projPopPaid.HasValue || (BigInteger)projPopPaid.Value != recPopInv.IntVal || projPopPaid.Value != Math.Truncate(projPopPaid.Value) ||
                !NonBlankStr(project, "DefinitionName") ||
                ReceiptJson.Equal(project.Get("DefinitionName"), receipt.Get("DefinitionName")) ||
                !ReceiptJson.Equal(earlier.Get("DefinitionName"), project.Get("DefinitionName")) ||
                !ReceiptJson.Equal(earlier.Get("ParticipationDefinitionName"), receipt.Get("DefinitionName")) ||
                earlier.GetBool("ParticipantsObserved") != true ||
                earlier.GetBool("SelectedCityFunding") != (!direct) ||
                earlier.GetStr("Status") != "InConstruction" || !bQueueOk)
            {
                Inc(issues, "WrongProjectCompletion");
                return null;
            }
        }

        string? toolName = tool.GetStr("ToolName");
        bool toolNameOk = direct ? (toolName == "city_buyout" || toolName == "develop_deposit") : toolName == "city_buyout";
        bool actionIdsOk = record.Get("ActionIds") is { IsArr: true } aids && aids.ArrVal.Count == 1 && aids.ArrVal[0].IsStr && aids.ArrVal[0].StrVal == actionId;
        bool framesOk = record.Get("InputFrame") is { IsInt: true } inf && record.Get("ReturnedFrame") is { IsInt: true } outf &&
                        inf.IntVal >= 0 && inf.IntVal < outf.IntVal;
        bool modeOk = mode == "Money" || mode == "Influence" || mode == "Population";
        bool nonProjectOk = hasProject || (receipt.GetBool("Completed") == true && receipt.GetBool("HasBeenBoughtOut") == true &&
                                           receipt.GetStr("FailureFlags") == "None" && receipt.GetStr("HasBeenBuyWith") == mode);
        bool orderCurrOk = mode == "Population" ? IsMissingOrNull(receipt, "OrderCurrencyType") : receipt.GetStr("OrderCurrencyType") == mode;

        if (a == null || b == null || !NonBlankStr(record, "GameId") || !NonBlankStr(record, "LoadId") ||
            tool.GetBool("Succeeded") != true || tool.GetBool("PendingVerification") != false ||
            tool.Get("VerifiedActions") is not { IsInt: true } va || va.IntVal != 1 ||
            !toolNameOk || !actionIdsOk ||
            record.Get("EmpireIndex") is not { IsInt: true } recSeat || recSeat.IntVal != seat ||
            record.Get("Turn") is not { IsInt: true } recTurn || recTurn.IntVal != turn ||
            !framesOk ||
            !ReceiptJson.Equal(receipt.Get("GameId"), record.Get("GameId")) ||
            !ReceiptJson.Equal(receipt.Get("LoadId"), record.Get("LoadId")) ||
            receipt.Get("ViewerEmpireIndex") is not { IsInt: true } rvSeat || rvSeat.IntVal != seat ||
            receipt.Get("Turn") is not { IsInt: true } rvTurn || rvTurn.IntVal != turn ||
            receipt.GetStr("ActionId") != actionId || receipt.GetStr("OrderType") != order ||
            action.GetStr("OrderType") != order || action.GetBool("Succeeded") != true ||
            action.GetBool("IsTimeout") != false || action.GetStr("PostOrderResponse") != "Valid" ||
            action.GetStr("OrderResponse") != "Valid" || !modeOk || !nonProjectOk || !orderCurrOk ||
            !ReceiptJson.IsPositiveUInt64(receipt.Get("ConstructionId")) || !NonBlankStr(receipt, "DefinitionName") ||
            !ReceiptJson.IsPositiveUInt64(receipt.Get("SettlementGuid")) ||
            receipt.Get("SettlementGuid")!.IntVal.ToString(CultureInfo.InvariantCulture) != p.GetStr("settlementGuid") ||
            !ReceiptJson.Equal(a.Get("SettlementGuid"), receipt.Get("SettlementGuid")) ||
            !ReceiptJson.Equal(b.Get("SettlementGuid"), receipt.Get("SettlementGuid")))
        {
            Inc(issues, "UnboundCompletion");
            return null;
        }

        RVal quote;
        if (direct)
        {
            RVal? dep = a.Get("Deposit");
            RVal? cat = a.Get("Catalog");
            quote = (dep != null && !dep.IsNull) ? dep : (cat != null && !cat.IsNull) ? cat : RVal.FromObj(new());
            string? loc = receipt.Get("TileIndex") is { IsNull: false } ti ? (ti.IsInt ? ti.IntVal.ToString(CultureInfo.InvariantCulture) : ti.StrVal) : null;
            string? qDef = quote.GetStr("DefinitionName");
            if (string.IsNullOrEmpty(qDef)) qDef = quote.GetStr("ExtractorDefinitionName");
            if (p.GetStr("constructibleName") != receipt.GetStr("DefinitionName") || p.GetStr("tileIndex") != loc ||
                (quote.IsObj && quote.ObjVal.Count > 0 && qDef != receipt.GetStr("DefinitionName")))
            {
                Inc(issues, "WrongCatalogSelection");
                return null;
            }
        }
        else
        {
            RVal? qArr = a.Get("Queue");
            BigInteger expectedTile = receipt.Get("TileIndex") is { IsNull: false, IsInt: true } ti ? ti.IntVal : BigInteger.MinusOne;
            if (qArr is not { IsArr: true } || qArr.ArrVal.Count == 0 ||
                p.GetStr("constructionIndex") != "0" ||
                qArr.ArrVal[0].Get("QueueIndex") is not { IsInt: true } qi || qi.IntVal != 0 ||
                !ReceiptJson.Equal(qArr.ArrVal[0].Get("ConstructionId"), receipt.Get("ConstructionId")) ||
                receipt.Get("ConstructionId")!.IntVal.ToString(CultureInfo.InvariantCulture) != p.GetStr("constructionId") ||
                !ReceiptJson.Equal(qArr.ArrVal[0].Get("DefinitionName"), receipt.Get("DefinitionName")) ||
                qArr.ArrVal[0].Get("TargetTileIndex") is not { IsInt: true } tti || tti.IntVal != expectedTile)
            {
                Inc(issues, "WrongQueueSelection");
                return null;
            }
            quote = qArr.ArrVal[0];
        }

        Inc(counts, "BoundCompletions");
        var paid = new Dictionary<string, RVal?>(StringComparer.Ordinal)
        {
            ["Money"] = receipt.Get("MoneyPaidExact"),
            ["Influence"] = receipt.Get("InfluencePaidExact"),
            ["Population"] = receipt.Get("PopulationInvested"),
        };
        var present = paid.Where(kv => kv.Value != null && !kv.Value.IsNull).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        var expectedKeys = (direct && mode != "Population")
            ? new HashSet<string>(StringComparer.Ordinal) { "Money", "Influence" }
            : new HashSet<string>(StringComparer.Ordinal) { mode! };

        if (present.Count == 0)
        {
            Inc(counts, "UnobservedPayment");
        }
        else if (!present.SetEquals(expectedKeys) ||
                 present.Any(k => paid[k]?.AsExactDecimal() is not decimal dv || dv < 0m) ||
                 (mode == "Population" && (paid["Population"] is not { IsInt: true } popVal || popVal.IntVal >= 2147483647)))
        {
            Inc(issues, "InconsistentPayment");
            return null;
        }
        else
        {
            Inc(counts, "NativePayments");
        }

        if (hasProject)
        {
            Inc(counts, "BoundProjectEvents");
            Inc(counts, direct ? "DirectProjectEvents" : "QueuedProjectEvents");
        }

        decimal? shown = quote.Get(mode!)?.AsExactDecimal();
        decimal? modePaid = paid[mode!]?.AsExactDecimal();
        if (shown.HasValue && present.Count > 0)
        {
            Inc(counts, "ComparableQuotes");
            if (modePaid.HasValue && shown.Value != modePaid.Value) Inc(counts, "QuoteDiffersFromPayment");
        }

        decimal? first = mode == "Population" ? a.Get("PopulationExact")?.AsExactDecimal() : a.Get("Balances")?.Get(mode + "StockExact")?.AsExactDecimal();
        decimal? last = mode == "Population" ? b.Get("PopulationExact")?.AsExactDecimal() : b.Get("Balances")?.Get(mode + "StockExact")?.AsExactDecimal();
        decimal? net = first.HasValue && last.HasValue ? first.Value - last.Value : null;
        if (net.HasValue && present.Count > 0)
        {
            Inc(counts, "ComparableBalances");
            if (modePaid.HasValue && net.Value != modePaid.Value) Inc(counts, "NetChangeDiffersFromPayment");
        }

        var sb = new StringBuilder();
        sb.Append("{\"Turn\":").Append(turn).Append(",\"Seat\":").Append(seat)
          .Append(",\"Before\":").Append(record.Get("InputFrame")!.IntVal)
          .Append(",\"After\":").Append(record.Get("ReturnedFrame")!.IntVal)
          .Append(",\"Direct\":").Append(direct ? "true" : "false")
          .Append(",\"Currency\":"); ReceiptJson.AppendQuoted(sb, mode!);
        sb.Append(",\"Quote\":"); AppendOptDec(sb, shown);
        sb.Append(",\"NetSpent\":"); AppendOptDec(sb, net);
        sb.Append(",\"Payments\":{");
        bool firstPay = true;
        foreach (string k in new[] { "Money", "Influence", "Population" })
        {
            if (!present.Contains(k)) continue;
            if (!firstPay) sb.Append(',');
            firstPay = false;
            ReceiptJson.AppendQuoted(sb, k);
            sb.Append(':');
            ReceiptJson.AppendQuoted(sb, ReceiptJson.DisplayDec(paid[k]!.AsExactDecimal()!.Value));
        }
        sb.Append("}}");
        return sb.ToString();
    }

    private static bool ProjectQueue(RVal view)
    {
        if (view.GetStr("Status") != "City" || view.Get("ObservedConstructionQueueLength") is not { IsInt: true } sz ||
            view.Get("Queue") is not { IsArr: true } qArr || qArr.ArrVal.Count != sz.IntVal)
            return false;
        var ids = new HashSet<BigInteger>();
        for (int i = 0; i < qArr.ArrVal.Count; i++)
        {
            RVal q = qArr.ArrVal[i];
            if (!q.IsObj || q.Get("QueueIndex") is not { IsInt: true } qi || qi.IntVal != i ||
                !ReceiptJson.IsPositiveUInt64(q.Get("ConstructionId")) ||
                q.Get("TargetTileIndex") is not { IsInt: true } tti || tti.IntVal < -1 || tti.IntVal >= 2147483647 ||
                !NonBlankStr(q, "DefinitionName"))
                return false;
            ids.Add(q.Get("ConstructionId")!.IntVal);
        }
        return ids.Count == sz.IntVal;
    }

    private static bool SelectedParticipation(RVal a, RVal b, RVal receipt, bool direct, RVal p)
    {
        if (!direct)
        {
            var expected = new HashSet<string>(StringComparer.Ordinal) { "currency", "constructionIndex", "constructionId", "settlementGuid" };
            return p.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expected) &&
                   a.Get("Queue") is { IsArr: true } aq && aq.ArrVal.Count > 0 &&
                   aq.ArrVal[0].GetStr("Category") == "EmpireWideConstructionParticipation";
        }
        var expectedDirect = new HashSet<string>(StringComparer.Ordinal) { "currency", "constructibleName", "settlementGuid" };
        RVal? card = a.Get("Catalog");
        return p.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedDirect) &&
               card is { IsObj: true } &&
               ReceiptJson.Equal(card.Get("DefinitionName"), receipt.Get("DefinitionName")) &&
               card.GetStr("Category") == "EmpireWideConstructionParticipation" &&
               card.GetBool("IsSharedParticipation") == true &&
               card.GetBool("IsPositionable") == false &&
               IsMissingOrNull(a, "Deposit") && IsMissingOrNull(b, "Deposit") &&
               NoMatchingQueue(a.Get("Queue"), receipt) && NoMatchingQueue(b.Get("Queue"), receipt);
    }

    private static bool NoMatchingQueue(RVal? qArr, RVal receipt) =>
        qArr is { IsArr: true } && qArr.ArrVal.All(q =>
            !ReceiptJson.Equal(q.Get("ConstructionId"), receipt.Get("ConstructionId")) &&
            !ReceiptJson.Equal(q.Get("DefinitionName"), receipt.Get("DefinitionName")));

    private static RVal? Selected(RVal? view, string actionId)
    {
        if (view is not { IsObj: true } || view.Get("UnavailableSections") is not { IsArr: true } ua || ua.ArrVal.Count != 0)
            return null;
        var matches = (view.Get("Selections") is { IsArr: true } sa ? sa.ArrVal : new List<RVal>())
            .Where(r => r.IsObj && r.GetStr("ActionId") == actionId).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static bool NonBlankStr(RVal obj, string key) => !string.IsNullOrWhiteSpace(obj.GetStr(key));
    private static bool NonNegInt(RVal obj, string key) => obj.Get(key) is { IsInt: true } iv && iv.IntVal >= 0;
    private static bool IsMissingOrNull(RVal obj, string key) => obj.Get(key) is null || obj.Get(key)!.IsNull;
    private static int GetCount(Dictionary<string, int> d, string k) => d.TryGetValue(k, out int v) ? v : 0;
    private static void Inc(Dictionary<string, int> d, string k) => d[k] = GetCount(d, k) + 1;

    private static void AppendOptDec(StringBuilder sb, decimal? v)
    {
        if (!v.HasValue) sb.Append("null");
        else ReceiptJson.AppendQuoted(sb, ReceiptJson.DisplayDec(v.Value));
    }

    private static void WriteCounter(StringBuilder sb, Dictionary<string, int> d)
    {
        sb.Append('{');
        bool first = true;
        foreach (var kv in d)
        {
            if (!first) sb.Append(',');
            first = false;
            ReceiptJson.AppendQuoted(sb, kv.Key);
            sb.Append(':').Append(kv.Value);
        }
        sb.Append('}');
    }
}
