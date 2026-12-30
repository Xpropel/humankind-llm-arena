using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAxisDirections290(Action<string,Action> run)
    {
        static IdeologicalAxisDto Axis(string id="IdeologicalAxis_Order",string label="Order") =>
            new(){AxisName=id,LocalizedAxisName=label,OrientationName="Republican",IsActive=true};
        static EmpireCompleteHumanView Current()
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.EmpireIndex=3; m.Turn=10; m.SandboxFrame=124; m.SeatObservationSequence=14;
            m.BridgeVersion="0.6.20"; m.GameId="world"; m.LoadId="current"; m.IsAlive=true;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(3);
            v.CultureAndCivics.AxesUnlocked=true;
            v.CultureAndCivics.IdeologicalAxes.Add(Axis());
            v.CultureAndCivics.IdeologicalAxes.Add(Axis("IdeologicalAxis_Geopolitic","Geopolitical"));
            return v;
        }
        static DefinitionInspectionRequestDto Request(string type="ideology",string name="Order") =>
            new(){DefinitionType=type,DefinitionName=name};
        static DefinitionInspectionDto Missing(DefinitionInspectionRequestDto r) => new(){
            GameId="world",LoadId="current",ViewerEmpireIndex=3,Turn=10,SandboxFrame=124,
            DefinitionName=r.DefinitionName,DefinitionType=r.DefinitionType,ChoiceName=r.ChoiceName,
            FailureReason="DefinitionNotFound",Message="No such definition."};
        static string Feedback(DefinitionInspectionRequestDto r,EmpireCompleteHumanView v,
            Action<DefinitionInspectionDto>? change=null)
        {
            var miss=Missing(r);
            change?.Invoke(miss);
            return PlayerLookupRecovery.Hint(r,miss,v,"DefinitionNotFound");
        }
        run("R290 definition: separate unit cards from city recruitment without dropping the supplied context",()=>{
            var v=Current();
            var args=new Dictionary<string,string>{
                ["definitionType"]="unit",["definitionName"]="LandUnit_Example",["contextCityId"]="100"};
            var result=DefinitionInspectFormatter.BuildInspectionRequest(args,v);
            Assert(result.Request==null && result.ErrorCode=="ContextType" &&
                result.Error?.Contains("omit contextCityId, contextArmyId and contextUnitId")==true &&
                result.Error.Contains("<cityId>:units") && args["contextCityId"]=="100",
                "Unit request dropped a context or failed to explain base and recruitment reads.");
            args.Remove("contextCityId");
            Assert(DefinitionInspectFormatter.BuildInspectionRequest(args,v).Request?.DefinitionName=="LandUnit_Example",
                "A base unit inspection gained a city requirement.");
            args["definitionType"]="ideology"; args["contextCityId"]="100";
            var unrelated=DefinitionInspectFormatter.BuildInspectionRequest(args,v);
            Assert(unrelated.Request==null && unrelated.ErrorCode=="ContextType" &&
                unrelated.Error?.Contains("base unit")==false,"Unrelated lookup got recruitment advice.");
        });
        foreach(string kind in new[]{"ideology","ideologySection"})
        {
            run("R290 axis: "+kind+" misses point to the current axis and keep the denial",()=>{
                var v=Current();
                var r=Request(kind);
                var miss=Missing(r);
                var response=DefinitionInspectFormatter.FormatFailureForInput(r,miss,v);
                var plain=DefinitionInspectFormatter.FormatFailure(miss,v);
                Assert(response.ErrorCode=="DefinitionNotFound" && response.Text.StartsWith(plain.Text,StringComparison.Ordinal) &&
                    response.Text.Contains("definitionName=\"IdeologicalAxis_Order\"") &&
                    !response.Text.Contains("IdeologicalAxis_Geopolitic") && r.DefinitionName=="Order" && !miss.Succeeded,
                    "The visible axis did not recover a failed label lookup.");
                string foreign=Feedback(Request(kind,"Geopolitical"),v);
                Assert(foreign.Contains("definitionName=\"IdeologicalAxis_Geopolitic\"") &&
                    !foreign.Contains("IdeologicalAxis_Geopolitical"),"A display label was concatenated into an ID.");
            });
        }
        run("R290 axis: abbreviated prefix requires one exact visible suffix and cannot select a band",()=>{
            var v=Current();
            var r=Request("ideology","Ideology_Geopolitic");
            Assert(Feedback(r,v).Contains("definitionName=\"IdeologicalAxis_Geopolitic\"") &&
                !Feedback(r,v).Contains("IdeologicalAxis_Order"),"Mismatched axis prefix was not recovered precisely.");
            foreach(string miss in new[]{"Ideology_Geo","Ideology_Geopolitical","ideology_Geopolitic","Ideology_Geopolitic_Left",
                "Ideology_Geopolitic:1","Ideology_Economic","IdeologicalAxis_Geopolitic"})
                Assert(Feedback(Request("ideology",miss),v)=="","An absent or ambiguous variant was guessed.");
            v.CultureAndCivics.IdeologicalAxes[0].LocalizedAxisName=r.DefinitionName;
            Assert(Feedback(r,v)=="","A label and suffix naming different axes were treated as one.");
        });
        run("R290 axis: stale cards and altered inputs never get directions",()=>{
            foreach(var mutation in new Action<DefinitionInspectionDto>[]{
                d=>d.Succeeded=true,d=>d.CacheHit=true,d=>d.ViewerEmpireIndex=0,d=>d.GameId="other",d=>d.LoadId="previous",
                d=>d.Turn++,d=>d.SandboxFrame--,d=>d.SandboxFrame++,d=>d.DefinitionName="order",d=>d.DefinitionType="status",
                d=>d.Message="AmbiguousDefinition",d=>d.FailureReason="TimedOut",d=>d.FailureReason="UnknownDefinition"})
                Assert(Feedback(Request(),Current(),mutation)=="","Stale or inapplicable evidence produced an axis ID.");
            foreach(var change in new Action<DefinitionInspectionRequestDto>[]{
                r=>r.ContextTileIndex=0,r=>r.ContextArmyId="234",r=>r.ContextCityId="155",r=>r.ContextUnitId="345",
                r=>r.ChoiceName="Republican",r=>r.DurationTurns=1})
            {
                var r=Request();
                change(r);
                Assert(Feedback(r,Current())=="","An ID was recommended for a contextual request.");
            }
        });
        run("R290 axis: no guesses from a partial, locked, unsafe or nonunique player page",()=>{
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.CultureAndCivics.AxesUnlocked=null,v=>v.CultureAndCivics.AxesUnlocked=false,
                v=>v.CultureAndCivics.IdeologicalAxes.Clear(),v=>v.CultureAndCivics.IdeologicalAxes[0].IsActive=false,
                v=>v.CultureAndCivics.IdeologicalAxes.Add(Axis("IdeologicalAxis_Another","Order")),
                v=>v.CultureAndCivics.IdeologicalAxes.Add(Axis("IdeologicalAxis_Order","Unrelated")),
                v=>v.CultureAndCivics.IdeologicalAxes.Add(null!),
                v=>v.CultureAndCivics.IdeologicalAxes[0].AxisName="IdeologicalAxis_Bad\nKey",
                v=>v.CultureAndCivics.IdeologicalAxes[0].AxisName="Civics_Order"})
            {
                var v=Current();
                change(v);
                Assert(Feedback(Request(),v)=="","Untrusted player data supplied a definition name.");
            }
            foreach(string name in new[]{"order","Order:0","Order ","IdeologicalAxis_Order","Social","Republican"})
                Assert(Feedback(Request("ideology",name),Current())=="","A partial, absent or canonical input was relabeled.");
        });
        run("R290 axis: detailed civics show a valid engine key once, compact headers stay short",()=>{
            var v=Current();
            var cc=v.CultureAndCivics;
            var details=LiveSocietyReadout.Summary(cc,true,true);
            Assert(details.Split("IdeologicalAxis_Order").Length==2 && details.Contains("IdeologicalAxis_Geopolitic") &&
                !LiveSocietyReadout.Summary(cc,false,true).Contains("IdeologicalAxis_Order"),"Wrong detail scope.");
            cc.AxesUnlocked=false;
            Assert(!LiveSocietyReadout.Summary(cc,true,true).Contains("IdeologicalAxis_"),"Locked view leaked an ID.");
            Assert(!LiveSocietyReadout.Axis(Axis("IdeologicalAxis_Bad\nKey"),true).Contains("Bad"),"Unsafe ID in display.");
        });
    }
}
