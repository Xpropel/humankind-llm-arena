using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOwnMemberTests(Action<string,Action> run)
    {
        static ArmyCompleteState Formation(ulong id,params ulong[] units)=>new(){
            ArmyGuid=id,OwnerEmpireIndex=2,UnitsTotalCount=units.Length,
            OwnCondition=new(){OwnRosterVerified=true},
            Units=units.Select(u=>new UnitCompleteState{UnitGuid=u,DefinitionName="Soldier"}).ToList()};
        static EmpireCompleteHumanView Build(bool later)
        {
            var result=new EmpireCompleteHumanView();
            var m=result.Meta;
            m.GameId="TestMatch";m.LoadId="Trial";m.BridgeVersion="0.6.20";m.IsAlive=true;
            m.Turn=149;m.EmpireIndex=2;m.NumberOfMajorEmpires=4;m.WorldWidth=70;m.WorldHeight=40;
            m.SandboxFrame=later?278:264;m.SeatObservationSequence=later?115:113;
            m.CapturedAtUtc=new DateTimeOffset(2026,12,27,7,0,later?1:0,TimeSpan.Zero);
            var army=result.Military;
            army.OwnArmies=later?[Formation(31,9,1),Formation(32,5,2)]:
                [Formation(30,2,1),Formation(31,9),Formation(32,5)];
            army.OwnArmyCount=army.OwnArmiesTotalCount=army.OwnArmies.Count;
            return result;
        }
        static OwnArmyMembership? Capture(EmpireCompleteHumanView? v)=>OwnArmyMembership.Capture(v,2,149);
        static string? Find(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>Capture(a)?.Retained(Capture(b),30);
        static ToolSessionContext Start(EmpireCompleteHumanView v)
        {
            var ctx=new ToolSessionContext(149,2,new ArenaMatchConfig(),null!,null!,null!);
            ctx.SeedMidTurnAlertBaseline(v);
            return ctx;
        }
        const string moved="OWN ARMY MEMBERS RELOCATED",lost="OWN ARMY LOST ALERT";
        run("Roster 190: evidence is copied, ordered and restricted to the units of the missing formation",()=>{
            var before=Build(false);var after=Build(true);var old=Capture(before)!;var live=Capture(after);
            before.Military.OwnArmies.Clear();after.Military.OwnArmies[0].Units.Clear();
            var msg=old.Retained(live,30);
            Assert(msg!=null && msg.Contains("unitId=1 now in own armyId=31, unitId=2 now in own armyId=32") &&
                msg.Contains("F264 -> F278") && !msg.Contains("unitId=9") && !msg.Contains("unitId=5"),"member links");
            Assert(old.Retained(live,32)==null && old.Retained(live,42)==null &&
                old.Retained(null,30)==null && Capture(null)==null,"missing membership");
        });
        run("Roster 190: first verified move is reported once and survives a repeated published frame",()=>{
            var a=Build(false);var b=Build(true);b.Meta.SandboxFrame=a.Meta.SandboxFrame;
            var ctx=Start(a);var text=ctx.BuildSimultaneousMidTurnAlertIfChanged(b);
            Assert(text.Contains(moved) && !text.Contains(lost) && text.Contains("F264 -> F264"),"incorrect classification");
            Assert(!ctx.BuildSimultaneousMidTurnAlertIfChanged(b).Contains(moved),"repeated transition");
            var silent=Start(a);
            Assert(!silent.BuildSimultaneousMidTurnAlertIfChanged(b,true).Contains(moved) &&
                !silent.BuildSimultaneousMidTurnAlertIfChanged(b).Contains(moved),"own edit repeated");
        });
        run("Roster 190: pending transfer does not assert either destruction or survival",()=>{
            var b=Build(true);b.Military.OwnArmies[1].Units[1].UnitGuid=88;
            var text=Start(Build(false)).BuildSimultaneousMidTurnAlertIfChanged(b);
            Assert(!text.Contains(moved) && text.Contains("Cause and unit survival are unconfirmed") &&
                !text.Contains("destroyed/removed"),"unsupported cause");
        });
        run("Roster 190: a verified third party loan has priority",()=>{
            var a=Build(false);var b=Build(true);
            b.Economy.MercenaryInfos.Add(new(){ArmyGuid=30,LenderEmpireIndex=2,RenterEmpireIndex=3,
                BattleThirdPartyReinforcement=true,NumberOfTurnRemaining=1,TurnWhenRentingStarted=149});
            var text=Start(a).BuildSimultaneousMidTurnAlertIfChanged(b);
            Assert(text.Contains("loaned to E3") && !text.Contains(moved) && !text.Contains(lost),"loan priority");
        });
        var cases=new (string,Action<EmpireCompleteHumanView>)[]{
            ("wrong seat",v=>v.Meta.EmpireIndex=0),("unknown seat",v=>v.Meta.NumberOfMajorEmpires=2),
            ("other setup",v=>v.Meta.NumberOfMajorEmpires=3),("turn",v=>v.Meta.Turn++),
            ("game",v=>v.Meta.GameId="other"),("load",v=>v.Meta.LoadId="other"),
            ("width",v=>v.Meta.WorldWidth++),("height",v=>v.Meta.WorldHeight=0),
            ("wrap",v=>v.Meta.WorldWrap=!v.Meta.WorldWrap),("bridge",v=>v.Meta.BridgeVersion="test"),
            ("defeated",v=>v.Meta.IsAlive=false),("old frame",v=>v.Meta.SandboxFrame=263),
            ("repeat observation",v=>v.Meta.SeatObservationSequence=113),("older observation",v=>v.Meta.SeatObservationSequence=102),
            ("clock",v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(-1)),
            ("missing clock",v=>v.Meta.CapturedAtUtc=default),("partial",v=>v.Military.OwnArmiesTotalCount++),
            ("inconsistent count",v=>v.Military.OwnArmyCount--),("missing army",v=>v.Military.OwnArmies[0]=null!),
            ("duplicate army",v=>v.Military.OwnArmies[1].ArmyGuid=31),
            ("old army present",v=>v.Military.OwnArmies[1].ArmyGuid=30),
            ("null army ID",v=>v.Military.OwnArmies[0].ArmyGuid=0),("foreign",v=>v.Military.OwnArmies[0].OwnerEmpireIndex=3),
            ("unknown roster",v=>v.Military.OwnArmies[0].OwnCondition!.OwnRosterVerified=null),
            ("truncated",v=>v.Military.OwnArmies[0].UnitsTotalCount++),
            ("null member",v=>v.Military.OwnArmies[0].Units[1]=null!),
            ("null id",v=>v.Military.OwnArmies[0].Units[1].UnitGuid=null),
            ("zero id",v=>v.Military.OwnArmies[0].Units[1].UnitGuid=0),
            ("reused id",v=>v.Military.OwnArmies[0].Units[0].UnitGuid=1),
            ("missing member",v=>v.Military.OwnArmies[0].Units[1].UnitGuid=45),
            ("collision",v=>v.Military.OwnArmies[0].Units[0].UnitGuid=32),
            ("upgrade",v=>v.Military.OwnArmies[0].Units[1].DefinitionName="Soldier2"),
            ("blank",v=>v.Military.OwnArmies[0].Units[1].DefinitionName=" ")
        };
        foreach(var (name,mutate) in cases)run("Roster 190: refuse "+name,()=>{
            var a=Build(false);var b=Build(true);mutate(b);
            Assert(Find(a,b)==null,"invalid attribution");
        });
    }
}
