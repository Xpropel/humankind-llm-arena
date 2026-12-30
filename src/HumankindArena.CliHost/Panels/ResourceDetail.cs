using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static bool IsResourceSelector(string? raw) => raw?.Trim() is string id &&
        (id.Equals("resource",StringComparison.OrdinalIgnoreCase) || id.StartsWith("resource:",StringComparison.OrdinalIgnoreCase));

    // Trade also accepts the map key printed on its own supply rows.
    // Preserve the partner-number and internal network selectors.
    public static string? TradeResourceSelector(string? target)
    {
        string? key=target?.Trim();
        if (string.IsNullOrEmpty(key) || key.Equals("internal",StringComparison.OrdinalIgnoreCase) ||
            int.TryParse(key,out _))return null;
        return IsResourceSelector(key) ? key : "resource:"+key;
    }

    // Restrict both resolution and duplicate detection to records this viewer can
    // already inspect. A typo, hidden type and an ambiguous visible ID give one reply.
    public static bool TryInspectResource(EmpireCompleteHumanView view,string? selector,out string detail)
    {
        var result=ResourceDetail(view,selector??"");
        detail=FinishPanel(view,result.Detail);
        return result.Found;
    }

    private static void ResourceAvailability(EmpireCompleteHumanView v,EmpireResourceStateDto r,StringBuilder text)
    {
        static string Status(bool? x)=>x?.ToString()??"unknown";
        text.AppendLine($"ResourceUnlocked={Status(r.IsResourceUnlocked)} | ExtractionUnlocked={Status(r.IsExtractionUnlocked)}"+
            (string.IsNullOrWhiteSpace(r.ResourceFailureFlags)?"":" | ResourceFlags="+r.ResourceFailureFlags));
        string airport=AirportSupply(v,r);
        if (airport!="")text.AppendLine(airport);
        if (r.IsStrategic)
        {
            // The unlock source is metadata. Verify both ends of the native link
            // before joining this player's technology state or queue membership.
            if (r.NeedToBeUnlocked!=true || string.IsNullOrWhiteSpace(r.UnlockInfo))return;
            text.AppendLine("UnlockSource="+r.UnlockInfo);
            var parts=r.UnlockInfo.Split('|');
            if (parts.Length!=3 || parts[0]!="TechnologyDefinition" || string.IsNullOrWhiteSpace(parts[1]) ||
                v.UnavailableSections.Contains("Domain5.Technology") ||
                v.Technology?.AllTechnologies?.Where(t=>t?.DefinitionName==parts[1]).Take(2).ToArray() is not [var tech] ||
                tech.NativeUnlocks?.Count(u=>u?.UnlockType=="Resource" && u.UnlockElementName==r.Name)!=1)return;
            string state=string.IsNullOrWhiteSpace(tech.State)?"unknown":tech.State;
            var queued=ResearchQueueTiming.Listed(v,tech);
            text.AppendLine($"Resource technology={tech.DefinitionName} | state={state} | queued={Status(queued)}");
            return;
        }

        if (WondrousResource(r.WondrousDefinitionName,v)!=r)return;
        text.Append($"Manufactory={r.WondrousDefinitionName} | OwnManufactory={Status(r.IsWondrous)}");
        if (r.WondrousOwnerEmpireIndex is int owner && owner>=0 && DiplomaticViewerRules.KnowsMajor(v.Meta,owner))
            text.Append($" | Owner=E{owner}");
        text.AppendLine();
        if(r.IsWondrous==true || r.WondrousOwnerEmpireIndex>=0)return;
        if (r.WondrousTechnologyKnown==true && !string.IsNullOrWhiteSpace(r.WondrousTechnologyName))
            text.AppendLine($"ManufactoryTech={r.WondrousTechnologyName} | researched={Status(r.WondrousTechnologyResearched)}");
        if (ResourceLedger.Ratio(r) is decimal share)
            text.AppendLine($"Required share={ResourceLedger.Text(share*100)}%");
        if (r.WondrousTechnologyResearched!=true || !r.HasResourceSupremacy.HasValue)return;
        text.Append($"Supremacy produced={ResourceLedger.Text(r.ProducedAccessCount)} | met={Status(r.HasResourceSupremacy)}");
        if (ResourceLedger.WorldAccess(v,r) is int world)text.Append($" | WorldAccessUnits={world}");
        if (ResourceLedger.NativeRequirement(v,r) is int amount)text.Append($" | NativeSupremacyRequiredCount={amount}");
        text.AppendLine();
        text.AppendLine("Supremacy checks own production. Verify the city card and placement separately.");
    }

    private static void CurrentInactiveResources(StringBuilder output,List<EmpireResourceStateDto> rows)
    {
        foreach (var group in rows.GroupBy(r=>r.IsStrategic))
        {
            string Label(EmpireResourceStateDto r)
            {
                string? title=OfficialEnglishLocalization.ResolveOfficialTitle(r.Name,r.LocalizedName);
                return string.IsNullOrWhiteSpace(title) || title==r.Name?r.Name:title+" ("+r.Name+")";
            }
            string type=group.Key?"Strategic":"Luxury";
            output.AppendLine($"- **Inactive / Unaccessed {type} ({group.Count()})**: {string.Join(", ",group.Select(Label))}"+
                " (0 access, inspect resource:<ResourceId> for unlock and supply details)");
        }
    }

    private static (bool Found,string Detail) ResourceDetail(EmpireCompleteHumanView view,string selector)
    {
        const string missing="ERROR [ResourceUnavailable] Use resource:<ResourceId> or resource:<MapId> with the exact key from your economy ledger. "+
            "For empire property names use prop:list.";
        string key=selector.Trim();
        int separator=key.IndexOf(':');
        if (!IsResourceSelector(key) || separator<0 || separator==key.Length-1 || view?.Meta==null || view.Meta.EmpireIndex<0 ||
            view.UnavailableSections?.Contains("Domain3.Economy")!=false || view.Economy?.Resources==null)return (false,missing);
        string resource=key[(separator+1)..];
        if (resource.Any(c=>char.IsControl(c) || c==':'))return (false,missing);
        var shown=view.Economy.Resources.Where(r=>r is {IsDiscovered:true,HaveGodAccess:false} &&
            ResourceLedger.Visible(view,r)).ToArray();
        // Native names and map identifiers inhabit different namespaces. Do
        // not guess a numeric suffix, localize a key or silently pick a match.
        var hits=shown.Where(r=>r.Name==resource ||
            !string.IsNullOrWhiteSpace(r.MapResourceName) && r.MapResourceName==resource).Take(2).ToArray();
        if (hits.Length!=1)return (false,missing);
        var row=hits[0];
        if (shown.Count(r=>r.Name==row.Name)!=1 || !string.IsNullOrWhiteSpace(row.MapResourceName) &&
            shown.Count(r=>r.MapResourceName==row.MapResourceName)!=1)return (false,missing);
        var me=view.Meta;
        var text=new StringBuilder();
        string mapId=string.IsNullOrWhiteSpace(row.MapResourceName)?"":$" | MapId=`{row.MapResourceName}`";
        text.AppendLine($"## ResourceId=`{row.Name}`{mapId} | E{me.EmpireIndex} T{me.Turn} frame {me.SandboxFrame}");
        text.AppendLine($"TotalAccess=`{ResourceLedger.Total(row)}` | "+FormatOwnResourceAccessSummary(view,row,false));
        text.AppendLine($"TerritoryAccessUnits=`{ResourceLedger.Text(row.DepositsInOwnTerritories)}`"+
            ResourceReceiptText(view,row,false));
        if (row.EffectLines is { Count: > 0 } && ResolveCompactLuxuryEffect(row, bridgePopulatedAny: true) is { Length: > 0 } fx)
            text.AppendLine("Effects=" + fx);
        if (row.WondrousEffectLines is { Count: > 0 } && ResolveCleanWondrousEffect(row, row.WondrousDefinitionName, bridgePopulatedAny: true) is { Length: > 0 } wFx)
            text.AppendLine("ManufactoryEffects=" + wFx);
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))ResourceAvailability(view,row,text);
        if (view.Diplomacy?.MajorRelations==null || view.UnavailableSections.Contains("Domain10.Diplomacy"))
            return (true,text.Append("Supplier readings unavailable.").ToString());
        int count=0;
        var supplierPairs = new List<(int PartnerId, TradePartnerStateDto Link)>();
        foreach (var peers in view.Diplomacy.MajorRelations.Where(r=>r!=null && r.OtherEmpireIndex!=me.EmpireIndex &&
            DiplomaticViewerRules.KnowsMajor(me,r.OtherEmpireIndex)).GroupBy(r=>r.OtherEmpireIndex))
        {
            if (peers.Count()==1 && peers.Single().ExternalTrade?.Offers!=null)
                supplierPairs.Add((peers.Key, peers.Single().ExternalTrade!));
        }
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var minors in view.Diplomacy.KnownMinorFactions.Where(m=>m!=null && m.MinorEmpireIndex!=me.EmpireIndex &&
                DiplomaticViewerRules.KnowsMinor(view,m.MinorEmpireIndex)).GroupBy(m=>m.MinorEmpireIndex))
            {
                if (minors.Count()==1 && minors.Single().ExternalTrade?.Offers!=null)
                    supplierPairs.Add((minors.Key, minors.Single().ExternalTrade!));
            }
        }
        foreach (var (partnerId, link) in supplierPairs.OrderBy(p => p.PartnerId))
        {
            var matches=link.Offers.Where(x=>x!=null && x.ResourceName==row.Name &&
                (string.IsNullOrWhiteSpace(row.MapResourceName) || row.MapResourceName==x.ResourceType)).Take(2).ToArray();
            if (matches.Length!=1)continue;
            var offer=matches[0];
            text.AppendLine($"E{partnerId} | Purchased=`{ResourceLedger.Text(offer.PurchasedCount)}` licenses"+
                $" | Shared=`{ResourceLedger.Text(offer.SharedCount)}` | {DeliveryText(view,offer)}");
            // AffordableCount is the engine's additional quantity for this seller.
            // A negative quote is distinct from both missing data and a supplier receipt.
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
                offer.IsStrategic==row.IsStrategic && !string.IsNullOrWhiteSpace(link.TradeFailureFlags) &&
                !string.IsNullOrWhiteSpace(offer.IncreaseTradeFailures))
            {
                decimal? cost=ReviewNumber.Charge(offer.MoneyCostExact,offer.MoneyCost);
                bool category=offer.IsStrategic?link.IsStrategicTradeAllowed:link.IsLuxuryTradeAllowed;
                string budget=offer.AffordableCount<0 ? offer.AffordableCount.ToString(System.Globalization.CultureInfo.InvariantCulture) :
                    cost.HasValue ? ResourceLedger.Text(offer.AffordableCount) : "unknown";
                text.AppendLine($"  Available=`{ResourceLedger.Text(offer.AvailableCount)}` | "+
                    $"Money per additional license=`{ResourceLedger.Text(cost)}` | "+
                    $"Native AffordableCount=`{budget}` (this seller only){ZeroSetupNote(view,partnerId,link,offer)} | "+
                    $"CategoryAllowed=`{category}` | PartnerFlags=`{link.TradeFailureFlags}` | "+
                    $"IncreaseFlags=`{offer.IncreaseTradeFailures}`");
            }
            count++;
        }
        if(count==0)text.AppendLine("No matching visible supplier record.");
        return (true,text.ToString().TrimEnd());
    }
}
