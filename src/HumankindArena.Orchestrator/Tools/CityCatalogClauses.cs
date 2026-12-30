using System.Globalization;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Expand only the current player's existing catalog row. This path never calls the bridge or localization database.
internal static class CityCatalogClauses
{
    private const string Usage = "Use view_panel(tab=\"cities\", targetId=\"catalog_effects:<cityId>:<definitionName>\"). Copy both identifiers from the same current city catalog.";
    private static bool CityId(string? raw,out ulong id) =>
        ulong.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out id) && id>0 &&
        raw==id.ToString(CultureInfo.InvariantCulture);
    private static bool Key(string? s) => s is {Length:>0 and <=160} && s.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');

    // A misplaced reserved selector must not turn into a successful city or unrelated tab overview.
    internal static bool Misplaced(string tab,string? target)
    {
        if(string.IsNullOrWhiteSpace(target) || !target.Contains("effects",StringComparison.OrdinalIgnoreCase))return false;
        string raw=target.Trim();
        bool cityTab=tab is "cities" or "settlements";
        if(raw.StartsWith('"')){
            if(!cityTab)return false;
            string city=EnginePanelInspector.ParseCitiesPanelTargetFilter(raw).CityQuery;
            if(city.Length<2 || !raw.StartsWith(city,StringComparison.Ordinal))return false;
            raw=raw[city.Length..].TrimStart();
            if(!raw.StartsWith(':'))return false;
        }
        var parts=raw.Split(':',StringSplitOptions.TrimEntries);
        static bool Reserved(string part)=>Regex.IsMatch(part,@"^(?:catalog_)?effects(?:$|[^a-z0-9_])",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        if(parts[0].Equals("effects",StringComparison.OrdinalIgnoreCase) ||
            parts[0].Equals("catalog_effects",StringComparison.OrdinalIgnoreCase))
            return parts.Length>1 && !raw.StartsWith(parts[0]+":",StringComparison.Ordinal);
        if(!cityTab && !parts[0].All(char.IsAsciiDigit))return false;
        if(Reserved(parts[0]))return true;
        // In a real property, prerequisites or purchase selector a later identifier is data.
        if(LiveEmpirePreviewPanel.IsCityRequest("cities",raw) ||
            parts.Length>2 && parts[1].ToLowerInvariant() is "buyout" or "buyouts")return false;
        return parts.Skip(1).Any(Reserved);
    }

    private static bool Current(EmpireCompleteHumanView v,int seat,int turn) =>
        v?.Meta is {IsAlive:true,SandboxFrame:>=0,WorldSeed:null} m && seat>=0 && turn>0 && m.EmpireIndex==seat &&
        m.Turn==turn && !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        v.UnavailableSections is {Count:0} && v.Settlements!=null && CityControlVisibility.Safe(v);

    private static AvailableConstructionDto? Find(EmpireCompleteHumanView view,ulong id,string key)
    {
        if(!Key(key) || view.Settlements.Where(s=>s!=null && s.SettlementGuid==id).Take(2).ToArray()
            is not [{Status:"City",IsAbleToProduce:true,AvailableConstructions:{} catalog}])return null;
        var rows=catalog.Where(r=>r!=null && string.Equals(r.DefinitionName,key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return rows is [var row] && row.DefinitionName==key ? row : null;
    }

    // A syntax correction is not a successful read. Never use a different city, a prior
    // page or a translated title to construct a live-card request.
    internal static string MisplacedFeedback(ToolSessionContext ctx,EmpireCompleteHumanView view,Dictionary<string,string> args)
    {
        const string fallback="ERROR [InvalidCatalogSelection] Start with catalog_effects:<cityId>:<definitionName> for the listed clauses "+
            "or effects:<cityId>:<definitionName> for a live card. Copy the exact name and numeric ID from the same city catalog.";
        if(ctx.InputClosed || ctx.LastRefreshFailed || ctx.NeedsFreshViewBeforeNextMutation ||
            args.Count!=2 || args.Keys.Any(k=>k is not ("tab" or "targetId")) || args.GetValueOrDefault("tab")!="cities" ||
            args.GetValueOrDefault("targetId")?.Split(':') is not [var raw,"effects",var key] || !CityId(raw,out var id) ||
            !Regex.IsMatch(key,@"\ARepeatable_[A-Za-z0-9_]{1,96}\z",RegexOptions.CultureInvariant) ||
            !Current(view,ctx.EmpireIndex,ctx.Turn) ||
            view.Meta is not {BridgeVersion:"0.6.20",SeatObservationSequence:>0,EmpireGuid:>0} m ||
            m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            view.Settlements.Any(s=>s==null || s.SettlementGuid==0 || s.SettlementGuid==id &&
                s.AvailableConstructions?.All(r=>!string.IsNullOrWhiteSpace(r?.DefinitionName))!=true) ||
            view.Settlements.Select(s=>s.SettlementGuid).Distinct().Count()!=view.Settlements.Count ||
            Find(view,id,key) is not {Category:"Repeatable",IsAvailable:true,ProviderEmpireIndex:-1,
                IsSharedParticipation:false,IsEmpireWideConstruction:false,IsPositionable:false} row)return fallback;
        string selection=id.ToString(CultureInfo.InvariantCulture)+":"+row.DefinitionName;
        string hint=$"ERROR [InvalidCatalogSelection] Try view_panel(tab=\"cities\",targetId=\"effects:{selection}\") "+
            "for a live card (unverified). Use catalog_effects:<cityId>:<definitionName> only for listed clauses.";
        return hint.Length<=fallback.Length?hint:fallback;
    }

    private static string[] Clauses(EmpireCompleteHumanView v,AvailableConstructionDto row)
    {
        if(row.EffectLines is not {Count:>0} source)return [];
        bool off=EnginePanelInspector.IsPollutionDisabledInMatch(v);
        return source.Where(x=>!string.IsNullOrWhiteSpace(x))
            .Select(x=>EnginePanelInspector.FormatCatalogItemDescription(row.DefinitionName,int.MaxValue,[x],off,allowLegacyDb:false))
            .OfType<string>().Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static ToolProcessOutcome Read(EmpireCompleteHumanView view,int seat,int turn,string tab,string? target,string? page)
    {
        ToolProcessOutcome Fail(string code,string text)=>new(false,"ERROR ["+code+"] "+text,new(),view,code,tab);
        if(tab!="cities" || target?.Split(':') is not ["catalog_effects",var raw,var key] || !CityId(raw,out ulong id) || !Key(key))
            return Fail("InvalidCatalogSelection",Usage);
        if(!Current(view,seat,turn))return Fail("CityControlUnavailable","Refresh the current player's city panel.");
        if(Find(view,id,key) is not {} row)
            return Fail("CatalogItemUnavailable","A unique current city and exact item ID are required. Refresh the catalog for that city. "+Usage);
        var lines=Clauses(view,row);
        if(lines.Length==0)
            return Fail("CatalogClausesUnavailable","This row has no visible mechanical clauses. For a separate engine reading use effects:<cityId>:<definitionName> on the cities tab.");
        string text=$"City catalog | T{turn} E{seat} F{view.Meta.SandboxFrame} | cityId={id} | `{key}`\n"+
            $"Source=city catalog snapshot | Visible clauses={lines.Length} before pagination | Listed available={row.IsAvailable}\n"+
            "The catalog filters and deduplicates effect lines. Check current placement and costs separately.\n"+
            string.Join("\n",lines.Select((line,i)=>$"- [{i+1}/{lines.Length}] {line}"));
        bool ok=PanelPages.ReadSelection(EnginePanelInspector.SanitizePlayerText(text),page,out string part,true);
        return new(ok,part,new(),view,ok?"":"InvalidPage",tab);
    }

    internal static string Guide(EmpireCompleteHumanView v,int seat,int turn,string? target,string text,bool ok)
    {
        if(!ok || !text.Contains(" more)",StringComparison.Ordinal) || target==null ||
            !CityId(target.Split(':')[0],out var id) || !Current(v,seat,turn))return text;
        foreach(string line in text.Split('\n')){
            if(!line.StartsWith("  - ",StringComparison.Ordinal))continue;
            int first=line.IndexOf('`'), last=first<0 ? -1 : line.IndexOf('`',first+1);
            if(last<=first+1)continue;
            string key=line[(first+1)..last];
            if(Find(v,id,key) is not {} row)continue;
            var mark=Regex.Match(line,@" \(\+([1-9][0-9]{0,6}) more\)");
            if(!mark.Success)continue;
            var clauses=Clauses(v,row);
            int shown=clauses.Length-int.Parse(mark.Groups[1].Value,CultureInfo.InvariantCulture);
            if(shown<=0 || !line.Contains(string.Join("; ",clauses.Take(shown))+mark.Value,StringComparison.Ordinal))continue;
            return text+"\nExpand a shortened catalog row by its exact ID. Example "+
                $"view_panel(tab=\"cities\",targetId=\"catalog_effects:{id}:{key}\").";
        }
        return text;
    }
}
