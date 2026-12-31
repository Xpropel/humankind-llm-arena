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

        static (OrderOutcomeKind Outcome,string Feedback) Enact(int from,int shift,int to,
            Action<EmpireCompleteHumanView,EmpireCompleteHumanView>? edit=null)
        {
            EmpireCompleteHumanView Page(bool enacted,int value)
            {
                var v=Frame(enacted,Math.Sign(value));
                v.Meta.EmpireGuid=11;v.Meta.NumberOfMajorEmpires=4;
                int raw=enacted?75250:100000;
                v.Economy.FixedPointScale=1000;v.Economy.InfluenceStockRaw=raw;
                v.Economy.InfluenceStockExact=raw/1000m;v.Economy.InfluenceStock=(float)(raw/1000m);
                var book=v.CultureAndCivics;
                book.CanAffordEnactCivic=true;book.EnactCivicInfluenceCostExact=enacted?32m:24.75m;
                book.IdeologicalAxes[0].Value=value;
                var law=book.Civics[0];
                law.LocalizedActiveChoiceName=enacted?"New policy":"";
                law.Choices[0].ShiftDelta=shift;
                if(enacted)law.Choices.Reverse();
                return v;
            }
            var a=Page(false,from);var b=Page(true,to);
            edit?.Invoke(a,b);
            var cmd=new GameActionCommandDto{ActionId="civic",ActionType="activate_civic",
                Parameters=new(){{"civicName","Statute"},{"choiceIndex","1"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderActivateCivic",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,b);
        }
        const string caution="Player readings may include earlier or concurrent effects.";
        const string clamp="(Sections=3, clamped at axis pole `[-10..+10]`)";
        const string limit="(Sections=3, at axis limit `[-10..+10]`)";
        const string price=" | Selected choiceIndex=1, pre-order quote 24.75 Influence, balance 100 -> 75.25. Quote agrees with the net decrease.";
        run("R300 civic. Exact endpoints preserve both player values and distinguish the listed shift",()=>{
            foreach(int s in new[]{-1,1}){
                var (outcome,text)=Enact(s*4,s*6,s*10);
                string values=$"Previous value={s*4} -> Order value={s*10}, orientation={(s<0?"Low":"High")}";
                Assert(outcome==OrderOutcomeKind.Applied && text.Contains(values) && text.Contains(limit) &&
                    text.Contains(s<0?", listed shift -6":", listed shift +6") && !text.Contains("clamped") &&
                    text.Split(caution,StringSplitOptions.None).Length==2 && text.EndsWith(price,StringComparison.Ordinal),
                    "An exact endpoint became an overshoot or lost the price and observed values.");
            }
        });
        run("R300 civic. Only a strict overshoot keeps the original clamp marker",()=>{
            foreach(int s in new[]{-1,1}){
                var (outcome,text)=Enact(s*5,s*6,s*10);
                Assert(outcome==OrderOutcomeKind.Applied && text.Contains(clamp) && !text.Contains(limit) &&
                    text.Contains(s<0?", listed shift -6":", listed shift +6") && text.Contains(caution) &&
                    text.EndsWith(price,StringComparison.Ordinal),"Lost the verified overshoot or price suffix.");
                var stationary=Enact(s*10,s*6,s*10);
                Assert(stationary.Outcome==OrderOutcomeKind.Applied && stationary.Feedback.Contains("observed change 0") &&
                    !stationary.Feedback.Contains(caution) && !stationary.Feedback.Contains("IdeologyShift="),
                    "A stationary pole acquired a movement claim.");
            }
            var interior=Enact(4,3,7);
            Assert(interior.Outcome==OrderOutcomeKind.Applied && interior.Feedback.Contains("listed shift +3") &&
                interior.Feedback.Contains(caution) && !interior.Feedback.Contains(limit) && !interior.Feedback.Contains(clamp),
                "An interior change acquired an endpoint.");
        });
        run("R300 civic. A concurrent change cannot borrow the selected shift or the clamp label",()=>{
            var (outcome,text)=Enact(4,6,10,(a,b)=>{
                foreach(var v in new[]{a,b}){
                    var other=Frame(v==b,1).CultureAndCivics.IdeologicalAxes[0];
                    other.AxisName=other.LocalizedAxisName="Other";
                    other.Value=v==a?9:10;
                    v.CultureAndCivics.IdeologicalAxes.Add(other);
                }
            });
            Assert(outcome==OrderOutcomeKind.Applied && text.Contains("Previous value=9 -> Other value=10") &&
                text.Split(", listed shift ",StringSplitOptions.None).Length==2 &&
                text.Split(caution,StringSplitOptions.None).Length==2 && !text.Contains("clamped"),
                "An unrelated axis borrowed the selected change.");
            Assert(!Enact(5,4,10).Feedback.Contains("clamped") && !Enact(5,-6,10).Feedback.Contains("clamped"),
                "An endpoint alone proved clipping.");
        });
        run("R300 civic. Follow the published ruler and preserve the legacy receipt",()=>{
            static void Scale(EmpireCompleteHumanView a,EmpireCompleteHumanView b)
            {
                foreach(var v in new[]{a,b}){
                    var rows=v.CultureAndCivics.IdeologicalAxes[0].Sections;
                    rows[0].Minimum=-8;rows[2].Maximum=8;
                }
            }
            Assert(Enact(2,6,8,Scale).Feedback.Contains("at axis limit `[-8..+8]`") &&
                Enact(3,6,8,Scale).Feedback.Contains("clamped at axis pole `[-8..+8]`"),
                "The endpoint was assumed instead of read.");
            var old=Enact(4,6,10,(a,b)=>a.Meta.BridgeVersion=b.Meta.BridgeVersion="0.6.19");
            Assert(old.Outcome==OrderOutcomeKind.Applied && old.Feedback.Contains(clamp) &&
                !old.Feedback.Contains("listed shift") && !old.Feedback.Contains(caution),
                "An older reading acquired the new wording.");
        });
        run("R300 civic. Missing or contradictory evidence never supplies a clamp",()=>{
            foreach(var edit in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[]{
                (a,b)=>a.CultureAndCivics.IdeologicalAxes.Clear(),
                (a,b)=>b.CultureAndCivics.IdeologicalAxes[0].Sections.Clear(),
                (a,b)=>a.CultureAndCivics.IdeologicalAxes[0].Sections[2].Maximum=11,
                (a,b)=>b.CultureAndCivics.IdeologicalAxes[0].OrientationName="Unknown",
                (a,b)=>a.CultureAndCivics.IdeologicalAxes.Add(a.CultureAndCivics.IdeologicalAxes[0]),
                (a,b)=>b.CultureAndCivics.Civics[0].Choices[1].ShiftDelta=4,
                (a,b)=>a.CultureAndCivics.Civics[0].Choices[0].ShiftAxis="Other",
                (a,b)=>b.CultureAndCivics.Civics[0].Choices.Clear()})
            {
                var check=Enact(5,6,10,edit);
                Assert(check.Outcome==OrderOutcomeKind.Applied && !check.Feedback.Contains("clamped") &&
                    check.Feedback.EndsWith(price,StringComparison.Ordinal),"Scale uncertainty changed the order verdict.");
            }
            Assert(Enact(5,6,10,(a,b)=>b.Meta.LoadId="other").Outcome==OrderOutcomeKind.PendingOrUnverified &&
                Enact(5,6,10,(a,b)=>b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "A new label relaxed an existing observation guard.");
        });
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
