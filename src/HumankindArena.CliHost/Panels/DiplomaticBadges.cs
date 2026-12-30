using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string ReputationLine(EmpireCompleteHumanView view, MajorDiplomaticRelationDto? peer=null, bool compact=false)
    {
        var info=peer==null ? view.Diplomacy?.OwnReputation : peer.PublicReputation;
        if (info==null || !info.Scoped(view.Meta,peer))return "";
        string text=string.Join(", ",info.Badges.Select(b=>b.Name+" Lv"+b.Level+
            (b.RemainingTurns is int n && n >= 0 ? (n == int.MaxValue ? " (permanent)" : $" ({n} turns left)") : "")));
        if (text.Length==0 && compact)return "";
        return (peer==null ? "- Your diplomatic badges · " : "- Public diplomatic badges · ")+
            (text.Length==0?"none active":text);
    }
}
