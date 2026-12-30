using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunStrengthReadback259(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Point()
        {
            var v=FieldView(1);
            var m=v.Meta;
            m.EmpireIndex=1; m.NumberOfMajorEmpires=4; m.IsAlive=true;
            m.BridgeVersion=ArenaRelease.Current; m.Turn=26; m.SandboxFrame=146;
            m.GameId="g"; m.LoadId="l"; m.SeatObservationSequence=66;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(10);
            v.UnavailableSections.Clear();
            v.Military=new(){OwnArmyCount=2,OwnArmiesTotalCount=2,TotalCombatStrength=255,
                GroundCombatStrength=255,NavalCombatStrength=0,AerialCombatStrength=0,
                OwnArmies=[
                    new(){ArmyGuid=100,OwnerEmpireIndex=1,UnitsTotalCount=2,CombatStrength=232,CombatStrengthExact=232,
                        OwnCondition=new(){OwnRosterVerified=true},
                        Units=[new(){UnitGuid=101,CombatStrength=110,CombatStrengthExact=110},
                            new(){UnitGuid=102,CombatStrength=122,CombatStrengthExact=122}]},
                    new(){ArmyGuid=1771,OwnerEmpireIndex=1,UnitsTotalCount=1,CombatStrength=15,CombatStrengthExact=15,
                        IsOnWater=true,OwnCondition=new(){OwnRosterVerified=true},
                        Units=[new(){UnitGuid=1634,CombatStrength=15,CombatStrengthExact=15}]}]};
            return v;
        }
        run("SR37 total strength and two independent sums in one own view",()=>{
            var v=Point();
            string note=EnginePanelInspector.OwnStrengthNote(v);
            Assert(note.Contains("F146 observation 66") && note.Contains("255 total strength") &&
                note.Contains("2 listed armies gives 247") && note.Contains("3 units") &&
                v.Military.TotalCombatStrength==255,"original aggregate or roster delta lost");
            v.Meta.SeatObservationSequence=67;
            v.Military.TotalCombatStrength=v.Military.GroundCombatStrength=247;
            Assert(EnginePanelInspector.OwnStrengthNote(v)=="","held a prior warning across observations");
        });
        run("SR37 incomplete, ambiguous and out-of-scope military totals never get a derived reading",()=>{
            Action<EmpireCompleteHumanView>[] mutate=[
                v=>v.UnavailableSections.Add("Domain9.Military"),v=>v.Meta.SeatObservationSequence=0,
                v=>v.Meta.GameId="",v=>v.Meta.LoadId="",v=>v.Meta.CapturedAtUtc=default,
                v=>v.Meta.IsAlive=false,v=>v.Meta.Turn=0,v=>v.Meta.EmpireIndex=3,
                v=>v.Military.OwnSquadrons.Add(new()),v=>v.Military.AerialCombatStrength=null,
                v=>v.Military.NavalCombatStrength=8,v=>v.Military.GroundCombatStrength=null,
                v=>v.Military.TotalCombatStrength=v.Military.GroundCombatStrength=float.PositiveInfinity,
                v=>v.Military.TotalCombatStrength=v.Military.GroundCombatStrength=float.NaN,
                v=>v.Military.OwnArmyCount=1,v=>v.Military.OwnArmiesTotalCount=3,
                v=>v.Military.OwnArmies[1].ArmyGuid=100,v=>v.Military.OwnArmies[1].OwnerEmpireIndex=2,
                v=>v.Military.OwnArmies[1].OwnCondition.OwnRosterVerified=false,
                v=>v.Military.OwnArmies[1].UnitsTotalCount=2,v=>v.Military.OwnArmies[0].CombatStrengthExact=231,
                v=>v.Military.OwnArmies[1].Units[0].UnitGuid=101,v=>v.Military.OwnArmies[1].Units[0].UnitGuid=null,
                v=>v.Military.OwnArmies[1].Units[0].CombatStrengthExact=null,
                v=>v.Military.OwnArmies[1].Units[0].CombatStrengthExact=decimal.MaxValue,
                v=>v.Military.OwnArmies[1].Units[0].CombatStrength=14
            ];
            for(int i=0;i<mutate.Length;i++){
                var v=Point(); mutate[i](v);
                Assert(EnginePanelInspector.OwnStrengthNote(v)=="","invalid roster "+i);
            }
        });
    }
}
