using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    sealed record ExploreState(string Id,bool On,string Awake,int X,int Y,int Territory,int Frame,string[] Members);
    static ExploreState? SettingAt(J v,int turn,int viewer,string id)
    {
        var m=v.P("Meta");var map=v.P("Map");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),frame=m.I("SandboxFrame");
        if(!PositiveId(id) || turn<=0 || viewer<0 || frame<0 || width<=0 || height<=0 || m.I("EmpireIndex")!=viewer ||
            m.I("Turn")!=turn || !m.B("IsAlive") || m.I("NumberOfMajorEmpires")<=viewer || !HasRows(v,"UnavailableSections") ||
            v.List("UnavailableSections").Any() || m.P("WorldSeed").Known() ||
            v.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==id).ToArray() is not [var u] ||
            u.I("OwnerEmpireIndex")!=viewer || u.P("IsAutoExplore").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            u.I("TerritoryIndex")<0 || !HasRows(u,"Units"))return null;
        int x=u.I("Column"),y=u.I("Row"),tile=u.I("TileIndex");string awake=u.At("OwnCondition.AwakeState").Value();
        string[] members=u.List("Units").Select(p=>p.P("UnitGuid").Value()).Order().ToArray();
        if(x<0 || x>=width || y<0 || y>=height || (long)y*width+x!=tile || !UniquePositive(members) ||
            members.Length<1 || members.Length!=u.I("UnitsTotalCount") || string.IsNullOrWhiteSpace(awake))return null;
        if(map.B("HexTilesIncluded") && (map.List("ExploredHexTiles").Where(row=>row.I("TileIndex")==tile).ToArray() is not [var cell] ||
            cell.I("Column")!=x || cell.I("Row")!=y || cell.I("TerritoryIndex")!=u.I("TerritoryIndex") ||
            cell.S("VisibilityState")!="LiveVisible"))return null;
        return new(id,u.B("IsAutoExplore"),awake,x,y,u.I("TerritoryIndex"),frame,members);
    }
    static (ExploreState Before,ExploreState After)? Exploration(ActionWitness w)
    {
        J arg=w.Args,p=w.Parameters,ticket=w.Primary,l=w.Before.P("Meta"),r=w.After.P("Meta");
        string id=p.S("armyGuid");
        if(w.Kind!="toggle_auto_explore" || w.Order!="OrderToggleAutoExplore" || !SuccessfulOrder(ticket) ||
            ticket.S("ActionId")=="" || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
            arg.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object || !UniqueKeys(arg) || !UniqueKeys(p) ||
            arg.EnumerateObject().Count()!=2 || p.EnumerateObject().Count()!=2 || arg.P("armyId").Value()!=id ||
            arg.P("enabled").ValueKind is not (JsonValueKind.False or JsonValueKind.True) ||
            p.S("enabled")!=(arg.B("enabled")?"true":"false") || w.Frame!=r.I("SandboxFrame") ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>l.S(k)!=r.S(k) || string.IsNullOrWhiteSpace(l.S(k))) ||
            new[]{"WorldWidth","WorldHeight","NumberOfMajorEmpires"}.Any(k=>l.I(k)!=r.I(k)) ||
            l.P("SeatObservationSequence").D() is not decimal seq || seq<1 || !(r.P("SeatObservationSequence").D()>seq) ||
            Stamp(l,"CapturedAtUtc") is not {} start || !(Stamp(r,"CapturedAtUtc")>start) ||
            SettingAt(w.Before,w.T,w.Seat,id) is not {} a || SettingAt(w.After,w.T,w.Seat,id) is not {} b ||
            a.Frame>=b.Frame || !a.Members.SequenceEqual(b.Members) || a.On==b.On || b.On!=arg.B("enabled"))return null;
        return (a,b);
    }
    static bool ExploreEcho(ActionWitness w,J tool,ExploreState a,ExploreState b)
    {
        var o=tool.P("Observation");var d=tool.P("Delivery");var meta=w.Before.P("Meta");string id=w.Primary.S("ActionId");
        if(tool.S("ToolName")!="auto_explore" || tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat ||
            !tool.B("Succeeded") || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
            o.I("EmpireIndex")!=w.Seat || o.I("Turn")!=w.T || o.S("GameId")!=meta.S("GameId") || o.S("LoadId")!=meta.S("LoadId") ||
            o.List("ActionIds").Select(x=>x.Value()).ToArray() is not [var link] || link!=id)return false;
        bool Bound(string side,ExploreState item,J stamp){
            var source=o.P(side);
            if(!HasRows(source,"UnavailableSections") || source.List("UnavailableSections").Any() ||
                source.List("Selections").ToArray() is not [var row] || row.S("ActionId")!=id ||
                o.I(side+"Frame")!=item.Frame || d.I(side+"Frame")!=item.Frame ||
                d.P(side+"Observation").D()!=stamp.P("SeatObservationSequence").D() ||
                Stamp(d,side+"CapturedAtUtc")!=Stamp(stamp,"CapturedAtUtc"))return false;
            var selected=row.P("OwnExploration");
            return selected.P("ArmyGuid").Value()==item.Id && selected.P("IsAutoExplore").ValueKind is JsonValueKind.True or JsonValueKind.False &&
                selected.B("IsAutoExplore")==item.On && selected.S("AwakeState")==item.Awake;
        }
        return Bound("Input",a,meta) && Bound("Returned",b,w.After.P("Meta"));
    }

    static string ExploreBody(ExploreState a,ExploreState b,bool current)
    {
        string text=$"SUCCESS: Army `{b.Id}` AutoExplore=`{b.On}` @ `({b.X},{b.Y})` Terr#{b.Territory}.";
        string location=a.X==b.X && a.Y==b.Y?"No displacement observed between these readings.":$"Previously at ({a.X},{a.Y}).";
        return !current?text:text+$" Setting {a.On} -> {b.On} (F{a.Frame} -> F{b.Frame}). "+location+
            " This confirms the setting only. Check movement separately.";
    }
    void CheckExplore(ActionWitness w,J tool)
    {
        var pair=Exploration(w);
        bool shown=pair is {} live && ExploreEcho(w,tool,live.Before,live.After);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"ExplorerStateChange","bound",shown?"bound":"",
            shown?null:"UnboundArmyOrReceipt");
        if(!shown || pair is not {} x)return;
        bool message=ExploreBody(x.Before,x.After,true)==w.Body || ExploreBody(x.Before,x.After,false)==w.Body ||
            ExploreRouteReceipt(w,tool,x.Before,x.After);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ExplorerSettingAndLocation","exact",message?"exact":"",w.Delivery);
    }
    static TargetAssessment ExploreTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof)
    {
        if(Exploration(w) is not {} pair || !WitnessPair(a,b,w.T,w.Seat,pair.Before.Frame,pair.After.Frame) ||
            proof.Count(c=>c.Stage=="GameEffect" && c.Key=="ExplorerStateChange" && c.Status=="Match")!=1)
            return Unread("UnboundExplorer");
        if(a.Actual.I("ExploreReadback")!=1 || b.Actual.I("ExploreReadback")!=1)return Unread("NoIndependentExploreFlag");
        bool? Read(SimulationWitness shot,ExploreState row){
            var actor=Identified(shot.Actual,"Armies",row.Id);var flags=actor.P("Flags");
            if(!HasRows(actor,"Units") || flags.P("AutoExplore").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                flags.S("Awake")=="")return null;
            return actor.I("Column")==row.X && actor.I("Row")==row.Y && flags.S("Awake")==row.Awake &&
                flags.B("AutoExplore")==row.On && actor.List("Units").Select(x=>x.Value()).Order().SequenceEqual(row.Members);
        }
        var first=Read(a,pair.Before);var last=Read(b,pair.After);
        if(first==false || last==false)return Observed(false,"ArmyAndExplorationSetting");
        return first==true && last==true?Observed(true,"ArmyAndExplorationSetting"):Unread("MissingExplorer");
    }
}
