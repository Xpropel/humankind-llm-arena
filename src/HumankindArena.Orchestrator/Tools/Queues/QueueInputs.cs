using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    internal sealed class QueueInputException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
        // Only top-level planning uses this context. Execution identifies the
        // original batch member separately, even when checking one row again.
        internal string Selection {get;set;} = "";
        internal string MenuRecheck {get;init;} = "";
    }

    internal sealed record QueuePlan(bool Research, ulong City, string Operation, List<GameActionCommandDto> Orders);

    private static QueueInputException BadInput(string message) => new("InvalidArguments", message);

    private static int Number(string? raw, string key)
    {
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            throw BadInput($"Supply a non-negative integer for {key}.");
        return n;
    }

    private static string Definition(string? raw, string field)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw != raw.Trim() || raw.Any(char.IsControl) ||
            raw.IndexOfAny(['{', '}', '[', ']', '"', ',']) >= 0)
            throw BadInput($"Pass one exact DefinitionName in {field}. For a city batch use items=[{{\"item\":\"DefinitionName\"}}].");
        if (raw.Contains('<') || raw.Contains('>'))
            throw BadInput($"Remove XML/angle-bracket markup from {field} ({raw}). Use the exact DefinitionName.");
        return raw;
    }

    private static void Only(Dictionary<string,string> args, params string[] keys)
    {
        foreach (var key in args.Keys)
            if (!keys.Contains(key, StringComparer.Ordinal)) throw BadInput($"Unexpected field {key} for this operation.");
    }

    internal static QueuePlan MakeQueuePlan(EmpireCompleteHumanView v, string callId,
        Dictionary<string,string> args, bool research)
    {
        string op = args.GetValueOrDefault("op") ?? "";
        if (op is "replace" or "reorder" || args.ContainsKey("order"))
            throw BadInput("Full replacement and order lists are unsupported. Use one move with from and to, or remove one selected index and review the queue.");
        if (op == "add" && args.ContainsKey("index"))
            throw new QueueInputException("InvalidQueueIndex", "Use add to append, top to prepend, or move an existing row with from and to.");
        if (op is not ("add" or "top" or "move" or "remove") && (research || op is not ("shared" or "start_shared" or "leave_shared")))
            throw BadInput("Choose an explicit op. Use add with tech or techs for research, or with item or items=[{\"item\":\"DefinitionName\"}] for a city.");
        if (op is "add" or "top")
        {
            if (research && (args.ContainsKey("item") || args.ContainsKey("items")))
                throw BadInput(op=="top"
                    ? "research_queue top needs one tech. Remove item and items. No order sent."
                    : "research_queue add needs tech or techs (ordered list of exact technology IDs). Remove item and items. No order sent.");
            if (!research && (args.ContainsKey("tech") || args.ContainsKey("techs")))
                throw BadInput(op=="top"
                    ? "city_queue top needs cityId and one item. Remove tech and techs. No order sent."
                    : "city_queue add needs cityId and either item or items (ordered objects with item and optional x,y). Remove tech and techs. No order sent.");
        }
        ulong id = 0;
        SettlementCompleteState? city = null;
        if (!research)
        {
            if (!ulong.TryParse(args.GetValueOrDefault("cityId"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out id) || id == 0 ||
                v.Settlements.Count(x => x.SettlementGuid == id) != 1)
                throw new QueueInputException("InvalidCityId", "Supply the exact cityId of one of your current settlements.");
            city = v.Settlements.Single(s => s.SettlementGuid == id);
            if (city.Status != "City" && (v.EraAndCulture.CurrentEraIndex > 0 || !city.IsAbleToProduce))
            {
                string alternative=DepositRecovery.FromQueue(v,city,args);
                throw new QueueInputException("OutpostCannotRunCityQueue",alternative.Length==0
                    ? $"Settlement {id} has no producing city queue."
                    : $"Settlement {id}. No order sent."+alternative);
            }
            if (city.Status == "City" && !city.IsAbleToProduce && HumankindArena.CliHost.OccupationReading.Captured(city) && op is "add" or "top" or "start_shared" or "shared")
                throw new QueueInputException("CityProductionLocked", HumankindArena.CliHost.OccupationReading.FormatProductionUnavailableBrief(v, city));
        }
        bool live = PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion);
        if ((live || research) && (v.UnavailableSections?.Count != 0 || !ReadQueue(v, id, research, out _)))
            throw new QueueInputException("QueueUnverified","Refresh the current queue. Its row identities or positions are incomplete.");
        var plan = new QueuePlan(research, id, op, new());
        if (op == "leave_shared")
        {
            Only(args,"op","cityId","item");
            string name = Definition(args.GetValueOrDefault("item"),"item");
            string? project = SharedProjectExit.Identity(SharedProjectExit.Find(v,id,name,true));
            string? queue = QueueIdentity.For(v,id);
            if (!live || string.IsNullOrEmpty(project) || string.IsNullOrEmpty(queue))
                throw new QueueInputException("SharedProjectUnavailable",
                    "Choose the exact ParticipationDefinitionName of one active project listed for this city and queued once.");
            AddCommand(plan,callId,"leave_shared_project",("constructibleName",name),
                (QueueIdentity.Field,queue),(SharedProjectExit.Field,project));
        }
        else if (op is "remove" or "move")
        {
            var keys = new List<string> { "op" };
            if (!research) keys.Add("cityId");
            if (op == "remove") keys.Add("index");
            if (op == "move") keys.AddRange(["from", "to"]);
            Only(args, keys.ToArray());
            if (!live && !research && !ReadQueue(v,id,false,out _))
                throw new QueueInputException("QueueUnverified","Refresh the current queue. Its row identities or positions are incomplete.");
            int length = city?.ConstructionQueue.Count ?? v.Technology.Queue.Count;
            int Index(string key)
            {
                int index = Number(args.GetValueOrDefault(key), key);
                if (index >= length) throw new QueueInputException("InvalidQueueIndex", $"No {key}={index} in a queue of {length} entries.");
                return index;
            }
            if (op == "remove")
                AddCommand(plan, callId, research ? "remove_technology_at" : "remove_construction",
                    (research ? "queueIndex" : "constructionIndex", Index("index").ToString(CultureInfo.InvariantCulture)));
            else
            {
                int from = Index("from"), to = Index("to");
                if (from == to) throw BadInput("Choose two different queue positions.");
                if (research && ValidateResearchQueueMove(v, from, to) is string conflict)
                    throw new QueueInputException("TechPrerequisiteOrder", conflict);
                AddCommand(plan, callId, research ? "move_technology" : "reorder_construction",
                    ("fromIndex", from.ToString(CultureInfo.InvariantCulture)), ("toIndex", to.ToString(CultureInfo.InvariantCulture)));
            }
            if(live)
            {
                if (!research && !HumankindArena.CliHost.RepeatedQueueRows.CanIndex(v,id))
                    throw new QueueInputException("QueueUnverified",
                        $"Cannot distinguish repeated rows reliably. No order sent. Check view_panel(tab=\"cities\",targetId=\"{id}:queue\") before using a position.");
                var expected=QueueIdentity.For(v,research ? null : id);
                if (string.IsNullOrEmpty(expected))
                    throw new QueueInputException("QueueUnverified","The original ordered rows could not be verified. Refresh the queue.");
                plan.Orders.Single().Parameters.Add(QueueIdentity.Field,expected);
            }
        }
        else if (research) PlanResearchAdd(plan, callId, args, v);
        else PlanCityAdd(plan, callId, args, v, city!);
        return plan;
    }

    private static GameActionCommandDto AddCommand(QueuePlan plan, string callId, string type, params (string Key, string Value)[] parameters)
    {
        var cmd = new GameActionCommandDto
        {
            ActionId = callId + "_" + plan.Orders.Count.ToString(CultureInfo.InvariantCulture),
            ActionType = type
        };
        if (!plan.Research) cmd.Parameters.Add("settlementGuid", plan.City.ToString(CultureInfo.InvariantCulture));
        foreach (var (key,value) in parameters) cmd.Parameters.Add(key,value);
        plan.Orders.Add(cmd);
        return cmd;
    }

    private static List<RequestedBuildItem> CityItems(Dictionary<string,string> args, string op)
    {
        if (args.TryGetValue("items", out string? json))
        {
            if (op != "add") throw BadInput("Only add accepts items. Use one item for top, start_shared or shared.");
            Only(args, "op", "cityId", "items");
            var result = new List<RequestedBuildItem>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) throw BadInput("items must be an array.");
                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object) throw BadInput("Each entry must be an object with a single item and optional x,y.");
                    string? item = null;
                    int? x = null, y = null;
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var property in element.EnumerateObject())
                    {
                        if (!seen.Add(property.Name)) throw BadInput($"Duplicate field {property.Name} in items.");
                        switch (property.Name)
                        {
                            case "item" when property.Value.ValueKind == JsonValueKind.String:
                                item = property.Value.GetString(); break;
                            case "x" when property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int col):
                                x = col; break;
                            case "y" when property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int row):
                                y = row; break;
                            default: throw BadInput($"Unexpected field or type for {property.Name} in items.");
                        }
                    }
                    result.Add(new(Definition(item, "items[].item"), x, y));
                }
            }
            catch (JsonException) { throw BadInput("items must be a valid JSON array."); }
            if (result.Count == 0) throw BadInput("The items array is empty.");
            return result;
        }
        if (op == "shared") Only(args, "op", "cityId", "item");
        else Only(args, "op", "cityId", "item", "x", "y");
        return [new(Definition(args.GetValueOrDefault("item"), "item"),
            args.TryGetValue("x",out var colRaw) ? Number(colRaw,"x") : null,
            args.TryGetValue("y",out var rowRaw) ? Number(rowRaw,"y") : null)];
    }
}
