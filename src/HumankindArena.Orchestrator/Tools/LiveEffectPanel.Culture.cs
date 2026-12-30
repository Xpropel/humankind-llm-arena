using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveEffectPanel
{
    private enum CultureSource { Current, History, Gallery, Reserved, Inherited }
    private enum CulturePart { Faction, Trait, Quarter, Unit }

    // Carry only identity and the selected menu's public state across the await.
    // A preview can remain a valid static definition while its menu role changes.
    private sealed record CultureOrigin(string? Faction,CultureSource Source,int? Era,string? Status,
        bool? Available,bool? Confirmed);

    private sealed record CultureCard(CultureOrigin Origin,CulturePart Part,string Name,
        int Viewer,int Turn,int Frame,string Game,string Load,string? Current,int Era)
    {
        public string NativeType=>Part switch
        {
            CulturePart.Quarter=>DefinitionInspectionCodes.DefinitionTypeConstructible,
            CulturePart.Unit=>DefinitionInspectionCodes.DefinitionTypeUnit,
            CulturePart.Trait=>DefinitionInspectionCodes.DefinitionTypeFactionTrait,
            _=>DefinitionInspectionCodes.DefinitionTypeFaction
        };

        public string Help()
        {
            var parent=Origin.Faction;
            string context=Origin.Source switch
            {
                CultureSource.Current=>"Current culture definition. Check active modifiers for their present effect.",
                CultureSource.History=>"Your culture history. This card describes the definition. Check active legacy traits separately.",
                CultureSource.Reserved=>Origin.Confirmed switch
                {
                    true=>"Your confirmed next culture.",
                    false=>"Your unconfirmed culture reservation.",
                    _=>"Your selected next culture. Confirmation is unverified."
                },
                CultureSource.Inherited=>"Your active legacy trait.",
                _=>"Next-era gallery. Availability and reservation are shown in the culture panel."
            };
            if (Part!=CulturePart.Faction && parent!=null)
                context+=" "+(Part==CulturePart.Quarter?"Emblematic quarter":
                    Part==CulturePart.Unit?"Emblematic unit":"Legacy trait")+" of "+parent+".";
            if (!string.IsNullOrWhiteSpace(Origin.Status))context+=" Menu status "+Origin.Status+".";
            if (Part is CulturePart.Unit or CulturePart.Quarter)
                context+=" See your city construction menu for current build eligibility and local costs.";
            return context;
        }
    }

    private static bool CardId(string? name)=>!string.IsNullOrWhiteSpace(name) &&
        name.Trim()==name && !name.Contains(':') && !name.Any(char.IsControl);

    private static CultureOrigin? Parent(EraAndCultureState e,string id)
    {
        if (!CardId(id))return null;
        var options=e.HasNextFactionCatalog==false ? [] :
            e.NextEraCultureOptions?.Where(o=>o!=null && Same(o.FactionName,id)).Take(2).ToArray() ?? [];
        if (options.Length>1)return null;
        var gallery=options.FirstOrDefault();
        var history=e.HistoricalFactionNames?.Where(h=>Same(h,id)).Distinct(StringComparer.Ordinal).Take(2).ToArray() ?? [];
        bool current=Same(e.CurrentFactionName,id);
        string? reserved=CultureCardText.Selected(e);
        bool selected=reserved!=null && Same(reserved,id);
        string? name=current?e.CurrentFactionName:selected?reserved:history.FirstOrDefault()??gallery?.FactionName;
        if (!CardId(name) || history.Any(h=>h!=name) || gallery!=null && gallery.FactionName!=name ||
            selected && reserved!=name)return null;
        // A transcendence row may also be present in history and the menu.
        var origin=current?CultureSource.Current:selected?CultureSource.Reserved:
            history.Length>0?CultureSource.History:CultureSource.Gallery;
        return new(name,origin,current?e.CurrentEraIndex:gallery?.EraIndex,
            origin==CultureSource.Gallery?gallery?.Status:null,
            origin==CultureSource.Gallery?gallery?.IsAvailable:null,
            selected?e.NextFactionChoice.IsConfirmed:null);
    }

    private static Selection? Culture(EmpireCompleteHumanView view,string[] parts)
    {
        var e=view.EraAndCulture;
        var m=view.Meta;
        if (e==null || m==null || !m.IsAlive || m.EmpireIndex<0 || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections?.Contains("Domain2.EraAndCulture")==true ||
            parts.Length is not (2 or 3) || parts.Skip(1).Any(x=>!CardId(x)))return null;

        string id=parts[^1];
        var parent=parts.Length==3?Parent(e,parts[1]):null;
        if (parts.Length==3 && parent==null)return null;
        CultureCard? chosen=null;
        bool ambiguous=false;
        void Add(CultureOrigin? origin,CulturePart part,string? name)
        {
            if (origin==null || !CardId(name)){ambiguous=true;return;}
            if (parent!=null && parent.Faction!=origin.Faction)return;
            var item=new CultureCard(origin,part,name!,m.EmpireIndex,m.Turn,m.SandboxFrame,m.GameId,m.LoadId,
                e.CurrentFactionName,e.CurrentEraIndex);
            if (chosen!=null && chosen!=item)ambiguous=true;
            else chosen=item;
        }
        if (parent==null && Parent(e,id) is { } whole)Add(whole,CulturePart.Faction,whole.Faction);

        // A displayed locked option is inspectable. A label or a fallback
        // descriptive string cannot stand in for a native component key.
        if (e.HasNextFactionCatalog!=false && e.NextEraCultureOptions!=null)
        {
            foreach (var row in e.NextEraCultureOptions)
            {
                if (row==null || parent!=null && !Same(row.FactionName,parent.Faction))continue;
                void References(List<CultureDefinitionReference>? cards,CulturePart kind)
                {
                    if (cards==null)return;
                    var matches=cards.Where(x=>x!=null && Same(x.DefinitionName,id)).Take(2).ToArray();
                    if (matches.Length>1)ambiguous=true;
                    if (matches.Length==1)Add(Parent(e,row.FactionName),kind,matches[0].DefinitionName);
                }
                References(row.LegacyTraits,CulturePart.Trait);
                References(row.EmblematicQuarters,CulturePart.Quarter);
                References(row.EmblematicUnits,CulturePart.Unit);
            }
        }

        void Current(IEnumerable<string>? keys,CulturePart part)
        {
            if (keys==null || parent!=null && !Same(parent.Faction,e.CurrentFactionName))return;
            var matches=keys.Where(x=>Same(x,id)).Take(2).ToArray();
            if (matches.Length>1)ambiguous=true;
            if (matches.Length==1)Add(Parent(e,e.CurrentFactionName),part,matches[0]);
        }
        Current(e.CurrentEmblematicQuarterNames,CulturePart.Quarter);
        Current(e.EmblematicUnitNames,CulturePart.Unit);
        // A player may keep a trait from an earlier era. Do not attribute it
        // to the current culture unless the same card explicitly lists it.
        if (parent==null && e.LegacyTraitNames!=null)
            foreach (var name in e.LegacyTraitNames.Where(n=>Same(n,id)))
            {
                if (chosen?.Part==CulturePart.Trait && chosen.Name==name)continue;
                Add(new(null,CultureSource.Inherited,null,null,null,null),CulturePart.Trait,name);
            }
        return ambiguous || chosen==null ? null :
            new(new(){DefinitionType=chosen.NativeType,DefinitionName=chosen.Name},chosen);
    }
}
