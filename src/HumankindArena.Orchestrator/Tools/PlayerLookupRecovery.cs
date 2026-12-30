using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class PlayerLookupRecovery
{
    internal static string? NaturalSiteLabel(EmpireCompleteHumanView? view,string name)
    {
        if(!LiveMapDatabase.IsNaturalModifier(name) || view?.Meta is not {} m || m.EmpireIndex<0 ||
            m.Turn<1 || m.SandboxFrame<0 || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.WorldWidth<=0 || m.WorldHeight<=0 || view.UnavailableSections is not {Count:0} ||
            view.Map is not {HexTilesIncluded:true,ExploredHexTiles:not null} map ||
            map.ExploredHexTiles.Count!=map.ExploredTileCount)return null;
        var seen=new HashSet<int>();
        var sites=new List<(int Index,int X,int Y,string Sight)>();
        foreach(var tile in map.ExploredHexTiles){
            if(tile==null || tile.VisibilityState is not ("LiveVisible" or "Detected" or "ExploredFogged") ||
                tile.Column<0 || tile.Row<0 || tile.Column>=m.WorldWidth || tile.Row>=m.WorldHeight ||
                (long)tile.Row*m.WorldWidth+tile.Column!=tile.TileIndex || !seen.Add(tile.TileIndex))return null;
            string selection=string.IsNullOrWhiteSpace(tile.PoiName)?tile.LandmarkName:tile.PoiName;
            if(selection==name)sites.Add((tile.TileIndex,tile.Column,tile.Row,tile.VisibilityState));
        }
        if(sites.Count==0)return null;
        // Show a bounded set of choices. Repeated labels cannot select a tile on behalf of the player.
        string choices=string.Join(", ",sites.OrderBy(x=>x.Index).Take(4).Select(x=>$"({x.X},{x.Y}) {x.Sight}"));
        string scope=sites.Count switch{1=>"1 match",>4=>$"{sites.Count} matches, first 4",_=>$"{sites.Count} matches"};
        string lookup=sites.Count==1?$"map_hex(x={sites[0].X},y={sites[0].Y})":"map_hex with the explored coordinates you want";
        return $"ERROR [DefinitionTypeMismatch] {name} labels a NaturalSite on your explored map. "+
            $"T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} ({scope}) {choices}. "+
            $"Use {lookup} for that tile's displayed terrain and BaseFIMS. "+
            "For a naturalWonder card, copy the NaturalWonder_ ID after NaturalWonder. No order sent.";
    }


    // Religion affinities and tenets use separate IDs. Only identify an affinity
    // actually listed for this viewer, never infer a tenet from the numeric suffix.
    private static string? ReligionAffinity(DefinitionInspectionRequestDto request,EmpireCompleteHumanView view)
    {
        string name=request.DefinitionName;
        if(!Safe(name) || request.ChoiceName!="" || request.ContextCityId!="" || request.ContextArmyId!="" ||
            request.ContextUnitId!="" || request.ContextTileIndex!=-1 || request.DurationTurns.HasValue ||
            view?.Meta is not {EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0,IsAlive:true,WorldSeed:null} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc==default ||
            view.UnavailableSections is not {Count:0} || !LiveSocietyReadout.Current(view) ||
            view.Religion is not {StateReligionIndex:>=0,CurrentTierIndex:int tier,Tenets:{Count:>0} rows} r ||
            tier<0 || tier>=r.MaxTenetTierIndex || r.NextTierFailureFlags!="None" ||
            r.AvailableReligionAffinityNames?.Where(id=>string.Equals(id,name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                is not [var affinity] || affinity!=name ||
            r.KnownReligions is not {Count:>0} known || known.Any(x=>x==null) ||
            known.Where(x=>x.ReligionIndex==r.StateReligionIndex).Take(2).ToArray() is not [{ReligionStatus:"Active"} own] ||
            own.LeaderEmpireIndex!=m.EmpireIndex || own.Tier!=tier ||
            r.TenetTiers is not {Count:>0} tiers || tiers.Any(x=>x==null) ||
            tiers.Where(x=>x.TierIndex==tier+1).Take(2).ToArray() is not [{CanChoose:true,FailureFlags:"None"}] ||
            rows.Any(t=>t==null || !Safe(t.DefinitionName) || string.Equals(t.DefinitionName,name,StringComparison.OrdinalIgnoreCase)) ||
            rows.Select(t=>t.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Count ||
            !ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet",view).IsAvailable)return null;
        var examples=rows.Where(t=>t.NextTenetCheckKnown==true && t.ChooseFailureFlags=="None" &&
            ActionAvailabilityEvaluator.IsTenetCandidate(t,tier+1) &&
            !r.AvailableReligionAffinityNames.Contains(t.DefinitionName,StringComparer.OrdinalIgnoreCase))
            .Select(t=>t.DefinitionName).Order(StringComparer.Ordinal).Take(3).ToArray();
        if(examples.Length==0)return null;
        return $"ERROR [DefinitionTypeMismatch] {name} is an optional religionAffinity ID in your T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} menu. "+
            $"For definitionType=\"tenet\", copy a tenet's definitionName from view_panel(tab=\"religion\"). "+
            $"Tier {tier+1} examples include {string.Join(", ",examples)}. No order sent.";
    }

    internal static string? AffinityLabel(DefinitionInspectionRequestDto request,EmpireCompleteHumanView view)
    {
        if(request.DefinitionType==DefinitionInspectionCodes.DefinitionTypeTenet)return ReligionAffinity(request,view);
        if (request.DefinitionType is not (DefinitionInspectionCodes.DefinitionTypeUnitAbility or DefinitionInspectionCodes.DefinitionTypeFactionTrait or
            DefinitionInspectionCodes.DefinitionTypeDiplomaticAbility) ||
            request.ContextArmyId!="" || request.ContextCityId!="" || request.ContextUnitId!="" ||
            request.ChoiceName!="" || request.ContextTileIndex!=-1 || request.DurationTurns.HasValue ||
            view?.Meta is not {} m || !m.IsAlive || m.WorldSeed.HasValue || m.Turn<1 || m.SandboxFrame<0 || m.EmpireIndex<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} ||
            view.EraAndCulture?.AffinityTargets is not {} set || !AffinityChoices.Scoped(view))return null;

        // The exact public action keys are shared across empires. A listed
        // action says nothing about an opponent or the requester's ability to
        // use it. Only the selected, scoped menu can supply current quotes.
        if(set.Ability!=request.DefinitionName){
            if(request.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeUnitAbility ||
                !SimulationOrderToolHandler.AffinityAbilityKeys.Contains(request.DefinitionName,StringComparer.Ordinal) ||
                !SimulationOrderToolHandler.AffinityAbilityKeys.Contains(set.Ability,StringComparer.Ordinal))return null;
            return $"ERROR [DefinitionTypeMismatch] {request.DefinitionName} is a use_affinity action key. "+
                $"Your T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} menu lists {set.Ability}. "+
                "Read view_panel(tab=\"cultures\") for current targets, costs and cooldowns. "+
                "The unitAbility lookup expects an engine unit ability ID. This lookup sent no order.";
        }

        string key=AffinityChoices.Param(set.Ability);
        string quote="";
        if(set.Ability==AffinityChoices.Cultural){
            var ready=set.Targets.Where(t=>AffinityChoices.Ready(t) && t.MoneyCost.HasValue &&
                t.CooldownTurns==0 && t.Annexing==null && t.ToggledOn==null)
                .OrderBy(t=>t.TargetId).ToArray();
            if(ready.Length>0){
                var shown=ready.Take(12).Select(q=>FormattableString.Invariant($"territoryId={q.TargetId} {q.MoneyCost:G29} Money")+
                    (CulturalActionGuide.Tooltip(view,q) is {Length:>0} tooltip?" ("+tooltip+")":""));
                quote=$" Ready with a quoted cost at T{m.Turn} F{m.SandboxFrame}: "+string.Join(", ",shown)+
                    (ready.Length>12?" (first 12)":"")+". These are alternatives sharing one cooldown.";
            }
        }
        return $"ERROR [DefinitionTypeMismatch] {set.Ability} is your empire affinity action. "+
            "Read view_panel(tab=\"cultures\") for current target eligibility, cost and cooldown."+
            CulturalActionGuide.Rules(view)+CulturalActionGuide.Readiness(view)+
            quote+$" use_affinity with {key} issues an order. This lookup sent no order.";
    }

    private static bool Safe(string? name) => name is {Length:>0 and <=100} &&
        name.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c));

    // Only orders examples already admitted by the caller. Never resolve a missing
    // identifier, search another city or claim that a similar ID is the requested one.
    internal static Func<string,int> SamplePriority(DefinitionInspectionRequestDto request,
        DefinitionInspectionDto error, EmpireCompleteHumanView view)
    {
        static int Keep(string _) => 0;
        static bool Word(string s) => s.Length > 0 && s.All(char.IsAsciiLetter);
        if (error.Succeeded || error.CacheHit || error.DefinitionName != request.DefinitionName ||
            error.FailureReason != DefinitionInspectionCodes.FailureReasonDefinitionNotFound ||
            (error.Message ?? "").StartsWith("AmbiguousDefinition", StringComparison.Ordinal) ||
            view.Meta is not { IsAlive:true, SeatObservationSequence:>0, WorldSeed:null } ||
            error.SandboxFrame != view.Meta.SandboxFrame || view.UnavailableSections is not {Count:0} ||
            request.ContextArmyId != "" || request.ContextUnitId != "" || request.ContextTileIndex != -1 ||
            request.ChoiceName != "" || request.DurationTurns.HasValue ||
            request.DefinitionName is not {Length:>0 and <=100} name) return Keep;
        var parts = name.Split('_');
        if (request.DefinitionType == DefinitionInspectionCodes.DefinitionTypeConstructible &&
            parts is [var kind, var token] && Word(kind) && Word(token))
            return id => id.Split('_').Contains(token, StringComparer.Ordinal) ? 2 :
                id.StartsWith(kind + "_", StringComparison.Ordinal) ? 1 : 0;
        if (request.DefinitionType == DefinitionInspectionCodes.DefinitionTypeUnit &&
            request.ContextCityId == "" && parts is ["LandUnit", var era, var group, var unit] &&
            era is ['E','r','a', >= '0' and <= '9'] && Word(group) && Word(unit))
        {
            var prefix = $"LandUnit_{era}_{group}_";
            return id => id.StartsWith(prefix, StringComparison.Ordinal) ? 1 : 0;
        }
        return Keep;
    }

    // The bridge can resolve a real unit definition and then find no matching current
    // instance in this army. Never convert that failure into a successful card.
    internal static string? UpgradeTargetFailure(DefinitionInspectionRequestDto request,DefinitionInspectionDto error,
        EmpireCompleteHumanView view)
    {
        if(request.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeUnit || request.ContextUnitId!="" ||
            request.ContextCityId!="" || request.ContextTileIndex!=-1 || request.ChoiceName!="" || request.DurationTurns.HasValue ||
            error.Succeeded || error.CacheHit || error.FailureReason!=DefinitionInspectionCodes.FailureReasonDefinitionNotFound ||
            error.DefinitionName!=request.DefinitionName || !PriorQueueRow.Identifier(request.DefinitionName) ||
            view?.Meta is not {IsAlive:true} meta || view.UnavailableSections?.Count!=0 || error.SandboxFrame!=meta.SandboxFrame ||
            !DefinitionInspectionSession.MatchesRequest(request,error,view) ||
            !ulong.TryParse(request.ContextArmyId,System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var id) || id==0 ||
            request.ContextArmyId!=id.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            FieldIdentity.Army(view,id) is not {} army || army.OwnerEmpireIndex!=meta.EmpireIndex ||
            army.OwnCondition?.OwnRosterVerified!=true || army.Units==null || army.Units.Count!=army.UnitsTotalCount)return null;
        UnitCompleteState? match=null;
        var roster=new List<string>();
        foreach(var u in army.Units){
            if(u?.UnitGuid is not ulong key || key==0 || !ViewerUnitFacts.TryLocate(view,key,out var owner,out var current) ||
                owner!=army || current!=u || !PriorQueueRow.Identifier(u.DefinitionName) ||
                string.Equals(u.DefinitionName,request.DefinitionName,StringComparison.OrdinalIgnoreCase))return null;
            if(roster.Count<6 && !roster.Contains(u.DefinitionName))roster.Add(u.DefinitionName);
            if(u.HasUpgrade!=true || u.UpgradeDefinitionName!=request.DefinitionName)continue;
            if(match!=null)return null;
            match=u;
        }
        if(match==null || error.Message!=$"Your army {request.ContextArmyId} contains no '{request.DefinitionName}' unit. Units in that army: {string.Join(", ",roster)}")return null;
        return $"ERROR [DefinitionNotFound]: Army {id} has no current unit of type {request.DefinitionName}. "+
            $"At F{meta.SandboxFrame}, unit {match.UnitGuid} is {match.DefinitionName}. Its listed upgrade target is {request.DefinitionName}.\n"+
            $"For the base card use inspect_definition(definitionType=\"unit\", definitionName=\"{request.DefinitionName}\") without contextArmyId or contextUnitId.\n"+
            $"For current instance effects use definitionName=\"{match.DefinitionName}\", contextArmyId=\"{id}\", contextUnitId=\"{match.UnitGuid}\". "+
            "Check the military panel for current upgrade eligibility. This read-only lookup sent no order.";
    }

    // A display label is a suggestion only. Let the next read select the exact
    // key published by this empire. Never retry or synthesize a section here.
    private static string AxisDirection(DefinitionInspectionRequestDto request,DefinitionInspectionDto error,
        EmpireCompleteHumanView view)
    {
        if(error.CacheHit || error.SandboxFrame!=view.Meta.SandboxFrame ||
            error.FailureReason!=DefinitionInspectionCodes.FailureReasonDefinitionNotFound ||
            error.DefinitionName!=request.DefinitionName || request.ChoiceName!="" ||
            request.ContextCityId!="" || request.ContextUnitId!="" || request.ContextArmyId!="" ||
            request.ContextTileIndex!=-1 || request.DurationTurns.HasValue ||
            (error.Message??"").StartsWith("AmbiguousDefinition",StringComparison.Ordinal) ||
            view.CultureAndCivics is not {AxesUnlocked:true,IdeologicalAxes:{Count:>0} axes} ||
            !Safe(request.DefinitionName))return "";
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IdeologicalAxisDto? candidate=null;
        foreach(var axis in axes)
        {
            if(axis==null || !LiveSocietyReadout.IsAxisKey(axis.AxisName) || !ids.Add(axis.AxisName) ||
                string.Equals(axis.AxisName,request.DefinitionName,StringComparison.OrdinalIgnoreCase))return "";
            // A mistyped prefix can match only the complete suffix of a visible key.
            // Never construct the suggested engine ID from the submitted string.
            bool prefix=request.DefinitionName.StartsWith("Ideology_",StringComparison.Ordinal) &&
                request.DefinitionName["Ideology_".Length..]==axis.AxisName["IdeologicalAxis_".Length..];
            if(!prefix && axis.LocalizedAxisName!=request.DefinitionName)continue;
            if(candidate!=null || !axis.IsActive)return "";
            candidate=axis;
        }
        return candidate==null?"":$"\nYour civics panel lists this axis as definitionName=\"{candidate.AxisName}\". "+
            "Use the exact key for the next lookup.";
    }

    public static string Hint(DefinitionInspectionRequestDto request,DefinitionInspectionDto error,
        EmpireCompleteHumanView view,string code)
    {
        if(code!="DefinitionNotFound" || error.Succeeded || !DefinitionInspectionSession.MatchesRequest(request,error,view) ||
            view.UnavailableSections?.Count!=0)return "";
        if(request.DefinitionType is DefinitionInspectionCodes.DefinitionTypeIdeology or DefinitionInspectionCodes.DefinitionTypeIdeologySection)
            return AxisDirection(request,error,view);
        if(request.DefinitionType==DefinitionInspectionCodes.DefinitionTypeDiplomacy &&
            request.DefinitionName=="Alliance" && request.ChoiceName=="" && request.ContextCityId=="" &&
            request.ContextArmyId=="" && request.ContextUnitId=="" && request.ContextTileIndex==-1 &&
            !request.DurationTurns.HasValue && !error.CacheHit && error.DefinitionName==request.DefinitionName &&
            error.SandboxFrame==view.Meta.SandboxFrame &&
            error.FailureReason==DefinitionInspectionCodes.FailureReasonDefinitionNotFound &&
            !(error.Message??"").StartsWith("AmbiguousDefinition",StringComparison.Ordinal))
            return PendingAgreementLevel.AllianceContext(view);
        if(request.DefinitionType==DefinitionInspectionCodes.DefinitionTypeStatus){
            if(request.ContextArmyId!="" || request.ContextCityId!="" || request.ContextUnitId!="" ||
                request.ChoiceName!="" || request.ContextTileIndex!=-1 || request.DurationTurns.HasValue ||
                error.CacheHit || error.DefinitionName!=request.DefinitionName || error.SandboxFrame!=view.Meta.SandboxFrame ||
                error.FailureReason!=DefinitionInspectionCodes.FailureReasonDefinitionNotFound ||
                (error.Message??"").StartsWith("AmbiguousDefinition",StringComparison.Ordinal))return "";
            var parts=request.DefinitionName.Split('_');
            if(parts is not ["Status","City" or "Settlement" or "Empire",var mode])return "";
            string ability=mode switch{
                "ScienceMode"=>AffinityChoices.Scientist,"IndustryMode"=>AffinityChoices.Builder,_=>""};
            var line=InspectionAndMetaToolHandler.ModeFromCulture(view,view.Meta.EmpireIndex,view.Meta.Turn,ability);
            return line==""?"":"\nFor this city mode, use view_panel(tab=\"cultures\"). "+
                "The following rows describe your visible culture action. The status lookup failed and sent no order."+line;
        }
        if(request.DefinitionType==DefinitionInspectionCodes.DefinitionTypeEra)
        {
            var era=view.EraAndCulture;
            string id=Safe(era?.CurrentEraName) ? $" Current Era ID: {era!.CurrentEraName}." : "";
            return "\nUse the era definition for an era card."+id+
                " For star objectives and Fame awards use view_panel(tab=\"cultures\",targetId=\"stars\").";
        }
        if(request.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeUnit || view.Military?.OwnArmies==null)return "";
        var own=new HashSet<string>(StringComparer.Ordinal);
        foreach(var a in view.Military.OwnArmies)
        {
            if(a==null || FieldIdentity.Army(view,a.ArmyGuid)!=a || a.OwnCondition?.OwnRosterVerified!=true ||
                a.Units==null || a.Units.Count!=a.UnitsTotalCount)continue;
            foreach(var u in a.Units)
                if(u!=null && Safe(u.DefinitionName) && u.UnitGuid is ulong guid && guid!=0 &&
                    ViewerUnitFacts.TryLocate(view,guid,out var owner,out var unit) && owner==a && unit==u)
                    own.Add(u.DefinitionName);
        }
        var priority=SamplePriority(request,error,view);
        string examples=own.Count==0?"":$" Your verified unit types at F{view.Meta.SandboxFrame} include "+
            string.Join(", ",own.Order(StringComparer.Ordinal).OrderByDescending(priority).Take(5))+".";
        return "\nInspect exact IDs from your military or city unit menu."+examples+
            " A battle actor alone does not reveal an opposing unit type. Inspect battle:<battleId>:roster for known units.";
    }
}
