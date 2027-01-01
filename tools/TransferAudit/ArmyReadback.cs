using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record ArmyPage(string Id,int X,int Y,int Region,decimal? Strength,decimal? Upkeep,float? Speed,float? Fraction,
        float? Food,float? Limit,string CanWater,string Auto,string Locked,string Battle,string GoTo);
    sealed record PlayerRosters(string Hash,DateTimeOffset? Captured,IReadOnlyList<ArmyPage> Items);
    readonly Dictionary<(int t,int e,int f),List<PlayerRosters>> armySnapshots=[];
    static float? SingleValue(J x)=>x.D()!=null && x.TryGetSingle(out var n) && float.IsFinite(n)?n:null;
    static ArmyPage[] ProjectForces(J view)
    {
        return view.P("Military").List("OwnArmies").Select(a=>{
            var readings=a.List("Units").Select(x=>SingleValue(x.P("MovementRatio"))).ToArray();
            float? mp=readings.Length>0 && readings.All(x=>x>=0 && x<=1)?readings.Min():null;
            var condition=a.P("OwnCondition");
            return new ArmyPage(a.P("ArmyGuid").Value(),a.I("Column"),a.I("Row"),a.I("TerritoryIndex"),
                a.P("CombatStrengthExact").D()??a.P("CombatStrength").D(),a.P("UpkeepExact").D()??a.P("Upkeep").D(),
                SingleValue(a.P("MovementSpeed")),mp,SingleValue(a.P("NomadicGrowthStock")),SingleValue(a.P("NomadicGrowthLimit")),
                a.P("CanMoveOnWater").Value(),a.P("IsAutoExplore").Value(),a.P("IsLocked").Value(),
                condition.P("IsLockedByBattle").Value(),condition.P("HasGoToAction").Value());
        }).OrderBy(x=>x.Id).ToArray();
    }

    void StoreRosters(J v,int t,int e,int frame,string hash)
    {
        if(v.At("Military.OwnArmies").ValueKind!=JsonValueKind.Array)return;
        var bounds=PanelBounds;
        if(!bounds.Rosters.Contains((t,e,frame))){
            // Preserve the original per-digest parsing and error behavior.
            // No later panel in this ledger can consume this roster.
            var key=(t,e,frame,hash);
            if(bounds.DiscardedRosters.Contains(key))return;
            _=Stamp(v.P("Meta"),"CapturedAtUtc");
            _=ProjectForces(v);
            bounds.DiscardedRosters.Add(key);
            return;
        }
        if(!armySnapshots.TryGetValue((t,e,frame),out var list))armySnapshots[(t,e,frame)]=list=[];
        if(list.Any(x=>x.Hash==hash))return;
        list.Add(new(hash,Stamp(v.P("Meta"),"CapturedAtUtc"),ProjectForces(v)));
    }
    void CheckPlayerArmyPage(J tool,string body,string? delivery)
    {
        if(delivery!=null || tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") ||
            Parse(tool.S("ArgumentsJson")).S("tab")!="military")return;
        var lines=body.Split('\n').Select(l=>l.TrimEnd('\r')).ToArray();
        if(!lines.Any(ArmyHeader))return;
        int t=tool.I("Turn"),seat=tool.I("EmpireIndex"),r=tool.I("Round");
        var stamp=tool.P("Delivery");int frame=stamp.I("InputFrame");
        if(frame<0)return;
        var args=Parse(tool.S("ArgumentsJson"));
        string issued=args.S("targetId");
        var named=issued.TrimStart().StartsWith("army:",StringComparison.OrdinalIgnoreCase);
        if(named || PositiveId(issued.Trim())){
            string army=RosterTarget(named ? issued : issued.Trim());
            var cards=lines.Where(ArmyHeader).ToArray();
            if(!PositiveId(army) || args.EnumerateObject().Count(x=>x.Name.Equals("targetId",StringComparison.OrdinalIgnoreCase))!=1 ||
               cards.Length!=1 || !cards[0].StartsWith($"- **Own Army \u0060armyId={army}\u0060** @ (",StringComparison.Ordinal)){
                CheckValue("MilitaryEvidence",t,seat,r,frame,"SelectedArmy","bound","different");
                return;
            }
        }
        var published=stamp.P("ArmyPanel");
        if(published.Known()){
            var rows=published.List("Rows").ToArray();
            int uniqueHeaders=lines.Where(ArmyHeader).Select(x=>Match(x,"armyId=\"?([0-9]+)")).Distinct().Count();
            bool bound=published.I("Viewer")==seat && published.I("Turn")==t && published.I("Frame")==frame &&
                stamp.I("ReturnedFrame")==frame && published.I("Ambiguous")==0 && published.I("Requested")==uniqueHeaders &&
                rows.Length==uniqueHeaders && rows.Length>0 && rows.All(x=>x.P("Id").D()>0) &&
                rows.Select(x=>x.P("Id").Value()).Distinct().Count()==rows.Length &&
                lines.Where(ArmyHeader).All(line=>rows.Any(x=>x.P("Id").Value()==Match(line,"armyId=\"?([0-9]+)")));
            CheckValue("MilitaryEvidence",t,seat,r,frame,"Page","bound",bound?"bound":"different");
            if(!bound)return;
            // Reject contradictory readings before registering alerts. Older receipts without readings still use the independent check.
            CheckArmyHeaderAgainstGame(tool,lines,body,t,seat,r,frame);
            var captured=rows.Select(a=>{
                var readings=a.List("UnitRatios").Select(SingleValue).ToArray();
                float? movement=readings.Length>0 && readings.All(x=>x>=0 && x<=1)?readings.Min():null;
                return new ArmyPage(a.P("Id").Value(),a.I("Column"),a.I("Row"),a.I("Territory"),
                    a.P("Strength").D(),a.P("Upkeep").D(),SingleValue(a.P("Speed")),movement,
                    SingleValue(a.P("GrowthStock")),SingleValue(a.P("GrowthLimit")),a.P("CanWater").Value(),
                    a.P("AutoExplore").Value(),a.P("Locked").Value(),a.P("InBattle").Value(),a.P("HasRoute").Value());
            }).ToArray();
            CheckArmyReadings(captured,lines,t,seat,r,frame,"MilitaryToPanel");
            return;
        }
        CheckArmyHeaderAgainstGame(tool,lines,body,t,seat,r,frame);
        var exact=Stamp(stamp,"InputCapturedAtUtc");
        if(!armySnapshots.ContainsKey((t,seat,frame))){
            var rows=views.Where(i=>i.I("Turn")==t && i.I("Seat")==seat && i.I("SandboxFrame")==frame)
                .DistinctBy(i=>i.S("Sha256")).ToArray();
            foreach(var row in rows)ReadView(row.S("RelativePath"),t,seat,frame,row.S("Sha256"),false);
        }
        var candidates=armySnapshots.GetValueOrDefault((t,seat,frame))??[];
        var basis=exact.HasValue?candidates.Where(x=>x.Captured==exact).ToList():candidates;
        bool unambiguous=basis.Count>0 && basis.Skip(1).All(x=>x.Items.SequenceEqual(basis[0].Items));
        CheckValue("MilitaryEvidence",t,seat,r,frame,"Input","bound",unambiguous?"bound":"",
            unambiguous?null:basis.Count==0?"NoArchivedPlayerFrame":"Ambiguous");
        if(unambiguous)CheckArmyReadings(basis[0].Items,lines,t,seat,r,frame,"MilitaryToPanel");
    }

    static bool ArmyHeader(string l)=>l.StartsWith("- **Own Army `armyId=",StringComparison.Ordinal) ||
        l.StartsWith("## Own armyId=",StringComparison.Ordinal) || l.StartsWith("## Visible movement range",StringComparison.Ordinal);
    void CheckArmyReadings(IReadOnlyList<ArmyPage> source,string[] lines,int t,int seat,int r,int frame,string stage)
    {
        foreach(string line in lines.Where(ArmyHeader)){
            string id=Match(line,"armyId=\"?([0-9]+)");
            var matches=source.Where(x=>x.Id==id).ToArray();
            void Fact(string key,string left,string right)=>CheckValue(stage,t,seat,r,frame,"Army"+id+"."+key,left,right);
            Fact("Identity","1",matches.Length.ToString());if(matches.Length!=1)continue;
            var a=matches[0];
            Fact("Location",a.X+","+a.Y,Match(line,@"\((\d+,\d+)\)"));
            if(!line.StartsWith("- **Own Army",StringComparison.Ordinal))continue;
            if(line.Contains("Terr#"))Fact("Territory",a.Region.ToString(),Match(line,@"Terr#(\d+)"));
            void Amount(string key,decimal? n,string pattern){
                var actual=DecimalOf(Match(line,pattern));
                if(n!=null || actual!=null)Fact(key,n.HasValue?Number(n.Value):"",actual.HasValue?Number(actual.Value):"");
            }
            Amount("Strength",a.Strength,@"Str=`([+\-\d.]+)`");
            Amount("Upkeep",a.Upkeep,@"Upkeep=`([+\-\d.]+)/t`");
            if(line.Contains(" MP=`") && (a.Fraction==null || a.Speed==null))
                CheckValue(stage,t,seat,r,frame,"Army"+id+".Movement","available","","Missing");
            if(a.Fraction is float fraction && a.Speed is float speed && speed>=0){
                float left=fraction*speed;
                string current=left>0&&left<0.05f?"<0.1":left.ToString("0.0",CultureInfo.InvariantCulture);
                Fact("Movement",current+"/"+speed.ToString("0.0",CultureInfo.InvariantCulture),Match(line,@" MP=`([<0-9.]+/[0-9.]+)`"));
                string whole=(100f*fraction).ToString("F0",CultureInfo.InvariantCulture);
                string pct=left>0 && left<0.05f ? ">0" : fraction is >0 and <1 && whole is "0" or "100"
                    ? (100f*fraction).ToString("G6",CultureInfo.InvariantCulture):whole;
                string shown=Match(line,@" MP=`[^`]+` \(`([>0-9.E+\-]+)%`");
                if(pct!=whole && pct!=">0" && shown==whole)
                    CheckValue(stage,t,seat,r,frame,"Army"+id+".Percent",pct,shown,"RoundedToEndpoint");
                else Fact("Percent",pct,shown);
            }
            if(line.Contains("TribeFood=`") && a.Food is float food && a.Limit is float cap)
                Fact("TribeFood",food.ToString("0.#",CultureInfo.InvariantCulture)+"/"+cap.ToString("0.#",CultureInfo.InvariantCulture),
                    Match(line,@"TribeFood=`([\d.]+/[\d.]+)`"));
            foreach(var (key,value) in new[]{("CanWater",a.CanWater),("AutoExplore",a.Auto),
                ("Locked",a.Locked),("IsLockedByBattle",a.Battle),("HasGoToAction",a.GoTo)})
                if(value!="" && line.Contains(" "+key+"="))Fact(key,value,Match(line," "+key+"=`?(True|False)"));
        }
    }
}
