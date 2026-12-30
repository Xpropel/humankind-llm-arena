using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    private static string RepeatableUnlockHint(DefinitionInspectionDto dto,EmpireCompleteHumanView? view)
    {
        string id=dto.DefinitionName??"";
        if (dto.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeConstructible ||
            !Regex.IsMatch(id,@"\ARepeatable_[A-Za-z0-9_]{1,96}\z",RegexOptions.CultureInvariant) ||
            view?.Meta==null || !view.Meta.IsAlive || view.Meta.EmpireIndex<0 || view.Meta.WorldSeed.HasValue ||
            view.UnavailableSections==null || view.UnavailableSections.Count!=0 ||
            view.Technology?.AllTechnologies is not {} tree || view.Settlements==null ||
            view.Settlements.Count==0 || view.Settlements.Any(c=>c?.AvailableConstructions==null ||
                c.AvailableConstructions.Any(x=>x==null || x.DefinitionName==id)))return "";
        var matching=tree.Where(t=>t?.NativeUnlocks?.Any(u=>u?.UnlockElementName==id)==true).Take(2).ToArray();
        if (matching is not [var technology] || technology.State!="LockedByTechnology" ||
            !Regex.IsMatch(technology.DefinitionName??"",@"\ATechnology_[A-Za-z0-9_]{1,96}\z",RegexOptions.CultureInvariant) ||
            technology.NativeUnlocks.Where(u=>u?.UnlockElementName==id).ToArray() is not [{UnlockType:"Constructible"}] ||
            technology.UnlockedConstructibles?.Count(n=>n==id)!=1)return "";
        return $"your research panel lists this constructible under `{technology.DefinitionName}` (LockedByTechnology). "+
            "It is absent from your current city construction lists. The unlock entry gives no verified yield. "+
            $"Review `view_panel(tab=\"research\",targetId=\"{technology.DefinitionName}\")`.";
    }
}
