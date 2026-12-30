using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // EngineSample42 publishes Actions only in ContenderRound. No positive
    // independent target is granted from position, phase, HP, or the player's
    // battle-lifetime mask in ContenderRoundAcknowledge.
    TargetAssessment UnitEndContext(ActionWitness w,SimulationWitness a,SimulationWitness b,J first,J last,Check[] checks){
        const string missing="UnboundUnitEndInterval";
        bool At(J entry,string stage,int frame)=>entry.S("Stage")==stage && entry.I("SandboxFrame")==frame &&
            entry.S("ActionId")==w.Primary.S("ActionId") && entry.I("Turn")==w.T && entry.I("Seat")==w.Seat &&
            entry.S("ToolName")=="battle_command" && entry.S("ActionType")==w.Kind;
        if(checks.Where(c=>c.Stage=="GameEffect").ToArray() is not [var proof] ||
            proof.Key!="end_unit.SelectedUnitEndAndPhase" || proof.Status!="Match" || proof.Turn!=w.T ||
            proof.Seat!=w.Seat || proof.Round!=w.Round || proof.Frame!=w.Frame || ReadUnitEnd(w) is not {} e ||
            !WitnessPair(a,b,w.T,w.Seat,e.Start,e.End) || !At(first,"pre_action",e.Start) || !At(last,"post_settle",e.End) ||
            first.I("Seq")<0 || first.I("Seq")>=last.I("Seq") || first.S("Sha256").Same(last.S("Sha256")) ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return Unread(missing);

        bool? Read(SimulationWitness shot,J view,bool next){
            var m=view.P("Meta");var sample=shot.Snapshot;var sim=shot.Actual;
            int rev=sample.I("Revision"),seat=w.Seat;
            if(!revisions.TryGetValue((w.T,shot.Frame),out var set) || rev<0 || rev>=set.Count ||
                RevisionFor(set,Stamp(m,"CapturedAtUtc"))!=rev || set[rev].GetRawText()!=sample.GetRawText() ||
                sample.I("Turn")!=w.T || sample.I("Frame")!=shot.Frame || sample.I("DetailSchema")!=3 ||
                sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") ||
                sample.I("One")!=shot.Scale || view.At("Economy.FixedPointScale").D()!=shot.Scale ||
                sample.I("Tiles")!=(long)shot.Width*shot.Height || m.I("WorldWidth")!=shot.Width || m.I("WorldHeight")!=shot.Height ||
                sample.I("BattleActionReadback")!=1 || sim.I("BattleActionReadback")!=1 ||
                sample.I("CommandReadback")!=1 || sim.I("CommandReadback")!=1 ||
                sample.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var seatView] ||
                !seatView.B("IsAlive") || seatView.P("Simulation").ValueKind!=JsonValueKind.Object ||
                !Digest(seatView.P("Simulation").GetRawText()).Same(shot.NativeSha256) ||
                !Digest(sim.GetRawText()).Same(shot.NativeSha256) || !UniqueKeys(sim))return null;
            var battle=Identified(sim,"Battles",e.Battle);var ctl=battle.P("Controls");
            var member=Identified(battle,"Units",e.Member);
            bool advance=next && !e.SameRound;
            if(!OwnCommandState(battle,ctl,seat) || ctl.I("Turn")!=e.Turn || ctl.B("Automatic") || battle.S("Role")!=e.Role ||
                battle.S("State")!=(advance?"ContenderRoundAcknowledge":"ContenderRound") || battle.I("Round")!=e.Round+(advance?1:0) ||
                (advance?ctl.P("Acting").ValueKind!=JsonValueKind.Null:!ctl.B("Acting")) || ctl.I("EndRoundCount")!=e.GroupEnds ||
                !HasRows(battle,"Units") || !UniquePositive(battle.List("Units").Select(u=>u.P("Id").Value())) ||
                sim.List("Battles").SelectMany(g=>g.List("Units")).Count(u=>u.P("Id").Value()==e.Member)!=1 ||
                member.S("State")!="Deployed" || TileOf(member,shot)!=e.From ||
                battle.List("Units").Count(u=>u.S("State")=="Deployed" && TileOf(u,shot)==e.From)!=1 ||
                member.I("UnitHealth")<=0 || member.I("UnitHealth")>shot.Scale)return null;
            if(advance){
                if(member.P("Actions").ValueKind!=JsonValueKind.Null)return null;
            }else{
                if(BattleActionPair(view,sim,battle,member,w.T,seat,shot.Frame) is not {} pair)return null;
                int expected=next?65536:0;
                if(pair.SeenR!=expected || pair.SeenB!=expected || pair.R!=expected || pair.B!=expected)
                    return e.SameRound?false:null;
            }
            return member.I("UnitHealth")==(next?e.AfterHP:e.BeforeHP)*shot.Scale;
        }
        var left=Read(a,w.Before,false);var right=Read(b,w.After,true);
        if(left==null || right==null)return Unread(missing);
        if(e.SameRound)return left.Value && right.Value?Observed(true,"OwnUnitEndedWhileSideStillActing"):
            Observed(false,"EndUnitActorHealthOrActionMaskDiffers");
        if(!left.Value || !right.Value)return Observed(false,"EndUnitActorHealthDiffers");
        return new("ContextOnly","EndUnitAcrossAcknowledgementWithoutActionMask");
    }
}
