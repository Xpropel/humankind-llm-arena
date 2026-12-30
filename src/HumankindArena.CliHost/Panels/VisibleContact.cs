using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Only the viewer's already filtered army rows contribute. The list can be
    // capped. Empty rows cannot establish a total of zero for a visible army.
    internal static bool KnownForeignUnitTotal(ArmyCompleteState? army) =>
        army is { UnitsTotalCount: > 0 } && (army.Units == null || army.Units.Count <= army.UnitsTotalCount);

    private static string ContactUnitCount(ArmyCompleteState contact, bool compact = false)
    {
        bool known = KnownForeignUnitTotal(contact);
        if (compact && contact.Units is { } list)
        {
            if (!known) return list.Count == 0 ? "?" : FormattableString.Invariant($"{list.Count}/?");
            if (list.Count < contact.UnitsTotalCount)
                return FormattableString.Invariant($"{list.Count}/{contact.UnitsTotalCount}");
        }
        if (!known)
            return contact.Units is { Count: > 0 } rows
                ? FormattableString.Invariant($"unknown (observed={rows.Count})") : "unknown";
        int total = contact.UnitsTotalCount;
        if (contact.Units == null) return FormattableString.Invariant($"{total} (roster unavailable)");
        return total == contact.Units.Count ? total.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : FormattableString.Invariant($"{total} (observed={contact.Units.Count}/{total})");
    }

    // A number from the public contact list is also used as targetArmyId.
    // Never pass a contact through the own-army roster or movement formatter.
    private static string? VisibleContact(EmpireCompleteHumanView view,ulong id)
    {
        if(id==0 || view?.Meta is not {EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,IsAlive:true} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            view.UnavailableSections is not {Count:0} || view.Military?.OwnArmies==null ||
            view.Military.OwnArmies.Any(a=>a==null || a.ArmyGuid==id) ||
            view.Military.VisibleForeignArmies?.Where(a=>a?.ArmyGuid==id).Take(2).ToArray() is not [var contact] ||
            contact.OwnerEmpireIndex<0 || contact.OwnerEmpireIndex==m.EmpireIndex || view.Map?.HexTilesIncluded!=true ||
            view.Map.ExploredHexTiles==null || view.Map.ExploredHexTiles.Any(h=>h==null))return null;
        var hits=view.Map.ExploredHexTiles.Where(h=>h.TileIndex==contact.TileIndex ||
            h.Column==contact.Column && h.Row==contact.Row || h.VisibleArmyGuid==id).Take(2).ToArray();
        if(hits is not [var cell] || cell.Column!=contact.Column || cell.Row!=contact.Row ||
            contact.TerritoryIndex!=cell.TerritoryIndex || cell.VisibleArmyGuid!=id ||
            !ReferenceEquals(contact,FieldIdentity.VisibleForeignArmy(view,cell.TileIndex)))return null;
        var owner=OfficialEnglishLocalization.FormatEmpireActorLabel(view,contact.OwnerEmpireIndex);
        return $"Visible foreign army targetId={id} at ({cell.Column},{cell.Row}) | Owner={owner} | Units={ContactUnitCount(contact)} | T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}. "+
            $"This is a contact. When an action offers targetArmyId use {id} there. Select your own army for armyId. "+
            "Recheck visibility and the current action before issuing an order.";
    }
}
