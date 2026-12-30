using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Per player, per turn. Compare only terms this recipient can still see.</summary>
internal sealed class NegotiationUpdates
{
    private sealed record Offer(int Peer,string Status,string Token,string Next,string Slot)
    {
        internal (int Peer,string Slot) Key => (Peer,Slot);
    }
    private Dictionary<(int Peer,string Slot),Offer> terms=new();
    private (int me,string game,string load,int turn) scope;
    private string? control;

    private static IEnumerable<Offer> Visible(EmpireCompleteHumanView view)
    {
        int me=view.Meta.EmpireIndex;
        foreach (var x in view.Diplomacy.SurrenderPropositions)
        {
            if (x==null || !DiplomaticViewerRules.CanReadSurrender(me,x.WinnerEmpireIndex,x.LoserEmpireIndex,x.EmpireToFill,x.Status))
                continue;
            int other=x.WinnerEmpireIndex==me?x.LoserEmpireIndex:x.WinnerEmpireIndex;
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta,other))continue;
            string next=SurrenderSelection.IsDraft(x)?$"Your {(SurrenderSelection.ForceSlot(x)?"force":"propose")} draft is open. Review your terms before editing or submitting.":
                x.Status=="WaitingForValidation"?"Submitted. Await the result.":
                SurrenderSelection.ReplyEmpire(x) is not int actor?"No reply direction confirmed. Review diplomacy.":
                actor==me?"Inspect the incoming terms and check the available replies.":
                "Terms submitted. Await a response.";
            yield return new(other,x.Status,SurrenderSelection.Review(x),next,x.EditorSlot??"");
        }
    }

    private static (int,string,string,int) Scope(EmpireCompleteHumanView v)=>
        (v.Meta.EmpireIndex,v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn);

    public void Seed(EmpireCompleteHumanView view)
    {
        scope=Scope(view);
        terms=Visible(view).GroupBy(x=>x.Key).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        control=OccupationReading.Status(view);
    }

    public void Update(EmpireCompleteHumanView v,List<string> alerts)
    {
        if (Scope(v)!=scope || v.UnavailableSections.Count>0 || !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion))
            return;
        var next=Visible(v).ToArray();
        if (next.Select(x=>x.Key).Distinct().Count()!=next.Length)return;
        foreach (var old in terms.Values)
        {
            if (next.Any(row=>row.Key==old.Key) || !DiplomaticViewerRules.KnowsMajor(v.Meta,old.Peer))continue;
            string text=old.Status is "Draft" or "None"?"Your earlier draft is no longer open. The old draft task has ended.":
                "The previous offer is no longer visible. Its disappearance alone does not confirm a settlement.";
            alerts.Add($"- [Surrender changed with E{old.Peer}] {text} Ignore its earlier mandatory prompt. "+
                "Do not retry the old action. Check current diplomacy for any new decision.");
        }
        foreach (var row in next)
            if (!terms.TryGetValue(row.Key,out var old) || row.Token!=old.Token)
                alerts.Add($"- [Surrender changed with E{row.Peer}] {row.Next} Refresh view_panel(tab=\"diplomacy\",targetId=\"{row.Peer}\").");
        terms=next.ToDictionary(r=>r.Key);
        string now=OccupationReading.Status(v);
        if (now!=control && (now!="" || control!="") && v.Economy.CityCounts!=null)
            alerts.Add("- [City control changed] "+(now!=""?now:"No occupations currently reported. Refresh the cities panel."));
        control=now;
    }
}
