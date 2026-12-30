using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Text;

namespace HumankindArena.Orchestrator;

// Keep the opening readout small. Only observed player values enter the text.
// Audit field identifiers and hashes stay out of the messages sent to the model.
internal static class PlayerDecisionReadout
{
    internal static string Render(EmpireCompleteHumanView v,int seat,int turn)
    {
        if (v?.Meta is not {} m || seat!=m.EmpireIndex || turn!=m.Turn || !m.IsAlive ||
            m.SandboxFrame<0 || v.UnavailableSections?.Count!=0) return "";
        var lines=new List<string>();
        var battles=v.Military?.ActiveBattles;
        if (battles!=null)
        foreach (var b in battles)
        {
            if (b==null || b.BattleGuid==0 || b.IsFinished || !TacticalGuard.Participant(b,seat) ||
                b.ViewerTurn?.EmpireIndex!=seat || b.ViewerTurn.OwnContenderVerified!=true ||
                b.ViewerTurn.BattleState!=b.BattleState || string.IsNullOrWhiteSpace(b.BattleState) ||
                !b.BattleState.All(char.IsAsciiLetterOrDigit) ||
                battles.Count(x=>x?.BattleGuid==b.BattleGuid)!=1) continue;
            lines.Add($"Battle {b.BattleGuid} phase {b.BattleState}.");
        }
        foreach (var home in OccupiedCenterReadout.ForPlayer(v,seat,turn))
        {
            lines.Add(home.Fact);
            lines.Add($"Check the visible center with map_hex(x={home.X}, y={home.Y}, radius=0).");
        }
        if (v.Settlements!=null)
        foreach(var city in v.Settlements)
        {
            if (city==null || city.Status!="City" || city.SettlementGuid==0 ||
                v.Settlements.Count(x=>x?.SettlementGuid==city.SettlementGuid)!=1)continue;
            if (OccupationReading.Captured(city))
                lines.Add($"Captured city {city.SettlementGuid} production {(city.IsAbleToProduce?"enabled":"unavailable")}.");
            if (city.DepositDevelopmentOptions==null || v.Map?.HexTilesIncluded!=true ||
                v.Map.ExploredTerritories==null || city.DepositDevelopmentOptions.Any(d=>d==null))continue;
            foreach (var d in city.DepositDevelopmentOptions)
            {
                if (DepositPermission.Read(city,d).Influence is not bool can || d.AlreadyExtracted==true ||
                    FieldIdentity.Visible(v,d.TileIndex)==null || !ActionAvailabilityEvaluator.DepositChoices(v,city,d).Any())continue;
                string afford=d.CanAffordInfluence switch {true=>"yes",false=>"no",_=>"unknown"};
                lines.Add($"City {city.SettlementGuid} deposit tile {d.TileIndex} influence buyout rule {(can?"allowed":"blocked")}, affordable {afford}.");
            }
        }
        if(lines.Count==0)return "";
        return $"\n[Opening observations T{turn} E{seat} F{m.SandboxFrame}. Check current options before acting.]\n"+
            string.Join("\n",lines)+"\n";
    }

    internal static string Append(string prompt, MatchTelemetryRecorder telemetry,EmpireCompleteHumanView view,int seat,int turn,bool reply)
        => prompt + telemetry.SettlementProgress(view,seat,turn) + (reply?"":Render(view,seat,turn));
}
