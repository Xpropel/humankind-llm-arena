using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const int ActionBits=1|2|4|8|16|32|65536;
    static int BattleActionSchema(J row){
        bool enabled=row.P("BattleActionReadback").ValueKind!=JsonValueKind.Undefined;
        if(enabled && (row.I("BattleActionReadback")!=1 || MinorSchema(row)!=1))return -1;
        foreach(var seat in row.List("Seats")){
            var sim=seat.P("Simulation");if(!sim.Known())continue;
            if(enabled?sim.I("BattleActionReadback")!=1:sim.P("BattleActionReadback").ValueKind!=JsonValueKind.Undefined)return -1;
            foreach(var battle in sim.List("Battles"))
            foreach(var unit in battle.List("Units")){
                var a=unit.P("Actions");
                if(!enabled){if(a.ValueKind!=JsonValueKind.Undefined)return -1;continue;}
                if(a.ValueKind==JsonValueKind.Null)continue;
                if(a.ValueKind!=JsonValueKind.Object || a.I("Viewer")!=seat.I("Seat") || a.I("Viewer")!=sim.I("Seat") ||
                    battle.S("State")!="ContenderRound" || battle.I("Round")<0 || unit.S("State")!="Deployed" ||
                    !PositiveId(a.P("Battle").Value()) || !PositiveId(a.P("Unit").Value()) ||
                    a.P("Battle").Value()!=battle.P("Id").Value() || a.P("Unit").Value()!=unit.P("Id").Value() ||
                    a.I("Round")!=battle.I("Round") || (a.I("RoundMask") & ~ActionBits)!=0 || (a.I("BattleMask") & ~ActionBits)!=0)
                    return -1;
            }
        }
        return enabled?1:0;
    }
    // Decode independently of the formatter. A missing mask, malformed number
    // or unknown flag cannot count as an explicit player-side zero.
    static int BattleFlags(IEnumerable<string> words){
        int mask=0;
        foreach(string name in words){
            int bit=name switch{"HasMoved"=>1,"HasAttacked"=>2,"HasMovedTwice"=>4,"HasAttackedTwice"=>8,
                "HasKilled"=>16,"CannotRetaliate"=>32,"HasEndedRound"=>65536,_=>-1};
            if(bit<0 || (mask&bit)!=0)return -1;
            mask|=bit;
        }
        return mask;
    }
    static int OwnRoundMask(J o){
        if(o.S("EnumType")!="BattleUnitAction" || !HasRows(o,"Names") ||
            o.List("Names").Any(x=>x.ValueKind!=JsonValueKind.String))return -1;
        int n=BattleFlags(o.List("Names").Select(x=>x.Value()));
        return n>=0 && o.S("MaskHex")=="0x"+n.ToString("X",CultureInfo.InvariantCulture)?n:-1;
    }
    static int OwnBattleMask(string history)=>history=="HasNotPlayed"?0:BattleFlags(history.Split('|'));

    sealed record ActionPair(string Id,string Unit,int R,int B,int SeenR,int SeenB);
    static ActionPair? BattleActionPair(J v,J direct,J real,J member,int turn,int viewer,int frame)
    {
        var m=v.P("Meta");var source=member.P("Actions");
        string id=real.P("Id").Value(),uid=member.P("Id").Value();
        if(direct.I("BattleActionReadback")!=1 || direct.I("Seat")!=viewer || !PublishedAt(direct.I("Frame"),frame) ||
            viewer<0 || m.I("EmpireIndex")!=viewer || m.I("Turn")!=turn || turn<=0 || m.I("SandboxFrame")!=frame ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || m.S("GameId")=="" || m.S("LoadId")=="" ||
            m.I("SeatObservationSequence")<=0 || m.I("WorldWidth")<=0 || m.I("WorldHeight")<=0 ||
            !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !PositiveId(id) || !PositiveId(uid) ||
            real.S("State")!="ContenderRound" || member.S("State")!="Deployed" || real.I("Round")<0 ||
            real.S("Role") is not ("Attacker" or "Defender") || source.I("Viewer")!=viewer || source.I("Round")!=real.I("Round") ||
            source.P("Battle").Value()!=id || source.P("Unit").Value()!=uid || (source.I("RoundMask") & ~ActionBits)!=0 ||
            (source.I("BattleMask") & ~ActionBits)!=0 ||
            direct.List("Battles").Where(x=>x.P("Id").Value()==id).Take(2).ToArray() is not [var actual] ||
            actual.GetRawText()!=real.GetRawText() ||
            real.List("Units").Where(x=>x.P("Id").Value()==uid).Take(2).ToArray() is not [var u] || u.GetRawText()!=member.GetRawText() ||
            v.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==id).Take(2).ToArray() is not [var b])return null;
        J own=b.P("ViewerTurn"),report=b.P("Report");
        if(b.S("BattleState")!=real.S("State") || b.I("CurrentRound")!=real.I("Round") || !report.B("Available") ||
            !own.B("OwnContenderVerified") || own.I("EmpireIndex")!=viewer || own.S("OwnGroupRole")!=real.S("Role") ||
            report.I("RoundCount")!=real.I("Round") || report.S("SimulationBattleState")!=real.S("State") ||
            report.List("Units").Where(x=>x.P("BattleUnitGuid").Value()==uid).Take(2).ToArray() is not [var row] ||
            b.List("BattleUnits").Where(x=>x.P("OwnBattleUnitGuid").Value()==uid).Take(2).ToArray() is not [var history] ||
            row.I("EmpireIndex")!=viewer || history.I("EmpireIndex")!=viewer || row.S("BattleUnitState")!="Deployed" ||
            history.S("State")!="Deployed" || !row.B("IsVisibleToViewer") || !history.B("IsVisibleToViewer") ||
            row.B("IsDead") || history.B("IsDead") || row.B("IsUndeployed"))return null;
        int x=member.I("Column"),y=member.I("Row");
        if(x<0 || y<0 || x>=m.I("WorldWidth") || y>=m.I("WorldHeight") || new[]{row,history}.Any(z=>
            z.I("Column")!=x || z.I("Row")!=y || z.I("TileIndex")!=(long)y*m.I("WorldWidth")+x))return null;
        return new(id,uid,source.I("RoundMask"),source.I("BattleMask"),OwnRoundMask(row.At("ViewerTurn.OwnRoundActions")),
            OwnBattleMask(history.S("OwnActionDoneInBattleFlags")));
    }
    void CompareOwnActionFlags(J v,J sim,int t,int seat,int frame,bool first)
    {
        if(sim.I("BattleActionReadback")!=1)return;
        string stage=first?"SimulationBattleActions":"SimulationBattleActionsRepeat";
        foreach(var b in sim.List("Battles").Where(k=>k.S("State")=="ContenderRound" && k.I("Round")>=0))
        foreach(var member in b.List("Units").Where(k=>k.S("State")=="Deployed")){
            var signed=BattleActionPair(v,sim,b,member,t,seat,frame);
            if(signed==null){
                CheckValue(stage,t,seat,0,frame,"OwnUnitActions","bound","",member.P("Actions").Known()?"Ambiguous":"Unavailable");
                continue;
            }
            void Verify(string key,int source,int display){
                string label="B"+signed.Id+".U"+signed.Unit+"."+key;
                CheckValue(stage,t,seat,0,frame,label,source.ToString(CultureInfo.InvariantCulture),
                    display<0?"":display.ToString(CultureInfo.InvariantCulture));
            }
            Verify("ThisRound",signed.R,signed.SeenR);
            Verify("WholeBattle",signed.B,signed.SeenB);
        }
    }
}