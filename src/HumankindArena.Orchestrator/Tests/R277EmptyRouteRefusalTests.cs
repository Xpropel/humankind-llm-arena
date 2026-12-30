using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR277EmptyRouteRefusalTests(Action<string,Action> run,Func<int,int,EmpireCompleteHumanView> live)
    {
        const string old="ERROR [RouteSelection] Use the complete current list of armies marked for resuming routes. Refresh the military panel to recheck your routes.";
        const string panel=" Battle lock reported. This army is already in Confirmation. Inspect the existing engagement with view_panel(tab=\"military\",targetId=\"battle:7788\").";
        static string Status(int seat)=>$"ERROR [RouteSelection] No order sent. At T12 E{seat} F57 army 501 has no GoTo route to resume. Cause unknown.";
        static ArmyCompleteState Army(EmpireCompleteHumanView v)=>v.Military.OwnArmies[0];
        static BattleCompleteState Fight(EmpireCompleteHumanView v)=>v.Military.ActiveBattles[0];
        EmpireCompleteHumanView View(int seat=2,bool defender=true)
        {
            var v=live(seat,57);
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.WorldSeed=null;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            v.Meta.SeatObservationSequence=42;
            v.UnavailableSections.Clear();
            var a=Army(v);
            a.GoToDestinationTileIndex=a.GoToDestinationTurn=null;
            a.OwnCondition.HasGoToAction=a.OwnCondition.CanFurtherGoToAction=false;
            a.IsLocked=a.OwnCondition.IsLockedByBattle=true;
            a.ViewerBattleSlot=0;
            a.State="Idle";
            a.IsAutoExplore=false;
            for(int n=1;n<=3;n++)
            {
                var other=Army(live(seat,57));
                other.ArmyGuid=(ulong)(501+n);
                other.TileIndex=other.Column=10+n;
                foreach(var u in other.Units)u.UnitGuid+=(ulong)(10*n);
                other.OwnCondition.HasGoToAction=other.OwnCondition.CanFurtherGoToAction=false;
                other.GoToDestinationTileIndex=null;
                v.Military.OwnArmies.Add(other);
            }
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=4;
            int peer=(seat+1)%4;
            string role=defender?"Defender":"Attacker";
            v.Military.ActiveBattles.Add(new BattleCompleteState {
                BattleGuid=7788,ViewerBattleSlot=0,IsFinished=false,BattleState="Confirmation",
                AttackerEmpireIndex=defender?peer:seat,DefenderEmpireIndex=defender?seat:peer,
                AttackerMainArmyGuid=defender?8899UL:501UL,DefenderMainArmyGuid=defender?501UL:8899UL,
                ViewerTurn=new BattleViewerTurnDto {EmpireIndex=seat,ViewerRole=role,OwnGroupRole=role,
                    BattleState="Confirmation",OwnContenderVerified=true}
            });
            return v;
        }

        static Dictionary<string,string> Args(string raw)=>new() {["op"]="continue_routes",["armyIds"]=raw};
        static string Rejected(EmpireCompleteHumanView v,string raw="501")
        {
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("read","army_upkeep",Args(raw),v);
            Assert(cmd==null && error?.StartsWith("ERROR [RouteSelection] ",StringComparison.Ordinal)==true,
                "Expected a local RouteSelection rejection without a command.");
            return error!;
        }

        run("R277 route refusal cites only the current own participant and never infers a route outcome",()=>{
            for(int seat=0;seat<4;seat++)
            foreach(bool defender in new[]{false,true})
            {
                var v=View(seat,defender);
                Assert(Rejected(v)==Status(seat)+panel,"Bound own battle link or no-order explanation missing.");
                // No opponent identity, target, unit list or supposedly historical destination needed.
                var b=Fight(v);
                if(defender)b.AttackerMainArmyGuid=0;else b.DefenderMainArmyGuid=0;
                Assert(Rejected(v)==Status(seat)+panel,"A masked opponent changed the refusal.");
            }
            var free=View();
            Army(free).IsLocked=Army(free).OwnCondition.IsLockedByBattle=false;
            Army(free).ViewerBattleSlot=null;
            free.Military.ActiveBattles.Clear();
            Assert(Rejected(free)==Status(2)+" Refresh view_panel(tab=\"military\") before retrying.",
                "Unengaged army was referred to a battle.");
        });

        void Guard(string name,Action<EmpireCompleteHumanView> change)=>run("R277 route refusal fallback "+name,()=>{
            var v=View();
            change(v);
            Assert(Rejected(v)==old,"Unbound route or battle facts were disclosed.");
        });
        Guard("legacy",v=>v.Meta.BridgeVersion="0.6.19");
        Guard("missing observation",v=>v.Meta.SeatObservationSequence=null);
        Guard("missing capture",v=>v.Meta.CapturedAtUtc=default);
        Guard("missing load",v=>v.Meta.LoadId="");
        Guard("no game",v=>v.Meta.GameId="");
        Guard("dead seat",v=>v.Meta.IsAlive=false);
        Guard("foreign army",v=>Army(v).OwnerEmpireIndex=1);
        Guard("unavailable",v=>v.UnavailableSections.Add("Domain9.Military"));
        Guard("short roster",v=>v.Military.OwnArmiesTotalCount++);
        Guard("count drift",v=>v.Military.OwnArmyCount--);
        Guard("duplicate army",v=>v.Military.OwnArmies[1].ArmyGuid=501);
        Guard("unverified",v=>Army(v).OwnCondition.OwnRosterVerified=null);
        Guard("no members",v=>Army(v).Units.Clear());
        Guard("member count",v=>Army(v).UnitsTotalCount++);
        Guard("repeated member",v=>Army(v).Units[1].UnitGuid=601);
        Guard("cross-listed member",v=>v.Military.OwnArmies[1].Units[0].UnitGuid=601);
        Guard("ambiguous formation",v=>v.Military.OwnSquadrons.Add(new(){SquadronGuid=501,OwnerEmpireIndex=2}));
        Guard("inconsistent origin",v=>Army(v).Row++);
        Guard("missing active",v=>Army(v).OwnCondition.HasGoToAction=null);
        Guard("missing eligibility",v=>Army(v).OwnCondition.CanFurtherGoToAction=null);
        Guard("inconsistent continuation",v=>Army(v).OwnCondition.CanFurtherGoToAction=true);
        Guard("other missing active",v=>v.Military.OwnArmies[1].OwnCondition.HasGoToAction=null);
        Guard("other missing eligibility",v=>v.Military.OwnArmies[1].OwnCondition.CanFurtherGoToAction=null);
        Guard("remaining destination",v=>Army(v).GoToDestinationTileIndex=12);
        Guard("remaining ETA",v=>Army(v).GoToDestinationTurn=1);
        Guard("listed but cannot resume",v=>{
            Army(v).OwnCondition.HasGoToAction=true;
            Army(v).GoToDestinationTileIndex=11;
            Army(v).GoToDestinationTurn=2;
        });
        Guard("unlocked",v=>Army(v).IsLocked=false);
        Guard("unknown lock",v=>Army(v).OwnCondition.IsLockedByBattle=null);
        Guard("different lock",v=>Army(v).OwnCondition.IsLockedByBattle=false);
        Guard("unknown army slot",v=>Army(v).ViewerBattleSlot=null);
        Guard("different slot",v=>Fight(v).ViewerBattleSlot=1);
        Guard("absent battle",v=>v.Military.ActiveBattles.Clear());
        Guard("extra battle",v=>v.Military.ActiveBattles.Add(Fight(v)));
        Guard("masked battle",v=>Fight(v).BattleGuid=0);
        Guard("closed battle",v=>Fight(v).IsFinished=true);
        Guard("different state",v=>Fight(v).BattleState="Deployment");
        Guard("stale viewer state",v=>Fight(v).ViewerTurn.BattleState="Deployment");
        Guard("absent viewer",v=>Fight(v).ViewerTurn=null!);
        Guard("other viewer",v=>Fight(v).ViewerTurn.EmpireIndex=1);
        Guard("unverified contender",v=>Fight(v).ViewerTurn.OwnContenderVerified=false);
        Guard("other role",v=>Fight(v).ViewerTurn.ViewerRole="Reinforcement");
        Guard("other side",v=>Fight(v).ViewerTurn.OwnGroupRole="Attacker");
        Guard("other main",v=>Fight(v).DefenderMainArmyGuid=502);
        Guard("other owner",v=>Fight(v).DefenderEmpireIndex=0);
        Guard("both sides",v=>Fight(v).AttackerEmpireIndex=2);
        Guard("same main",v=>Fight(v).AttackerMainArmyGuid=501);

        run("R277 route refusal keeps the original selection contract",()=>{
            var v=View();
            foreach(string ids in new[]{"501,502","0501"," 501","8899"})
                Assert(Rejected(v,ids)==old,"Unbound or grouped input acquired an army-specific explanation.");
            Assert(!Rejected(v,"501,501").Contains("7788"),"Invalid input disclosed a battle.");
            var other=v.Military.OwnArmies[1];
            other.OwnCondition.HasGoToAction=other.OwnCondition.CanFurtherGoToAction=true;
            other.GoToDestinationTileIndex=15;
            other.GoToDestinationTurn=1;
            string options=Rejected(v);
            Assert(options.Contains("armyIds=\"502\"") && !options.Contains("7788"),
                "Existing complete selection was lost.");
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("ok","army_upkeep",Args("502"),v);
            Assert(error==null && cmd?.ActionType=="further_actions" && cmd.Parameters["armyIds"]=="502" &&
                cmd.Parameters["origins"]=="11","Complete selection no longer translated unchanged.");
        });

        EmpireCompleteHumanView Mixed(int seat=2)
        {
            var v=View(seat);
            v.Military.ActiveBattles.Clear();
            for(int i=0;i<2;i++){
                var a=v.Military.OwnArmies[i];
                a.State="Idle";a.IsLocked=a.OwnCondition.IsLockedByBattle=false;
                a.ViewerBattleSlot=null;a.IsAutoExplore=true;
                a.GoToDestinationTileIndex=15+i;a.GoToDestinationTurn=i;
                a.OwnCondition.HasGoToAction=true;
                a.OwnCondition.CanFurtherGoToAction=i==1;
            }
            return v;
        }
        static void NoCommand(string s)=>Assert(s.StartsWith("ERROR [RouteSelection] No order sent.") &&
            s.Contains("view_panel(tab=\"military\")") && !s.Contains("army_upkeep(") && !s.Contains("move_army") &&
            !s.Contains("arrived") && !s.Contains("7788") && !s.Contains("8899"),"Unsafe route correction.");

        run("R284 earlier bridges keep their route-selection response without group evidence",()=>{
            var v=Mixed();
            v.Meta.BridgeVersion="0.6.19";
            string legacy=Rejected(v);
            Assert(legacy.StartsWith("ERROR [RouteSelection] Use the complete current list") &&
                !legacy.Contains("Group readback") && !legacy.Contains("GoTo active."),
                "An earlier client was given an unsupported route reading.");
        });

        run("R284 a different eligible army is a reading, never a substitute order",()=>{
            for(int seat=0;seat<4;seat++){
                var v=Mixed(seat);
                string before=Rejected(v);
                NoCommand(before);
                Assert(before.Contains("GoTo active. This army cannot use continue_routes now.") &&
                    before.Contains("Only other armies are in the group.") &&
                    before.EndsWith($"Group readback T12 E{seat} F57 O42 armyIds=\"502\".") &&
                    !before.Contains("501") && !before.Contains("503"),"Selection and current group conflated.");
                var proof=ToolDeliveryProof.Capture(before,seat,12,v,v,"army_upkeep");
                Assert(proof is {InputFrame:57,ReturnedFrame:57,InputObservation:42,ReturnedObservation:42,March:null} &&
                    proof.HasFullBody(before) && proof.HasFullBody(before+"\nReminder") &&
                    !proof.HasFullBody(before.Replace("502","501")) && !proof.HasFullBody(before[..^1]),
                    "Readback did not bind the same-view rejection.");
                var second=v.Military.OwnArmies[1];
                second.GoToDestinationTileIndex=Army(v).GoToDestinationTileIndex;
                Assert(Rejected(v)==before,"A common destination changed the selected army.");
                var (error,action)=SimulationOrderToolHandler.TranslateToBridgeCommand("ok","army_upkeep",Args("502"),v);
                Assert(error==null && action?.ActionType=="further_actions" && action.Parameters.Count==2 &&
                    action.Parameters["armyIds"]=="502" && action.Parameters["origins"]=="11","Eligible group changed.");
                v.Meta.SeatObservationSequence++;
                Army(v).OwnCondition.CanFurtherGoToAction=true;
                second.OwnCondition.CanFurtherGoToAction=false;
                string after=Rejected(v,"502");
                NoCommand(after);
                Assert(after.EndsWith("F57 O43 armyIds=\"501\".") && !after.Contains("502"),"Stale group reused.");
                Army(v).OwnCondition.CanFurtherGoToAction=false;
                Assert(Rejected(v)==old,"Empty selection changed.");
            }
        });
        run("R284 subset, superset, partial overlap and disjoint groups stay distinct",()=>{
            var v=Mixed();var third=v.Military.OwnArmies[2];
            third.OwnCondition.HasGoToAction=third.OwnCondition.CanFurtherGoToAction=true;
            third.GoToDestinationTileIndex=17;third.GoToDestinationTurn=2;
            foreach(var (ids,reason) in new[]{("502","includes additional armies"),("501,502,503","excludes some requested armies."),
                ("501,503","excludes some requested armies and includes others"),("504","none of the requested armies")}){
                string read=Rejected(v,ids);NoCommand(read);
                Assert(read.Contains(reason) && read.EndsWith("armyIds=\"502,503\"."),"Mismatched group scope.");
            }
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("ok","army_upkeep",Args("503,502"),v);
            Assert(error==null && cmd?.ActionType=="further_actions" && cmd.Parameters["armyIds"]=="502,503" &&
                cmd.Parameters["origins"]=="11,12","An exact group in a different order failed.");
        });
        run("R284 ambiguous route selections and incomplete observations disclose no replacement group",()=>{
            void Generic(EmpireCompleteHumanView v,string ids="501"){
                var s=Rejected(v,ids);
                Assert(!s.Contains("armyIds=") && !s.Contains("army_upkeep(") && !s.Contains("GoTo active") &&
                    !s.Contains("8899") && !s.Contains("7788"),"Unverified or foreign IDs echoed.");
            }
            foreach(var raw in new[]{"8899","501,8899","0501"," 501","501,501"})Generic(Mixed(),raw);
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.CapturedAtUtc=default,v=>v.Meta.LoadId="",
                v=>v.UnavailableSections.Add("Domain9.Military"),v=>v.Military.OwnArmiesTotalCount++,
                v=>v.Military.OwnArmyCount--,v=>Army(v).OwnCondition.HasGoToAction=null,
                v=>Army(v).OwnCondition.CanFurtherGoToAction=null,v=>Army(v).OwnerEmpireIndex=1,
                v=>v.Military.OwnArmies[1].OwnCondition.OwnRosterVerified=false,
                v=>v.Military.OwnArmies[1].IsLocked=true,v=>v.Military.OwnArmies[1].OwnCondition.IsLockedByBattle=true,
                v=>v.Military.OwnArmies[2].OwnCondition.CanFurtherGoToAction=true
            }){var v=Mixed();change(v);Generic(v);}
        });
    }
}
