using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;
public static partial class EnginePanelInspector
{
    // Accept only the two warning shapes produced by FillBattleReportUnits in this
    // participant report. A missing visibility read short-circuits detection too.
    // Never echo free-form warnings or infer a target from their presence/absence.
    public static string BattleContactQuality(EmpireCompleteHumanView view, BattleCompleteState battle)
    {
        const string visibility = "Battle visibility unavailable. Opponent contacts are withheld.";
        const string detection = "Battle detection unavailable. Stealth contacts may be omitted.";
        if (view?.Meta is not { IsAlive:true, WorldSeed:null, SandboxFrame:>=0, Turn:>=0, SeatObservationSequence:>0 } m ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not { Count:0 } || view.Map?.HexTilesIncluded!=true ||
            battle?.BattleState!="ContenderRound" || battle.NativeBattleIndex.HasValue ||
            !ReferenceEquals(TacticalRules.Find(view,battle.BattleGuid),battle) ||
            battle.ViewerBattleSlot is not int slot || slot<0 || slot>=view.Military.ActiveBattles.Count ||
            !ReferenceEquals(view.Military.ActiveBattles[slot],battle) ||
            !BattleCellVisibility.Current(battle,m.EmpireIndex) || !TacticalRules.IsOurPhase(battle,m.EmpireIndex) ||
            battle.Report.Warnings is not { Count:1 or 2 } w ||
            battle.Report.Units is not { Count:>0 } units ||
            !units.Exists(u=>u?.EmpireIndex==m.EmpireIndex && u.BattleUnitGuid!=0 && u.IsVisibleToViewer))
            return "";
        if (w is [detection])
            return "Battle detection reading unavailable. The visible contact list may be incomplete.";
        if (w is [visibility,detection] && battle.ViewerTurn.BattleSightOnly is { Count:0 } &&
            battle.ViewerTurn.BattleSightCapturePoints==null && units.TrueForAll(u=>u?.EmpireIndex==m.EmpireIndex) &&
            battle.BattleUnits?.TrueForAll(u=>u?.EmpireIndex==m.EmpireIndex)==true)
            return "Battle visibility reading unavailable. Opposing unit positions remain unknown.";
        return "";
    }

    public static string BattleContacts(EmpireCompleteHumanView view,BattleCompleteState battle)
    {
        if (battle?.ViewerTurn?.EmpireIndex!=view.Meta.EmpireIndex || battle?.BattleState!="ContenderRound")return "";
        var contacts=TacticalRules.VisibleOpponents(view,battle)
            .OrderBy(u=>u.TileIndex).Select(u=>$"{V065FollowupRenderFacts.FormatBattleReportActorLabel(view, u.EmpireIndex)} ({u.Column},{u.Row})").ToArray();
        if (contacts.Length>0 && !TacticalRules.IsOurPhase(battle,view.Meta.EmpireIndex))
        {
            string panel=ReferenceEquals(TacticalRules.Find(view,battle.BattleGuid),battle)
                ? $"battle:{battle.BattleGuid}:roster" : "the military panel";
            return "Currently visible opposing unit cells "+string.Join(", ",contacts)+
                $". Unit previews require your side's input. Check {panel} for current controls.";
        }
        string quality=BattleContactQuality(view,battle);
        return (quality.Length==0 ? "" : quality+" ") + (contacts.Length==0 ? "No opposing unit is confirmed visible in this battle. Opposing units still deployed: unknown. Siege strength and world armies do not establish who is on the tactical field. Positions beyond sight are unknown (prior damage does not keep a defeated, retreated, or unseen/stealthed enemy visible; refresh battle:"+battle.BattleGuid+":targets after unit turns)."
            : "Currently visible opposing unit cells "+string.Join(", ",contacts)+". Read battle:"+battle.BattleGuid+
                ":attacks:<x>:<y> for your actors against one contact or battle:"+battle.BattleGuid+
                ":unit:<own battleUnitId>:targets for legal attack previews. Check additional pages if listed.");
    }

    // EntryAvailable is read for a participant. It is not an order verdict for each member.
    // Name a state at position 1 only when this same, complete player queue and report agree.
    private static bool ReserveFrontShown(EmpireCompleteHumanView view,BattleCompleteState b,ReserveQueue queue)
    {
        var m=view.Meta;
        if (m.BridgeVersion!="0.6.20" || !m.IsAlive || m.WorldSeed!=null || m.EmpireGuid==0 ||
            m.Turn<1 || m.SandboxFrame<0 || m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires || view.UnavailableSections is not {Count:0} ||
            b.NativeBattleIndex!=null || b.ViewerBattleSlot is not int slot || slot<0 ||
            view.Military.ActiveBattles is not {} battles || slot>=battles.Count || !ReferenceEquals(battles[slot],b) ||
            battles.Count(other=>other?.ViewerBattleSlot==slot)!=1 ||
            !ReferenceEquals(TacticalRules.Find(view,b.BattleGuid),b) || b.BattleState!="ContenderRound" ||
            !DeploymentEndChecks.OwnParticipant(b,m.EmpireIndex) || !BattleCellVisibility.Current(b,m.EmpireIndex) ||
            !TacticalRules.IsOurPhase(b,m.EmpireIndex) || b.ViewerTurn.OwnReserveQueuesComplete!=true ||
            b.Report.Warnings is not {Count:0} || b.Report.Units is not {Count:>0} rows ||
            queue.Units.Count<2 || queue.EntryAvailable!=true) return false;

        foreach (ulong id in queue.Units)
        {
            if (rows.Where(r=>r?.BattleUnitGuid==id).Take(2).ToArray() is not [var row] ||
                row.EmpireIndex!=m.EmpireIndex || !row.IsVisibleToViewer || row.IsDead || !row.IsUndeployed ||
                row.UnitGuid==0 || rows.Count(r=>r?.EmpireIndex==m.EmpireIndex && r.UnitGuid==row.UnitGuid)!=1 ||
                row.BattleUnitState!=(id==queue.Units[0]?"Deploying":"Reserve")) return false;
        }
        return true;
    }

    private static void AppendOwnBattleRoster(StringBuilder text,EmpireCompleteHumanView view,BattleCompleteState b)
    {
        if (b.Report?.Available!=true || b.Report.Units==null ||
            !BattlePhase.ReportRoundMatches(b.BattleState,b.Report.SimulationBattleState,b.Report.RoundCount,b.CurrentRound))return;
        int seat=view.Meta.EmpireIndex;
        var own=b.Report.Units.Where(u=>u.EmpireIndex==seat && u.BattleUnitGuid!=0 && u.IsVisibleToViewer).ToList();
        string Coord(BattleReportUnitDto u)=>u.TileIndex>=0 && u.Row>=0 && u.Column>=0 && !u.IsUndeployed ?
            $"@({u.Column},{u.Row})":"";
        void List(string label,IEnumerable<BattleReportUnitDto> rows)
        {
            var units=rows.OrderBy(u=>u.BattleUnitGuid).Select(u=>$"{u.BattleUnitGuid}{Coord(u)}").ToArray();
            if (units.Length>0)text.AppendLine($"{label} "+string.Join(" ",units));
        }
        string targets=BattleContacts(view,b);
        if (targets.Length>0)text.AppendLine(targets);
        text.AppendLine($"Own battleUnitId list for E{seat}. These positions are friendly.");
        if (b.ViewerTurn.OwnReserveQueuesComplete==false)
            text.AppendLine("Own reserve queues are incomplete. Unlisted entries are unknown.");
        if (ReserveQueueChecks.Valid(b,seat))
        {
            foreach(var queue in b.ViewerTurn.OwnReserves)
            {
                var items=queue.Units.Select((id,n)=>$"{n+1}={id}");
                bool grouped=view.Meta.BridgeVersion=="0.6.20" && queue.Units.Count>1;
                string front=grouped && ReserveFrontShown(view,b,queue) ? " Position 1 shows Deploying." : "";
                text.AppendLine("Own reserve queue (position=battleUnitId) "+string.Join("  ",items)+
                    ". Entry available="+(queue.EntryAvailable?.ToString()??"unknown")+
                    (grouped && queue.EntryAvailable==true ? " (queue check only)." : ".")+front);
                if (queue.Units.Count>1 && queue.Reorderable.Count>0 && TacticalRules.IsOurPhase(b,seat))
                    text.AppendLine($"Move one of [{string.Join(",",queue.Reorderable)}] with reorder_reserve, battleUnitId and "+
                        (grouped?"a different ":"")+$"position 1..{queue.Units.Count}. Read back before deploying.");
            }
        }
        if (TacticalRules.IsOurPhase(b,seat))
        {
            List("Can attack (check the target first)",own.Where(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Attack)));
            if (b.BattleState=="ContenderRound" && own.Any(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Attack)))
                text.AppendLine("Can attack means selectable. MovementRatio=1 is full. Even adjacent or reachable targets need a cursor check.");
            List("Can target fortified districts (verify with the cursor)",own.Where(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Breach)));
            List("Can move or reposition",own.Where(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Move) &&
                DeploymentMenu.Missing(view,b,u.TileIndex)==null));
            List(view.Meta.BridgeVersion=="0.6.20" && b.ViewerTurn.OwnReserves?.Any(q=>q is {EntryAvailable:true,Units.Count:>1})==true
                ? "Reserve candidates sorted by ID (game checks each unit)" : "Reserve candidates (entry subject to the game)",
                own.Where(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Deploy)));
            if (b.BattleState=="ContenderRound")
            {
                // Explain the existing marker format without querying or enumerating unknown contacts.
                text.AppendLine("`unknown:` in VisibleUnits means owner unconfirmed. A marker alone cannot confirm an attack.");
                if (b.ViewerTurn is {OwnContenderVerified:true, CanRetreatNow:false} &&
                    (seat==b.AttackerEmpireIndex || seat==b.DefenderEmpireIndex))
                    text.AppendLine("Retreat is unavailable now.");
                if (own.Any(u=>BattleMoveInspection.Actor(view,seat,view.Meta.Turn,b.BattleGuid,u.BattleUnitGuid)))
                    text.AppendLine($"Check moves via targetId=\"battle:{b.BattleGuid}:unit:<battleUnitId>:moves\". Sight and range alone cannot confirm a move.");
                List("Already finished",own.Where(u=>u.ViewerTurn?.IsTurnFinished==true && !u.IsDead));
                text.AppendLine($"You can end this side's round directly with battle_command(battleId=\"{b.BattleGuid}\",action=\"end_round\").");
            }
        }
        else
        {
            if (b.BattleState=="Confirmation")
            {
                bool done=IsViewerBattleConfirmationReady(b,seat);
                text.AppendLine(done?"Your confirmation has been recorded. No further confirmation needed. Continue other empire decisions.":
                    MandatoryDecisionService.BattleRequiresViewerCommandNow(view,b)
                        ? "Choose a battle response. No unit orders during Confirmation."
                        : "No outstanding confirmation is established for this seat. Check current options before issuing a response.");
            }
            if (b.BattleState=="ContenderRound")text.AppendLine("No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.");
            if (b.BattleState=="ContenderRoundAcknowledge")text.AppendLine("Round handover: the Attacker acts first each round (starting at Round 0 immediately after Deployment). ContenderRoundAcknowledge is the automatic transition after the acting side's round resolved — compare Own units and Lost below; no acknowledge command is needed. Wait for ContenderRound with ActingSide=own before issuing tactical orders.");
            List("Own units",own.Where(u=>!u.IsDead));
        }
        List("Lost",own.Where(u=>u.IsDead));
    }
}
