using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    internal sealed partial record DecisionQueues
    {
        // Capture strings only. Resolve aliases lazily for queued purchases by name.
        private readonly record struct BuyoutLabel(string Definition,string? Localized);
        private Dictionary<ulong,BuyoutLabel[]> OriginalLabels {get;init;}=new();

        // A call choosing [0] selects the head the player could review. No queue DTO
        // reference is retained: the same object can be refreshed during a response.
        private sealed record Head(string Game,string Load,string Version,int Seat,int Turn,int Width,int Height,
            bool Wrap,ulong City,string Status,ulong Key,string Name,int Site)
        {
            internal static Head? Read(EmpireCompleteHumanView view,ulong city,Dictionary<ulong,BuyoutLabel[]>? labels=null)
            {
                var m=view.Meta;
                if (string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                    city==0 || m.EmpireIndex<0 || m.SandboxFrame<0 ||
                    view.Settlements.Where(c=>c.SettlementGuid==city).Take(2).ToArray() is not [{Status:"City" or "Camp"} own] ||
                    own.ConstructionQueue is not {Count:>0} rows ||
                    ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) && own.ObservedConstructionQueueLength!=rows.Count ||
                    rows[0] is not {QueueIndex:0,ConstructionId:>0} head || string.IsNullOrWhiteSpace(head.DefinitionName) ||
                    head.TargetTileIndex is < -1 or int.MaxValue ||
                    rows.Any(q=>q==null) || rows.Count(q=>q.QueueIndex==0 || q.ConstructionId==head.ConstructionId)!=1)
                    return null;
                if (labels!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                    labels[city]=rows.Select(q=>new BuyoutLabel(q.DefinitionName,q.LocalizedName)).ToArray();
                return new(m.GameId,m.LoadId,m.BridgeVersion,m.EmpireIndex,m.Turn,m.WorldWidth,m.WorldHeight,m.WorldWrap,
                    city,own.Status,head.ConstructionId,head.DefinitionName,head.TargetTileIndex);
            }
        }

        private long? Sequence {get;init;}
        private DateTimeOffset Clock {get;init;}
        private bool Complete {get;init;}

        // Never retarget the rejected order. Bind the current position to
        // this player and queue, without guessing which prior edit changed it.
        internal string CurrentSource(EmpireCompleteHumanView v,QueuePlan plan)
        {
            if(plan.Research || plan.City==0 || plan.Operation is not ("move" or "remove") ||
                plan.Orders is not [var cmd] || cmd==null || cmd.Parameters is not {} p ||
                cmd.ActionType!=(plan.Operation=="move"?"reorder_construction":"remove_construction") ||
                p.GetValueOrDefault("settlementGuid")!=plan.City.ToString(CultureInfo.InvariantCulture) ||
                v.Meta is not {SandboxFrame:>=0,EmpireIndex:>=0,Turn:>0,WorldSeed:null,SeatObservationSequence:>0} m ||
                !Complete || Sequence is not >0 || m.SeatObservationSequence<=Sequence || Clock==default || m.CapturedAtUtc<=Clock ||
                Frame<0 || m.SandboxFrame<=Frame || v.UnavailableSections is not {Count:0} ||
                !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
                v.Settlements==null || v.Settlements.Any(c=>c==null) ||
                Heads.GetValueOrDefault(plan.City) is not {Status:"City"} before ||
                Head.Read(v,plan.City) is not {Status:"City"} after ||
                before.Game!=after.Game || before.Load!=after.Load || before.Seat!=after.Seat ||
                before.Turn!=after.Turn || before.Version!=after.Version || before.Width!=after.Width ||
                before.Height!=after.Height || before.Wrap!=after.Wrap || before.Width<=0 || before.Height<=0 ||
                !RepeatedQueueRows.CanIndex(v,plan.City) ||
                QueueIdentity.For(v,plan.City) is not {Length:>0} current ||
                p.GetValueOrDefault(QueueIdentity.Field)!=current ||
                Cities.GetValueOrDefault(plan.City) is not {Length:>0} selected || current==selected ||
                !int.TryParse(p.GetValueOrDefault(plan.Operation=="move"?"fromIndex":"constructionIndex"),
                    NumberStyles.None,CultureInfo.InvariantCulture,out int source))return "";
            var rows=v.Settlements.Single(c=>c.SettlementGuid==plan.City).ConstructionQueue;
            if(source<0 || source>=rows.Count || rows.Where((r,i)=>r.QueueIndex!=i).Any() ||
                rows[source].DefinitionName is not {Length:>0 and <=100} key ||
                key.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))return "";
            return $"F{m.SandboxFrame} queue length {rows.Count}. Current [{source}] is {key}, read-only RowId={rows[source].ConstructionId}. ";
        }

        private Dictionary<ulong,Head?> Heads {get;init;}=new();
        private int Frame {get;init;}

        internal ToolProcessOutcome? CheckBuyout(string callId,ToolSpec spec,Dictionary<string,string> args,EmpireCompleteHumanView view)
        {
            if (spec.Name!="city_buyout" || !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) ||
                args.TryGetValue("available",out var direct) && (!bool.TryParse(direct,out var available) || available) ||
                !ulong.TryParse(args.GetValueOrDefault("cityId")?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var city) ||
                city==0)return null;

            var old=Heads.GetValueOrDefault(city);
            var now=Head.Read(view,city);
            if (old==null && now==null &&
                view.Settlements?.Where(c=>c!=null && c.SettlementGuid==city).Take(2).ToArray() is [{Status:"BeingSettled"}])
            {
                if (SimulationOrderToolHandler.TranslateToBridgeCommand(callId,spec.Name,args,view).Cmd?.ActionType!="buyout_construction")
                    return null;
                return new(false,$"ERROR [CannotBuyoutOutpost] Settlement {city} has status BeingSettled (outpost creation in progress cannot be bought out in any currency; wait until Camp creation completes).",
                    new(),view,"CannotBuyoutOutpost",ToolSessionContext.BuildTargetScopeKey(spec,args));
            }
            bool influenceMode=string.Equals(args.GetValueOrDefault("mode")?.Trim(),"influence",StringComparison.OrdinalIgnoreCase);
            if (now?.Status=="Camp" && !influenceMode)
            {
                if (SimulationOrderToolHandler.TranslateToBridgeCommand(callId,spec.Name,args,view).Cmd?.ActionType!="buyout_construction")
                    return null;
                return new(false,$"ERROR [CannotBuyoutOutpost] Settlement {city} has status Camp. Only mode=\"influence\" is allowed for queued outpost buyouts.",
                    new(),view,"CannotBuyoutOutpost",ToolSessionContext.BuildTargetScopeKey(spec,args));
            }
            if (old!=null && old==now && view.Meta.SandboxFrame>=Frame)
            {
                // Resolve a name against the decision snapshot as well as the execution
                // view. A refreshed localized title can move a unique match to [0].
                // An explicit position can break a tie, but cannot supply a missing original name match.
                bool positioned=args.ContainsKey("index") || args.ContainsKey("x") || args.ContainsKey("y");
                if (args.GetValueOrDefault("item")?.Trim() is not {Length:>0} query ||
                    !OriginalLabels.TryGetValue(city,out var labels))return null;
                bool MatchesLabel(BuyoutLabel label) => !string.IsNullOrWhiteSpace(label.Definition) &&
                    SimulationOrderToolHandler.QueuedBuyoutNameMatches(label.Definition,label.Localized,query);
                bool atHead=MatchesLabel(labels[0]);
                if ((atHead && (positioned || !labels.Skip(1).Any(MatchesLabel))) ||
                    SimulationOrderToolHandler.TranslateToBridgeCommand(callId,spec.Name,args,view).Cmd?.ActionType!="buyout_construction")
                    return null;
                string reason=atHead ? "had multiple rows matching this item" : "did not match this item at [0]";
                return new(false,$"ERROR [BuyoutRowChanged] cityId={city} {reason} when you chose it. "+
                    "No order sent for this purchase. Check other results separately. "+
                    $"Recheck view_panel(tab=\"cities\",targetId=\"{city}:queue\") before choosing the current head.",
                    new(),view,"BuyoutRowChanged",ToolSessionContext.BuildTargetScopeKey(spec,args));
            }
            // Keep the normal translator's more specific errors for malformed input,
            // missing cities, empty queues, and inconsistent explicit selectors.
            if (SimulationOrderToolHandler.TranslateToBridgeCommand(callId,spec.Name,args,view).Cmd?.ActionType!="buyout_construction")
                return null;

            return new(false,$"ERROR [BuyoutRowChanged] cityId={city} [0] changed or its original identity is unavailable. "+
                $"No order sent. Review view_panel(tab=\"cities\",targetId=\"{city}:queue\") before a new purchase.",
                new(),view,"BuyoutRowChanged",ToolSessionContext.BuildTargetScopeKey(spec,args));
        }
    }
}
