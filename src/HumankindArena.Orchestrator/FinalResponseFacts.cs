using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// In-memory final-response facts only. Do not retain a view, text, arguments,
// call IDs, native identifiers, or any pending input from a different player.
internal sealed class FinalResponseFacts
{
    private sealed record Scope(string Game,string Load,string Version,int Turn,int Seat,int Width,int Height,bool Wrap)
    {
        internal static Scope Of(TurnMetaAndVictoryState m) =>
            new(m.GameId,m.LoadId,m.BridgeVersion,m.Turn,m.EmpireIndex,m.WorldWidth,m.WorldHeight,m.WorldWrap);
    }

    private sealed record Entry(string Tool,string Code,int Verified,int Rejected,int Pending,int Preflight);
    private readonly List<Entry> entries=new();
    private Scope? owner;
    private int lastFrame;

    // Only fixed, already public diagnostic categories are retained. Raw engine
    // strings and error messages can include free text or identifiers.
    private static string Category(string? code) => code switch
    {
        "FrozenConstruction" or "PurchaseSelection" or "PurchaseSite" or "BuyoutRowChanged" or
        "MoneyBuyoutUnavailable" or "PopulationBuyoutUnavailable" or "InfluenceBuyoutUnavailable" or
        "InsufficientMoney" or "InsufficientInfluence" or "InsufficientPopulation" or
        "AlreadyBuiltInCity" or "AlreadyQueuedInCity" or "SameDistrictAlreadyBuilt" or
        "DuplicateQueuedHex" or "ConstructibleLocked" or "TechnologyPrerequisiteLocked" or
        "QueueChanged" or "QueueUnverified" or "PreFlightRejected" or "InvalidArguments" or
        "Invalid" or "VerificationFailed" or "PendingOrUnverified" => code,
        _=>""
    };

    internal void Observe(int seat,string? name,EmpireCompleteHumanView? before,ToolProcessOutcome result)
    {
        if (name==null || !TurnToolCatalog.AllSpecs.TryGetValue(name,out var spec) ||
            spec.Cardinality is ToolCardinalityKind.ReadOnlyInspection or ToolCardinalityKind.OncePerTurnTerminal ||
            spec.Name is "send_message" or "map_ping" or "save_notes" or "send_feedback" or "read_manual" ||
            before?.Meta is not {IsAlive:true,IsReady:false} m || m.EmpireIndex!=seat ||
            m.SandboxFrame<0 || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) || before.UnavailableSections?.Count!=0 ||
            result.UpdatedView?.Meta is not {IsAlive:true,IsReady:false} after ||
            after.BridgeVersion!=m.BridgeVersion || after.SandboxFrame<m.SandboxFrame ||
            result.UpdatedView.UnavailableSections?.Count!=0 ||
            !PlayerViewBoundary.SameFrameScope(before,result.UpdatedView))return;
        var scope=Scope.Of(m);
        if (owner!=null && owner!=scope)return;
        var rows=result.AuditedActions;
        if (rows.Any(x=>string.IsNullOrWhiteSpace(x.Cmd?.ActionId) || x.Res?.ActionId!=x.Cmd.ActionId ||
            string.IsNullOrWhiteSpace(x.Cmd.ActionType) || x.Cmd.ActionType!=x.Res.ActionType) ||
            rows.Select(x=>x.Cmd.ActionId).Distinct(StringComparer.Ordinal).Count()!=rows.Count)return;
        int pending=0,rejected=0,preflight=0;
        foreach(var (_,r) in rows)
        {
            switch(OrderAudit.Kind(r))
            {
                case OrderAudit.Rejected when r.OrderType=="PreFlightValidation":preflight++;break;
                case OrderAudit.Rejected:rejected++;break;
                case OrderAudit.Pending:pending++;break;
                case OrderAudit.Applied:case OrderAudit.Batch:break;
                default:return;
            }
        }
        if (result.Succeeded && pending+rejected+preflight==0)return;
        owner=scope;
        lastFrame=Math.Max(lastFrame,after.SandboxFrame);
        entries.Add(new(spec.Name,Category(result.ErrorCode),
            OrderAudit.VerifiedActions(rows.Select(x=>x.Res)),rejected,pending,preflight));
    }

    internal string ForReview(TurnMetaAndVictoryState m)
    {
        if (entries.Count==0 || owner!=Scope.Of(m) || m.SandboxFrame<lastFrame)return "";
        var lines=entries.GroupBy(x=>(x.Tool,x.Code)).Select(group=>
        {
            string code=group.Key.Code.Length==0 ? "" : $" [{group.Key.Code}]";
            var facts=new List<string>();
            void Add(int n,string label){if(n>0)facts.Add($"{label} {n}");}
            Add(group.Sum(x=>x.Verified),"verified");
            Add(group.Sum(x=>x.Rejected),"rejected");
            Add(group.Sum(x=>x.Pending),"unverified");
            Add(group.Sum(x=>x.Preflight),"blocked in preflight");
            string outcomes=facts.Count==0 ? "no matched result" : string.Join(", ",facts);
            return $"{group.Key.Tool}{code} ×{group.Count()} ({outcomes})";
        });
        return "Your final response had these failed or unverified calls. Recorded outcomes by tool and error category. "+
            string.Join(" | ",lines)+".\n";
    }
}
