using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// The same historical culture page can still be in the conversation after a
// rival's reservation. Remember the player's own observed options, never a rival ID.
internal sealed class CultureAvailabilityWatch
{
    private sealed record Seen(string Game,string Load,int Seat,int Turn,int Frame,string Version,
        int Era,string Faction,Dictionary<string,string> Choices);
    private Seen? current;

    private static Seen? Capture(EmpireCompleteHumanView v,int seat,int turn)
    {
        if(v?.Meta is not {IsAlive:true,IsReady:false,SandboxFrame:>=0} m ||
            seat<0 || turn<=0 || seat!=m.EmpireIndex || turn!=m.Turn ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            string.IsNullOrWhiteSpace(m.BridgeVersion) || v.UnavailableSections is not {Count:0} ||
            v.EraAndCulture is not {CurrentEraIndex:>=0 and <int.MaxValue,NextEraCultureOptions:{Count:>0}} era ||
            string.IsNullOrWhiteSpace(era.CurrentFactionName))return null;
        var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var groups=era.NextEraCultureOptions.Where(x=>x!=null && !string.IsNullOrWhiteSpace(x.FactionName))
            .GroupBy(x=>x.FactionName.Trim(),StringComparer.OrdinalIgnoreCase);
        foreach(var group in groups)
        {
            if(group.Count()!=1)continue;
            var item=group.Single();string name=item.FactionName;
            if(item.EraIndex!=era.CurrentEraIndex+1 || name.Length is <1 or >110 ||
                !name.StartsWith("Civilization_",StringComparison.Ordinal) ||
                name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))continue;
            if(item.Status=="Unlocked" && item.IsAvailable ||
                item.Status=="LockedByOthers" && !item.IsAvailable)
                map.Add(name,item.Status);
        }
        return new(m.GameId,m.LoadId,m.EmpireIndex,m.Turn,m.SandboxFrame,m.BridgeVersion,
            era.CurrentEraIndex,era.CurrentFactionName,map);
    }

    internal void Seed(EmpireCompleteHumanView v,int seat,int turn)=>current=Capture(v,seat,turn);
    internal void Observe(EmpireCompleteHumanView v,int seat,int turn,List<string> alerts)
    {
        var after=Capture(v,seat,turn);
        if(after==null)return;
        var before=current;
        if(before==null){current=after;return;}
        if(before.Game!=after.Game || before.Load!=after.Load || before.Version!=after.Version ||
            before.Seat!=after.Seat || before.Turn!=after.Turn || after.Frame<=before.Frame ||
            before.Era!=after.Era || before.Faction!=after.Faction)return;
        current=after;
        if(v.EraAndCulture.IsNextEraUnlocked!=true)return;
        var changes=new List<string>();
        foreach(var item in after.Choices.OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            if(!before.Choices.TryGetValue(item.Key,out string? old) || old==item.Value)continue;
            changes.Add(item.Value=="LockedByOthers"
                ? item.Key+" is now unavailable (LockedByOthers)"
                : item.Key+" is now available again (Unlocked)");
        }
        if(changes.Count==0)return;
        alerts.Add($"- **[LIVE SIMULTANEOUS-TURN CULTURE AVAILABILITY ALERT]** T{turn} E{seat} F{after.Frame} · "+string.Join(". ",changes)+
            ". Earlier culture pages may be stale. Use the current advance_era list or refresh view_panel(tab=\"cultures\", targetId=\"options\").");
    }
}
