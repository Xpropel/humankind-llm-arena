using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Native selection resolves the unit in the chosen formation.
    private static string? SettlerSelectionIssue(EmpireCompleteHumanView v, ArmyCompleteState army,
        Dictionary<string,string> p,bool atOrigin)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("unitGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var unit) ||
            unit==0 || army.OwnCondition?.OwnRosterVerified!=true || FormationRoster.Select(v,false,army.ArmyGuid) is not {} roster ||
            army.UnitsTotalCount!=roster.Units.Length || !roster.Units.Contains(unit) ||
            v.Military.OwnArmies.Any(a=>a!=army && a?.Units?.Any(u=>u?.UnitGuid==unit)==true))
            return "ERROR [SelectSettler] No order sent. Recheck the selected army and one member. An army tag does not identify the settler unit.";
        if (!atOrigin)return null;

        var m=v.Meta;
        long cells=(long)m.WorldWidth*m.WorldHeight;
        if (!m.IsAlive || m.WorldSeed.HasValue || m.SandboxFrame<0 || m.SeatObservationSequence is not >0 ||
            m.CapturedAtUtc==default || m.Turn<=0 || m.WorldWidth<=0 || m.WorldHeight<=0 || cells>int.MaxValue ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
            target<0 || target>=cells || army.Column!=roster.Tile%m.WorldWidth || army.Row!=roster.Tile/m.WorldWidth ||
            v.UnavailableSections is not {Count:0} || target==roster.Tile)return null;

        return FormattableString.Invariant($"ERROR [InvalidParameters] No order sent. F{m.SandboxFrame} army {army.ArmyGuid} is at ({army.Column},{army.Row}). settler_found requires this current tile. Recheck the selected unit. No movement is implied.");
    }
}
