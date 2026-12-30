using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// An operator receipt for the player's own military panel. Never serialize a
// formation name, free text, hidden contact, or a row absent from this page.
public sealed record ArmyPanelRow(ulong Id,int Column,int Row,int? Territory,decimal? Strength,decimal? Upkeep,
    float? Speed,float?[]? UnitRatios,float? GrowthStock,float? GrowthLimit,bool? CanWater,bool? AutoExplore,
    bool? Locked,bool? InBattle,bool? HasRoute);

public sealed record ArmyPanelReading(int Viewer,int Turn,int Frame,int Requested,int Ambiguous,ArmyPanelRow[] Rows)
{
    static readonly Regex Header=new(@"^(?:- \*\*Own Army `armyId=|## Own armyId=|## Visible movement range [^\r\n]{1,52} armyId=)(\d{1,20})(?:`| )",
        RegexOptions.NonBacktracking|RegexOptions.CultureInvariant);
    // Keep the original arguments and bind a prefixed card to one owned army.
    internal static bool OwnSelector(string? target, out ulong id)
    {
        id=0;
        return target is {Length: >=6 and <=25} && target.StartsWith("army:",StringComparison.Ordinal) &&
            ulong.TryParse(target.AsSpan(5),NumberStyles.None,CultureInfo.InvariantCulture,out id) && id>0 &&
            target.AsSpan(5).SequenceEqual(id.ToString(CultureInfo.InvariantCulture));
    }

    static bool Military(string? json,out ulong selected)
    {
        selected=0;
        if(string.IsNullOrWhiteSpace(json) || json.Length>8192)return false;
        try{
            using var d=JsonDocument.Parse(json);
            var obj=d.RootElement;
            if(obj.ValueKind!=JsonValueKind.Object || obj.EnumerateObject().Count(x=>x.Name=="tab")!=1 ||
                !obj.TryGetProperty("tab",out var tab) || tab.ValueKind!=JsonValueKind.String || tab.GetString()!="military")return false;
            int targets=obj.EnumerateObject().Count(x=>x.Name.Equals("targetId",StringComparison.OrdinalIgnoreCase));
            if(targets==0)return true;
            if(targets!=1 || !obj.TryGetProperty("targetId",out var target) || target.ValueKind!=JsonValueKind.String)return false;
            string s=target.GetString()!;
            if(s.TrimStart().StartsWith("army:",StringComparison.OrdinalIgnoreCase))return OwnSelector(s,out selected);
            if(ulong.TryParse(s.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var n) && n>0)selected=n;
            return true;
        }catch(JsonException){
            Console.Error.WriteLine("[ArmyPanelReading] Malformed arguments. No player receipt was recorded.");
            return false;
        }
    }

    internal static ArmyPanelReading? Capture(string? name,string? args,string body,EmpireCompleteHumanView? view,
        int seat,int turn,int frame)
    {
        if(name!="view_panel" || !Military(args,out ulong selected) || view?.Meta is not {} m || m.EmpireIndex!=seat ||
            m.Turn!=turn || m.SandboxFrame!=frame || m.WorldWidth<=0 || m.WorldHeight<=0 ||
            view.UnavailableSections is not {Count:0} || view.Military?.OwnArmies is not {} own)return null;
        bool inBattle=view.Military.ActiveBattles is {Count:>0};
        string tag=inBattle?$"[Player view T{turn} E{seat} F{frame}]":$"[Panel input T{turn} E{seat} F{frame}]";
        var lines=body.Split('\n').Select(l=>l.TrimEnd('\r')).ToArray();
        int at=Array.IndexOf(lines,tag);
        if(at<0 || at>0 && !body.StartsWith("- **[LIVE SIMULTANEOUS-TURN ",StringComparison.Ordinal) ||
            lines.Count(l=>l.StartsWith("[Panel input T",StringComparison.Ordinal) ||
                l.StartsWith("[Player view T",StringComparison.Ordinal))!=1)return null;
        var matches=new Dictionary<ulong,List<string>>();
        int errors=0;
        foreach(var line in lines.Skip(at+1)){
            var hit=Header.Match(line);
            if(!hit.Success)continue;
            if(!ulong.TryParse(hit.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0)
            {errors++;continue;}
            if(matches.Count>512)return null;
            if(!matches.TryGetValue(id,out var list))matches.Add(id,list=[]);
            list.Add(line);
        }
        if(matches.Count==0 || selected!=0 && (errors!=0 || matches.Count!=1 ||
            !matches.TryGetValue(selected,out var card) || card.Count!=1 ||
            !card[0].StartsWith("- **Own Army `armyId=",StringComparison.Ordinal)))return null;
        var rows=new List<ArmyPanelRow>();
        static float? Number(float? n)=>n.HasValue && float.IsFinite(n.Value)?n:null;
        foreach(var (id,headers) in matches){
            var owners=own.Where(x=>x!=null && x.ArmyGuid==id).Take(2).ToArray();
            if(owners.Length!=1 || owners[0].OwnerEmpireIndex!=seat){errors++;continue;}
            var a=owners[0];
            if(a.Column<0 || a.Column>=m.WorldWidth || a.Row<0 || a.Row>=m.WorldHeight ||
                (long)a.Row*m.WorldWidth+a.Column!=a.TileIndex){errors++;continue;}
            bool Displayed(string text)=>headers.Any(x=>x.StartsWith("- **Own Army ",StringComparison.Ordinal) &&
                x.Contains(text,StringComparison.Ordinal));
            var mp=Displayed(" MP=");
            float?[]? ratios=null;
            if(mp && a.OwnCondition?.OwnRosterVerified==true && a.Units is {Count:>0 and <=256} units &&
                units.Count==a.UnitsTotalCount && units.All(u=>u!=null && u.UnitGuid is >0) &&
                units.Select(u=>u.UnitGuid).Distinct().Count()==units.Count)
                ratios=units.Select(u=>Number(u.MovementRatio)).ToArray();
            bool food=Displayed(" TribeFood=");
            rows.Add(new(id,a.Column,a.Row,Displayed("Terr#")?a.TerritoryIndex:null,
                Displayed(" Str=")?a.CombatStrengthExact:null,Displayed(" Upkeep=")?a.UpkeepExact:null,
                mp?Number(a.MovementSpeed):null,ratios,food?Number(a.NomadicGrowthStock):null,food?Number(a.NomadicGrowthLimit):null,
                Displayed(" CanWater=")?a.CanMoveOnWater:null,Displayed(" AutoExplore=")?a.IsAutoExplore:null,
                Displayed(" Locked=")?a.IsLocked:null,Displayed(" IsLockedByBattle=")?a.OwnCondition?.IsLockedByBattle:null,
                Displayed(" HasGoToAction=")?a.OwnCondition?.HasGoToAction:null));
        }
        return new(seat,turn,frame,matches.Count,errors,rows.ToArray());
    }
}
