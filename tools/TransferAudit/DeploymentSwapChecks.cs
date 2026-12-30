using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private sealed record DeploymentSwapProof(string Battle,string Actor,string Partner,string Role,
        int From,int To,int Start,int End,int Width,int Height,int Round,int LocalTurn)
    {
        internal string Caption{
            get{
                string id=Battle;
                string round=Round>=0?$", round={Round}":"";
                return $"SUCCESS: Battle {id} verified swap_units. Phase=Deployment{round}."+$" Check battle:{id}:roster before another unit order."+$"\nOwn observations F{Start} -> F{End}: ";
            }
        }
        internal string Text(bool partner){
            string At(int i)=>$"({i%Width},{i/Width})";
            string Row(string id,int x,int y)=>$"battleUnitId={id} position {At(x)} -> {At(y)}";
            return Caption+Row(Actor,From,To)+(partner?" | "+Row(Partner,To,From):"")+". Other actions may have occurred in this interval.";
        }
    }

    // This only identifies the two visible deployed members and their endpoint positions.
    // A missing participant, a new occupant or two lookalikes cannot supply either identity.
    static DeploymentSwapProof? VerifiedDeploymentSwap(ActionWitness w,J ticket)
    {
        var p=w.Parameters;var args=w.Args;var a=w.Before.P("Meta");var z=w.After.P("Meta");
        string battle=p.S("battleGuid"),actor=p.S("battleUnitGuid"),target=p.S("target");
        string partner=target.StartsWith("own:",StringComparison.Ordinal)?target[4..]:"";
        int seat=w.Seat,width=a.I("WorldWidth"),height=a.I("WorldHeight"),start=a.I("SandboxFrame");
        static bool Flag(J j,string k,bool on)=>j.P(k).ValueKind==(on?JsonValueKind.True:JsonValueKind.False);
        static bool Id(J j,string k)=>j.P(k).ValueKind==JsonValueKind.Number && j.P(k).TryGetUInt64(out var n) && n>0;
        static bool Signed(J j,string k,int n)=>j.P(k).ValueKind==JsonValueKind.Number && j.P(k).TryGetInt32(out var r) && r==n;
        static bool Int(string raw,out int n)=>int.TryParse(raw,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out n)
            && n.ToString(CultureInfo.InvariantCulture)==raw;
        if(w.Kind!="battle_tactical" || w.Order!="OrderBattleMoveSwap" || !SuccessfulOrder(ticket) ||
            !UniqueKeys(ticket) || !UniqueKeys(p) || !UniqueKeys(args) || !w.Primary.Known() || !SameData(ticket,w.Primary) ||
            ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order || ticket.S("ActionId")=="" || ticket.I("OutcomeKind")!=1 ||
            ticket.EnumerateObject().Any(x=>(x.Name.StartsWith("Observed",StringComparison.Ordinal) || x.Name=="EngagementReceipt") && x.Value.Known()) ||
            p.S("operation")!="swap_units" || p.S("phase")!="Deployment" || !PositiveId(battle) || !PositiveId(actor) ||
            !PositiveId(partner) || actor==partner || p.EnumerateObject().Count()!=9 || args.S("action")!="swap_units" ||
            args.EnumerateObject().Count()!=5 || args.S("battleId")!=battle || args.S("battleUnitId")!=actor ||
            !Int(p.S("from"),out int from) || !Int(p.S("tileIndex"),out int to) || from<0 || to<0 || from==to ||
            width<=0 || height<=0 || (long)width*height>int.MaxValue || to>=width*height || from>=width*height ||
            args.I("x")!=to%width || args.I("y")!=to/width || !Int(p.S("round"),out int round) || round< -1 ||
            !Int(p.S("battleTurn"),out int local) || local<0 || seat is <0 or >=32 || w.T<1 || start<0 || w.Frame<=start ||
            z.I("SandboxFrame")!=w.Frame || !Id(a,"EmpireGuid") || !SameData(a.P("EmpireGuid"),z.P("EmpireGuid")) ||
            a.S("GameId")=="" || a.S("LoadId")=="" || a.S("BridgeVersion")=="" || !IsReadyFlag(a,"WorldWrap") ||
            !SameData(a.P("WorldWrap"),z.P("WorldWrap")) || !Id(a,"SeatObservationSequence") || !Id(z,"SeatObservationSequence") ||
            a.P("SeatObservationSequence").GetUInt64()>=z.P("SeatObservationSequence").GetUInt64() ||
            Stamp(a,"CapturedAtUtc") is not {} first || Stamp(z,"CapturedAtUtc") is not {} last || last<=first)return null;
        bool Endpoint(J v,bool after,out J firstMember,out J secondMember,out J group){
            firstMember=secondMember=default;group=OneBattle(v,battle);
            var g=group;var m=v.P("Meta");var t=g.P("ViewerTurn");var r=g.P("Report");var map=v.P("Map");
            int attack=g.I("AttackerEmpireIndex"),defend=g.I("DefenderEmpireIndex");
            if(m.I("Turn")!=w.T || m.I("EmpireIndex")!=seat || m.I("WorldWidth")!=width || m.I("WorldHeight")!=height ||
                m.S("GameId")!=a.S("GameId") || m.S("LoadId")!=a.S("LoadId") || m.S("BridgeVersion")!=a.S("BridgeVersion") ||
                !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !map.B("HexTilesIncluded") || !HasRows(g,"BattleUnits") || !UniqueKeys(g) || !Id(g,"BattleGuid") ||
                g.S("BattleState")!="Deployment" || !Flag(g,"IsFinished",false) || g.I("ArenaSize")<=0 ||
                !Signed(g,"CurrentRound",round) || !Signed(r,"RoundCount",round) || !r.B("Available") ||
                r.S("SimulationBattleState")!="Deployment" || !HasRows(r,"Units") || t.I("EmpireIndex")!=seat ||
                !t.B("OwnContenderVerified") || !t.B("PlayerControlEnabled") || !Flag(t,"DeploymentReady",false) ||
                !Flag(t,"ForceAIControl",false) || !Flag(t,"AutoDeploy",false) || t.S("BattleState")!="Deployment" ||
                t.I("CurrentTurn")!=local || attack<0 || defend<0 || attack==defend || !HasRows(t,"VisibleArenaTiles") ||
                t.S("OwnGroupRole") is not ("Attacker" or "Defender") ||
                t.S("ViewerRole")!=(seat==attack?"Attacker":seat==defend?"Defender":"Reinforcement") ||
                (seat==attack || seat==defend) && t.S("OwnGroupRole")!=t.S("ViewerRole"))return false;

            J Member(string id,int tile){
                bool At(J u)=>u.I("TileIndex")==tile && u.I("Row")==tile/width && u.I("Column")==tile%width;
                int tactical=t.List("BattleSightOnly").Count(x=>x.D()==tile),seen=t.List("VisibleArenaTiles").Count(x=>x.D()==tile);
                if(tactical+seen!=1 || t.List("ViewerDeploymentTiles").Count(x=>x.D()==tile)!=1)return default;
                if(seen==1 && (map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var world] ||
                    !At(world) || world.S("VisibilityState")!="LiveVisible"))return default;
                bool Cell(J u)=>u.I("TileIndex")==tile && u.B("IsVisibleToViewer") && Flag(u,"IsDead",false);
                var markers=g.List("BattleUnits").Where(u=>u.P("OwnBattleUnitGuid").Value()==id || u.I("TileIndex")==tile).Take(2).ToArray();
                if(markers is [var active]){
                    if(active.P("OwnBattleUnitGuid").Value()!=id || !Id(active,"OwnBattleUnitGuid") || !Cell(active) ||
                        !At(active) || active.I("EmpireIndex")!=seat)return default;
                }else{
                    // Battle-only sight can expose our own report member without a strategic
                    // marker. Never infer an ordinary visible tile or a missing enemy.
                    if(markers.Length!=0 || tactical!=1 || seen!=0 || !HasRows(t,"BattleSightOnly") ||
                        g.List("BattleUnits").Any(u=>u.ValueKind!=JsonValueKind.Object || !UniqueKeys(u)) ||
                        map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).Take(2).ToArray() is not [var fog] ||
                        !UniqueKeys(fog) || !At(fog) || fog.S("VisibilityState")!="Detected" ||
                        !Signed(fog,"VisibleArmyGuid",0))return default;
                }
                if(r.List("Units").Where(u=>u.P("BattleUnitGuid").Value()==id ||
                        Cell(u) && !u.B("IsUndeployed")).Take(2).ToArray() is not [var item] ||
                    !At(item) || !Cell(item) || item.P("BattleUnitGuid").Value()!=id || item.I("EmpireIndex")!=seat ||
                    !Id(item,"BattleUnitGuid") || !Id(item,"UnitGuid") || !Id(item,"ArmyGuid") || !MemoryName(item.S("DefinitionName")) ||
                    !Flag(item,"IsUndeployed",false) || item.S("BattleUnitState")!="Deployed" ||
                    item.P("ViewerTurn").ValueKind!=JsonValueKind.Object ||
                    r.List("Units").Count(u=>u.P("UnitGuid").Value()==item.P("UnitGuid").Value())!=1)return default;
                return item;
            }
            firstMember=Member(actor,after?to:from);secondMember=Member(partner,after?from:to);
            return firstMember.Known() && secondMember.Known();
        }
        bool Same(J m,J n)=>m.P("UnitGuid").Value()==n.P("UnitGuid").Value() && m.P("ArmyGuid").Value()==n.P("ArmyGuid").Value() &&
            m.S("DefinitionName")==n.S("DefinitionName");
        if(!Endpoint(w.Before,false,out var x,out var y,out var old) || !Endpoint(w.After,true,out var u,out var v,out var current) ||
            !Same(x,u) || !Same(y,v) || old.I("AttackerEmpireIndex")!=current.I("AttackerEmpireIndex") ||
            old.I("DefenderEmpireIndex")!=current.I("DefenderEmpireIndex") ||
            old.At("ViewerTurn.OwnGroupRole").Value()!=current.At("ViewerTurn.OwnGroupRole").Value())return null;
        return new(battle,actor,partner,old.At("ViewerTurn.OwnGroupRole").Value(),from,to,start,w.Frame,width,height,round,local);
    }

    // A valid old message is specific about the selected member's trajectory.
    // Never mark a partner row as delivered if the audited body did not contain one.
    static string DeploymentSwapBody(DeploymentSwapProof? x,string body)=>x==null?"Unavailable":
        body==x.Text(true)?"Both":body==x.Text(false)?"SelectedOnly":body.Length==0?"Missing":"Mismatch";

    void CheckDeploymentSwap(ActionWitness w,J receipt)
    {
        var x=VerifiedDeploymentSwap(w,receipt);
        string tag=DeploymentSwapBody(x,w.Body);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"swap_units.TwoOwnPositions","1",x!=null?"1":"0");
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"swap_units.SelectedTrajectory","1",
            tag is "SelectedOnly" or "Both"?"1":tag=="Missing"?"":"0",w.Delivery);
        CheckValue("SwapFeedbackScope",w.T,w.Seat,w.Round,w.Frame,"swap_units.PartnerTrajectory","1",tag=="Both"?"1":"",
            w.Delivery??(tag=="Both"?"Match":tag=="SelectedOnly"?"NotReported":tag));
    }

    static TargetAssessment DeploymentSwapTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        bool Good(string item)=>rows.Count(c=>c.Stage=="GameEffect" && c.Key=="swap_units."+item && c.Status=="Match" &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)==1;
        if(!new[]{"Intent","OwnSide","Manual","PhaseBound","TwoOwnPositions"}.All(Good) ||
            rows.Any(c=>c.Stage=="GameEffect" && c.Status!="Match") || VerifiedDeploymentSwap(w,w.Primary) is not {} x)
            return Unread("UnboundDeploymentSwap");
        if(!WitnessPair(a,b,w.T,w.Seat,x.Start,x.End) || a.Width!=x.Width || a.Height!=x.Height)
            return Unread("NoScopedSimulationPair");
        bool? At(SimulationWitness f,bool after){
            var g=Identified(f.Actual,"Battles",x.Battle);var c=g.P("Controls");
            if(f.Actual.I("CommandReadback")!=1 || !OwnCommandState(g,c,w.Seat) || c.S("Role")!=x.Role ||
                c.I("Turn")!=x.LocalTurn || c.P("Deployment").ValueKind!=JsonValueKind.False ||
                c.P("Automatic").ValueKind!=JsonValueKind.False || g.S("State")!="Deployment" ||
                g.P("Round").ValueKind!=JsonValueKind.Number || !g.P("Round").TryGetInt32(out int round) || round!=x.Round ||
                !HasRows(g,"Units") || !UniquePositive(g.List("Units").Select(u=>u.P("Id").Value())))return null;
            var first=Identified(g,"Units",x.Actor);var second=Identified(g,"Units",x.Partner);
            if(first.S("State")!="Deployed" || second.S("State")!="Deployed" || TileOf(first,f)<0 || TileOf(second,f)<0 ||
                new[]{x.From,x.To}.Any(i=>g.List("Units").Count(u=>u.S("State")=="Deployed" && TileOf(u,f)==i)>1))return null;
            return TileOf(first,f)==(after?x.To:x.From) && TileOf(second,f)==(after?x.From:x.To);
        }
        if(At(a,false) is not bool first || At(b,true) is not bool second)return Unread("NoUniqueDeploymentSwapPair");
        if(!first || !second)return Observed(false,"DeploymentSwapPositionsDiffer");
        // No per-order swap event is published in these snapshots. Keep the same
        // attribution boundary as other deployment moves with endpoints only.
        return new("ContextOnly","DeploymentSwapPositionsNoAttributedEvent");
    }
}
