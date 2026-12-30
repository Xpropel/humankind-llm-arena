using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFixedCivicTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame(bool enacted,int direction)
        {
            var v=BuildBaseEra1View();var m=v.Meta;
            m.EmpireIndex=1;m.Turn=40;m.IsAlive=true;m.GameId="stage";m.LoadId="first";
            m.WorldSeed=null;m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=enacted?342:339;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(enacted?3:1);
            m.SeatObservationSequence=enacted?86:85;
            var name=direction<0?"Low":"High";
            var axis=new IdeologicalAxisDto{AxisName="Order",LocalizedAxisName="Order",IsActive=true,
                Value=direction*10,SectionIndex=0,OrientationName=name,
                Sections=[new(){Minimum=-10,Maximum=-1,Orientation="Low",SectionIndex=0},
                    new(){Minimum=0,Maximum=0,Orientation="Middle",SectionIndex=0},
                    new(){Minimum=1,Maximum=10,Orientation="High",SectionIndex=0}]};
            v.CultureAndCivics.IdeologicalAxes=[axis];
            v.CultureAndCivics.Civics=[new(){
                DefinitionName="Statute",Status=enacted?"Enacted":"Available",CanEnactNow=!enacted,
                ActivateFailureFlags=enacted?"MustBeAvailable":"None",ActiveChoiceName=enacted?"Choice1":"",
                Choices=[new(){Name="Choice1",ChoiceIndex=1,ShiftAxis="Order",ShiftDelta=direction*5},
                    new(){Name="Choice0",ChoiceIndex=0,ShiftAxis="Order",ShiftDelta=-direction*5}]}];
            return v;
        }
        static string Check(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
            SimulationOrderToolHandler.UnchangedCivicLimit(a,b,a.CultureAndCivics.Civics.Single(),
                b.CultureAndCivics.Civics.Single(),new(){{"civicName","Statute"},{"choiceIndex","1"}});
        run("R267 civic. Both exact endpoints report the selected shift and zero observed movement",()=>{
            foreach(int s in new[]{-1,1}){
                var a=Frame(false,s);var b=Frame(true,s);
                b.CultureAndCivics.Civics[0].Choices.Reverse();
                string note=Check(a,b);
                Assert(note.Contains(s<0?"lower limit -10. Selected shift -5":"upper limit 10. Selected shift +5") &&
                    note.Contains(s<0?"observed change 0 (-10 -> -10).":"observed change 0 (10 -> 10)."),
                    "Wrong limit or unmeasured movement.");
                b.CultureAndCivics.IdeologicalAxes[0].Value-=s;
                Assert(Check(a,b)=="","A real change was presented as stationary.");
            }
        });
        run("R267 civic. No boundary explanation from a switched law, malformed bands or unbound view",()=>{
            foreach(var mutation in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.LoadId="new",x=>x.Meta.EmpireIndex=0,x=>x.Meta.Turn=41,
                x=>x.Meta.SeatObservationSequence=85,x=>x.Meta.SandboxFrame=339,
                x=>x.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch,
                x=>x.CultureAndCivics.IdeologicalAxes[0].OrientationName="Other",
                x=>x.CultureAndCivics.IdeologicalAxes[0].SectionIndex=1,
                x=>x.CultureAndCivics.IdeologicalAxes[0].Sections[1].Minimum=1,
                x=>x.CultureAndCivics.IdeologicalAxes.Add(x.CultureAndCivics.IdeologicalAxes[0]),
                x=>x.CultureAndCivics.Civics[0].Choices.Clear(),
                x=>x.CultureAndCivics.Civics[0].Choices[0].ShiftDelta=5,
                x=>x.CultureAndCivics.Civics[0].Choices[1].Name="Switched",
                x=>x.CultureAndCivics.Civics[0].ActivateFailureFlags="Other"})
            {
                var a=Frame(false,-1);var b=Frame(true,-1);mutation(b);
                Assert(Check(a,b)=="","Unbound limit.");
            }
            foreach(int delta in new[]{0,5,-21,int.MinValue}){
                var a=Frame(false,-1);var b=Frame(true,-1);
                foreach(var v in new[]{a,b})v.CultureAndCivics.Civics[0].Choices[0].ShiftDelta=delta;
                Assert(Check(a,b)=="","The direction and magnitude do not prove a fixed limit.");
            }
        });
    }
}
