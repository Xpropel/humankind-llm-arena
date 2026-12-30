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
    private string? version;
    private int lastFrame;
    private long? lastSeatObservation;
    private readonly HashSet<int> awaitingRead=new();
    private readonly HashSet<int> firstPartial=new();

    private static IEnumerable<Offer> Visible(EmpireCompleteHumanView view)
    {
        int me=view.Meta.EmpireIndex;
        if (view.Diplomacy?.SurrenderPropositions==null)yield break;
        foreach (var x in view.Diplomacy.SurrenderPropositions)
        {
            if (x==null || !DiplomaticViewerRules.CanReadSurrender(me,x.WinnerEmpireIndex,x.LoserEmpireIndex,x.EmpireToFill,x.Status))
                continue;
            int other=x.WinnerEmpireIndex==me?x.LoserEmpireIndex:x.WinnerEmpireIndex;
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta,other))continue;
            string next=DemandIdentity.ActiveList(view.Meta) && SurrenderSelection.IsDraft(x) && x.ReceivesEdits==false?
                $"Your {(SurrenderSelection.ForceSlot(x)?"force":"propose")} draft is read-only while another slot is active.":
                SurrenderSelection.IsDraft(x)?$"Your {(SurrenderSelection.ForceSlot(x)?"force":"propose")} draft is open. Review your terms before editing or submitting.":
                x.Status=="WaitingForValidation"?"Submitted. Await the result.":
                SurrenderSelection.ReplyEmpire(x) is not int actor?"No reply direction confirmed. Review diplomacy.":
                actor==me?"Inspect the incoming terms and check the available replies.":
                "Terms submitted. Await a response.";
            string review=!DemandIdentity.ActiveList(view.Meta) || SurrenderDecision.HasUnambiguousTerms(x)
                ? SurrenderSelection.Review(x) : "";
            yield return new(other,x.Status,review,next,x.EditorSlot??"");
        }
    }

    private static (int,string,string,int) Scope(EmpireCompleteHumanView v)=>
        (v.Meta.EmpireIndex,v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn);

    public void Seed(EmpireCompleteHumanView view)
    {
        scope=Scope(view);
        version=view.Meta.BridgeVersion;
        lastFrame=view.Meta.SandboxFrame;
        lastSeatObservation=view.Meta.SeatObservationSequence;
        awaitingRead.Clear();
        firstPartial.Clear();
        var visible=Visible(view).ToArray();
        if (DemandIdentity.ActiveList(view.Meta))
            foreach (var g in visible.GroupBy(x=>x.Peer))
                if (!Complete(view,g.Key,g.ToArray()))firstPartial.Add(g.Key);
        terms=visible.GroupBy(x=>x.Key).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        control=OccupationReading.Status(view);
    }

    // A partial read can omit just one negotiation while the rest of the panel is available.
    // Never retire that peer's last readable task on the strength of an empty projection.
    private static bool Complete(EmpireCompleteHumanView v,int peer,Offer[] rows)
    {
        var rel=v.Diplomacy?.MajorRelations?.Where(r=>r?.OtherEmpireIndex==peer).ToArray();
        if (v.Diplomacy?.SurrenderPropositions==null || rel is not {Length:1} ||
            !DiplomaticViewerRules.ConflictVisible(v.Meta,rel[0]) ||
            rows.Any(x=>x.Token.Length==0) || rows.Select(x=>x.Key).Distinct().Count()!=rows.Length)return false;
        var r=rel[0];var c=r.Conflict!;
        if (v.Meta.MandatoryTurnBlockers?.Any(b=>b?.Category=="SurrenderTerms" &&
            b.ReferenceId==peer.ToString(System.Globalization.CultureInfo.InvariantCulture))==true &&
            !rows.Any(x=>x.Slot=="ForcedOtherToSurrenderProposition" && x.Status is "Draft" or "None"))
            return false;
        if (r.IsAtWar==false)
            return rows.Length==0 && c.RelationState is not (null or "" or "Unknown" or "War") &&
                c.EffectiveState is not (null or "" or "Unknown" or "War") && r.DiplomaticState==c.RelationState;
        if (r.IsAtWar!=true || c.RelationState!="War" || c.EffectiveState!="War" ||
            r.DiplomaticState!="War" || c.SurrenderSlotsRead!=true)return false;
        return rows.All(x=>x.Status is "Proposed" or "Countered" or "WaitingForValidation" ||
            x.Slot is "CurrentSurrenderToOtherProposition" or "ForcedOtherToSurrenderProposition");
    }

    public void Update(EmpireCompleteHumanView v,List<string> alerts)
    {
        if (Scope(v)!=scope || v.UnavailableSections.Count>0 || !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion))
            return;
        bool live=DemandIdentity.ActiveList(v.Meta);
        if (v.Meta.BridgeVersion!=version || live && (v.Meta.SandboxFrame<lastFrame ||
            v.Meta.SeatObservationSequence is long stamp && lastSeatObservation is long prior && stamp<prior))
            return;
        var next=Visible(v).ToArray();
        var hold=new HashSet<int>();
        var recovered=new HashSet<int>();
        if (!live && next.Select(x=>x.Key).Distinct().Count()!=next.Length)return;
        if (live)
        {
            lastFrame=v.Meta.SandboxFrame;
            lastSeatObservation=v.Meta.SeatObservationSequence ?? lastSeatObservation;
            var peers=terms.Values.Select(x=>x.Peer).Concat(next.Select(x=>x.Peer)).Concat(awaitingRead).Concat(firstPartial).Distinct().ToArray();
            foreach (int peer in peers)
            {
                bool seededPartial=firstPartial.Remove(peer);
                if (!DiplomaticViewerRules.KnowsMajor(v.Meta,peer)){awaitingRead.Remove(peer);continue;}
                if (Complete(v,peer,next.Where(x=>x.Peer==peer).ToArray()))
                {
                    if (awaitingRead.Remove(peer) || seededPartial)recovered.Add(peer);
                    continue;
                }
                hold.Add(peer);
                if (awaitingRead.Add(peer))
                    alerts.Add($"- [Surrender with E{peer}] Current terms are not fully verified. Do not retry or assume the previous task ended. "+
                        $"Refresh view_panel(tab=\"diplomacy\",targetId=\"{peer}\") before deciding.");
            }
            next=next.Where(x=>!hold.Contains(x.Peer)).Concat(terms.Values.Where(x=>hold.Contains(x.Peer))).ToArray();
        }
        foreach (var old in terms.Values)
        {
            if (next.Any(row=>row.Key==old.Key) || !DiplomaticViewerRules.KnowsMajor(v.Meta,old.Peer))continue;
            if (live && next.Any(row=>row.Peer==old.Peer))
            {
                string label=old.Slot switch {
                    "CurrentSurrenderToOtherProposition"=>"voluntary draft",
                    "ForcedOtherToSurrenderProposition"=>"forced draft",
                    _=>"offer"};
                alerts.Add($"- [Surrender changed with E{old.Peer}] The earlier {label} is no longer open. "+
                    "Another item remains. Check current mandatory decisions and refresh diplomacy before acting.");
                continue;
            }
            string text=old.Status is "Draft" or "None"?"Your earlier draft is no longer open. The old draft task has ended.":
                "The previous offer is no longer visible. Its disappearance alone does not confirm a settlement.";
            alerts.Add($"- [Surrender changed with E{old.Peer}] {text} Ignore its earlier mandatory prompt. "+
                "Do not retry the old action. Check current diplomacy for any new decision.");
        }
        foreach (var row in next)
            if (recovered.Contains(row.Peer) || !terms.TryGetValue(row.Key,out var old) || row.Token!=old.Token)
                alerts.Add($"- [Surrender changed with E{row.Peer}] {row.Next} Refresh view_panel(tab=\"diplomacy\",targetId=\"{row.Peer}\").");
        terms=next.ToDictionary(r=>r.Key);
        string now=OccupationReading.Status(v);
        if (now!=control && (now!="" || control!="") && v.Economy.CityCounts!=null)
            alerts.Add("- [City control changed] "+(now!=""?now:"No occupations currently reported. Refresh the cities panel."));
        control=now;
    }
}
