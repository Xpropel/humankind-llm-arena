using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record WholeArmy(string Id,string[] Members,int Tile,J Original);

    static bool FullGroupDisband(ActionWitness w)=>w.Kind=="disband_units" && w.Order=="OrderDisbandUnits" &&
        w.Args.S("op")=="disband" && w.Primary.P("ObservedDisband").I("UnitsBefore") is >=2 and <=256 &&
        w.Primary.P("ObservedDisband").S("ReleaseType")=="Disbanded";

    static WholeArmy? WholeSelection(ActionWitness w)
    {
        var ticket=w.Primary;var p=w.Parameters;var q=w.Args;var evt=ticket.P("ObservedDisband");
        string id=p.S("entityGuid"),action=ticket.S("ActionId");
        static bool Same(string[] left,string[] right)=>left.Length==right.Length &&
            left.Order(StringComparer.Ordinal).SequenceEqual(right.Order(StringComparer.Ordinal));
        if(!FullGroupDisband(w) || w.T<1 || w.Seat<0 || w.Round<1 || !SuccessfulOrder(ticket) ||
            !DecimalId(id) || action=="" || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
            ticket.I("OutcomeKind")!=1 || !UniqueKeys(ticket) || !UniqueKeys(evt) || !UniqueKeys(q) || !UniqueKeys(p) ||
            p.ValueKind!=JsonValueKind.Object || q.ValueKind!=JsonValueKind.Object ||
            p.EnumerateObject().Count()!=2 || q.EnumerateObject().Count()!=3 || q.S("armyId")!=id ||
            evt.S("ActionId")!=action || evt.I("ViewerEmpireIndex")!=w.Seat || evt.I("Turn")!=w.T ||
            evt.P("ArmyGuid").ValueKind!=JsonValueKind.Number || evt.P("ArmyGuid").Value()!=id ||
            evt.S("OrderType")!=w.Order || string.IsNullOrEmpty(evt.S("LoadId")) || string.IsNullOrEmpty(evt.S("GameId")) ||
            new[]{"SquadronGuid","SquadronEvent","UnitsRemaining"}.Any(k=>evt.P(k).ValueKind!=JsonValueKind.Null) ||
            new[]{"ObservedBuyout","ObservedEndRound","ObservedTargetDeath","ObservedBattleMove","ObservedWallBreach"}
                .Any(k=>ticket.P(k).Known()))return null;
        string[] selected=p.S("unitGuids").Split(',');
        var released=evt.List("RemovedUnitGuids").ToArray();
        if(!UniquePositive(selected) || selected.Contains(id) || selected.Length!=evt.I("UnitsBefore") ||
            released.Length!=selected.Length || released.Any(x=>x.ValueKind!=JsonValueKind.Number) ||
            !Same(selected,released.Select(x=>x.Value()).ToArray()) ||
            !Same(selected,q.S("units").Split(',',StringSplitOptions.TrimEntries)))return null;
        int tile=evt.I("TileIndex");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");int width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(width<=0 || height<=0 || tile<0 || tile>=(long)width*height || a.I("SandboxFrame")<0 ||
            a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            !PositiveId(a.P("EmpireGuid").Value()) || a.I("NumberOfMajorEmpires")<=w.Seat ||
            a.I("SeatObservationSequence")<1 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} start || Stamp(b,"CapturedAtUtc") is not {} end || start>=end)return null;
        J original=default;
        Dictionary<string,string>? Roster(J view,bool before){
            var m=view.P("Meta");var army=view.P("Military");
            if(!m.B("IsAlive") || m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T ||
                m.P("WorldSeed").ValueKind!=JsonValueKind.Null || m.S("BridgeVersion")!="0.6.20" ||
                m.P("EmpireGuid").Value()!=a.P("EmpireGuid").Value() || m.I("NumberOfMajorEmpires")!=a.I("NumberOfMajorEmpires") ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || m.S("LoadId")!=evt.S("LoadId") ||
                m.S("GameId")!=evt.S("GameId") || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                !HasRows(army,"OwnArmies") || !HasRows(army,"OwnSquadrons"))return null;
            var roster=army.List("OwnArmies").ToArray();
            if(roster.Length!=army.I("OwnArmyCount") || roster.Length!=army.I("OwnArmiesTotalCount"))return null;
            var all=new Dictionary<string,string>();var formations=new HashSet<string>();
            bool Add(J row,bool air){
                string key=row.P(air?"SquadronGuid":"ArmyGuid").Value();
                if(row.I("OwnerEmpireIndex")!=w.Seat || !DecimalId(key) || !formations.Add(key) ||
                    !UniqueKeys(row) || !HasRows(row,"Units") || selected.Contains(key))return false;
                var members=row.List("Units").ToArray();
                if(!air && members.Length!=row.I("UnitsTotalCount"))return false;
                foreach(var x in members){
                    string u=x.P("UnitGuid").Value();
                    if(x.P("UnitGuid").ValueKind!=JsonValueKind.Number || !DecimalId(u) || u==id ||
                        !all.TryAdd(u,key) || selected.Contains(u) && (!before || key!=id || air))return false;
                }
                if(key!=id)return true;
                if(air || !before || row.P("IsMercenary").ValueKind!=JsonValueKind.False ||
                    row.P("IsLocked").ValueKind!=JsonValueKind.False || !row.P("OwnCondition").B("OwnRosterVerified") ||
                    row.I("TileIndex")!=tile || row.I("Column")!=tile%width || row.I("Row")!=tile/width ||
                    !Same(selected,members.Select(k=>k.P("UnitGuid").Value()).ToArray()))return false;
                original=row;return true;
            }
            if(roster.Any(z=>!Add(z,false)) || army.List("OwnSquadrons").Any(z=>!Add(z,true)) ||
                before!=formations.Contains(id) || formations.Any(all.ContainsKey))return null;
            return all;
        }
        var first=Roster(w.Before,true);var last=Roster(w.After,false);
        if(!original.Known() || first==null || last==null || first.Count!=last.Count+selected.Length ||
            last.Any(kv=>!first.TryGetValue(kv.Key,out var owner) || owner!=kv.Value))return null;
        return new(id,selected.OrderBy(u=>ulong.Parse(u,CultureInfo.InvariantCulture)).ToArray(),tile,original);
    }

    static string WholeRemovalText(ActionWitness w,WholeArmy g)
    {
        string text=" Removed unit IDs ["+string.Join(", ",g.Members)+"].";
        var first=w.Before.P("Economy");var last=w.After.P("Economy");
        int scale=first.I("FixedPointScale");
        if(scale<=0 || last.I("FixedPointScale")!=scale)return text;
        decimal? Quantity(J row,string key){
            if(row.P(key+"Exact").D() is not decimal raw || raw<=int.MinValue/(decimal)scale ||
                raw>=int.MaxValue/(decimal)scale || decimal.Truncate(raw*scale)!=raw*scale ||
                row.P(key).ValueKind!=JsonValueKind.Number || !row.P(key).TryGetSingle(out float rendered) ||
                (float)raw!=rendered)return null;
            return raw;
        }
        decimal total=0;int pop=0;
        foreach(var z in g.Original.List("Units")){
            if(Quantity(z,"Upkeep") is not decimal fee || fee<0 || z.I("PopCost") is <0 or >10000)return text;
            total+=fee;pop+=z.I("PopCost");
        }
        if(Quantity(g.Original,"Upkeep")!=total)return text;
        text+=$" Their listed upkeep was {Number(total)} per turn and population cost was {pop}. No city population change is inferred.";
        if(Quantity(first,"UnitCollectionUpkeep") is not decimal p || p>0 ||
            Quantity(last,"UnitCollectionUpkeep") is not decimal q || q>0 ||
            Quantity(first,"MoneyNet") is not decimal x || Quantity(last,"MoneyNet") is not decimal y)return text;
        return text+$" F{w.Before.At("Meta.SandboxFrame").Value()} to F{w.Frame} observations. Unit upkeep expense {Number(-p)} to {Number(-q)} per turn. Net money {Number(x)} to {Number(y)} per turn. Other changes during these frames can affect the totals.";
    }

    void CheckWholeDisband(ActionWitness w,J tool)
    {
        bool bound=SingleClock(w,tool) && tool.S("ToolCallId")==w.Primary.S("ActionId") &&
            tool.S("ReceiptId")!="" && tool.S("ArgumentsJson").Trim()==w.Args.GetRawText();
        var army=bound?WholeSelection(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"disband_units.EntireRoster","released",
            army==null?"":"released",army==null?"Unverified":null);
        if(army==null)return;
        string header=$"Verified removal of {army.Members.Length} unit(s). Army {army.Id} was disbanded.";
        string message=w.Primary.S("VerificationMessage");
        bool exact=VerifiedBody(tool.P("Delivery"),w.Body)==w.Body &&
            ActionBody(w.Body,w.Before,w.After,w.Seat)=="SUCCESS: "+message;
        bool full=exact && message==header+WholeRemovalText(w,army);
        bool accepted=full || exact && message==header;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"disband_units.FormationAndCount","shown",
            accepted?"shown":"different",w.Delivery);
        CheckValue("DisbandDetail",w.T,w.Seat,w.Round,w.Frame,"disband_units.SelectedUnits","shown",
            full?"shown":"",w.Delivery??(accepted&&!full?"HistoricalSummaryOnly":null));
    }

    static TargetAssessment WholeDisbandTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof)
    {
        if(WholeSelection(w) is not {} selected || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            proof.Count(c=>c.Stage=="GameEffect" && c.Key=="disband_units.EntireRoster" && c.Turn==w.T &&
                c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame && c.Status=="Match")!=1 ||
            Stamp(a.Snapshot,"Utc") is not {} end || Stamp(b.Snapshot,"BeganUtc") is not {} start || end>=start)
            return Unread("NoVerifiedGroupSelection");
        bool? Side(SimulationWitness s,J v,bool prior){
            var sample=s.Snapshot;var meta=v.P("Meta");
            if(s.Width!=meta.I("WorldWidth") || s.Height!=meta.I("WorldHeight") || !HasRows(s.Actual,"Armies") ||
                s.Scale!=v.At("Economy.FixedPointScale").D() || sample.I("DetailSchema")!=3 ||
                sample.S("Game")!=meta.S("GameId") || sample.S("Load")!=meta.S("LoadId") ||
                sample.I("Frame")!=s.Frame || sample.I("Turn")!=w.T || sample.I("One")!=s.Scale ||
                sample.I("Revision")<0 || Stamp(sample,"Utc") is not {} clock || !(clock<=Stamp(meta,"CapturedAtUtc")) ||
                sample.List("Seats").Where(t=>t.I("Seat")==w.Seat).Take(2).ToArray() is not [var row] ||
                !Digest(s.Actual.GetRawText()).Same(s.NativeSha256) ||
                !Digest(row.P("Simulation").GetRawText()).Same(s.NativeSha256))return null;
            var forces=v.P("Military").List("OwnArmies").ToArray();
            var keys=new HashSet<string>();var all=new HashSet<string>();
            foreach(var z in s.Actual.List("Armies")){
                string key=z.P("Id").Value();
                if(!DecimalId(key) || !keys.Add(key) || !HasRows(z,"Units") || !UniqueKeys(z) ||
                    z.P("Id").ValueKind!=JsonValueKind.Number)return null;
                var crew=z.List("Units").ToArray();
                if(crew.Any(u=>u.ValueKind!=JsonValueKind.Number || !DecimalId(u.Value()) || !all.Add(u.Value())))return null;
                if(forces.Where(g=>g.P("ArmyGuid").Value()==key).ToArray() is not [var projected])return null;
                if(key==selected.Id && (!prior || z.I("Column")!=selected.Tile%s.Width || z.I("Row")!=selected.Tile/s.Width))
                    return false;
                if(!crew.Select(x=>x.Value()).Order().SequenceEqual(projected.List("Units").Select(x=>x.P("UnitGuid").Value()).Order()))
                    return key==selected.Id?false:null;
            }
            if(!keys.SetEquals(forces.Select(g=>g.P("ArmyGuid").Value())))return null;
            return keys.Contains(selected.Id)==prior && selected.Members.All(x=>all.Contains(x)==prior);
        }
        var l=Side(a,w.Before,true);var r=Side(b,w.After,false);
        if(l==null || r==null)return Unread("IncompleteFormationComparison");
        return Observed(l==true && r==true,"CommandedArmyAndAllMembersRemoved");
    }
}
