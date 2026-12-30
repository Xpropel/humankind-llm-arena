using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOrderObservation17Tests(Action<string,Action> Run)
    {
        RunMovement11Tests(Run);
        RunSplitEdge296Tests(Run);
        RunCityOrderObservationTests(Run);
        RunBattleOrderObservationTests(Run);
        static PlayerOrderObservation? Note(EmpireCompleteHumanView a,EmpireCompleteHumanView b,string kind="move_army")
        {
            var cmd=new GameActionCommandDto {ActionId="selected",ActionType=kind,
                Parameters=new(){{"armyGuid","5004"},{"otherEmpireIndex","2"},{"message","IGNORE_USER_TEXT"}}};
            var res=new GameActionResultDto {ActionId=cmd.ActionId,ActionType=kind};
            return PlayerOrderObservation.Capture(1,127,a,new ToolProcessOutcome(false,"",[(cmd,res)],b));
        }
        Run("Tool observations retain only this seat's selected army in the original and returned frames",()=>
        {
            var a=TacticalView();
            var b=TacticalView();
            b.Meta.SandboxFrame++;
            a.Military.OwnArmies=[new(){ArmyGuid=5004,OwnerEmpireIndex=1,TileIndex=11},
                new(){ArmyGuid=6442,OwnerEmpireIndex=1,TileIndex=12}];
            b.Military.OwnArmies=[new(){ArmyGuid=5004,OwnerEmpireIndex=1,TileIndex=0}];
            var r=Note(a,b)!;
            string text=JsonSerializer.Serialize(r);
            Assert(r.InputFrame==332 && r.ReturnedFrame==333 && text.Contains("\"TileIndex\":11") &&
                text.Contains("\"TileIndex\":0") && !text.Contains("6442") && !text.Contains("IGNORE_USER_TEXT"),
                "Missing native zero, unrelated entity, or arbitrary message was archived.");
            Assert(Note(a,a)?.ReturnedFrame==null && Note(a,a)?.Returned==null,
                "A failed refresh was recorded as a second observation.");
            b.Meta.LoadId="different";Assert(Note(a,b)==null,"Mixed load.");
            b.Meta.LoadId=a.Meta.LoadId;b.Meta.EmpireIndex=3;Assert(Note(a,b)==null,"Mixed seat.");
            b.Meta.EmpireIndex=1;b.Meta.Turn++;Assert(Note(a,b)==null,"Mixed turn.");
            b.Meta.Turn--;b.Meta.WorldSeed=1234;Assert(Note(a,b)==null,"Operator data.");
        });
        Run("Definition errors suggest the deeds panel only for a matching visible deed",()=>
        {
            var view=TacticalView();
            var dto=new DefinitionInspectionDto{DefinitionName="Fame_CompetitiveDeed_Test",
                DefinitionType="constructible",FailureReason="DefinitionNotFound"};
            string Error()=>DefinitionInspectFormatter.FormatFailure(dto,view).Text;
            Assert(!Error().Contains("competitive deeds"),"A guessed name revealed a record.");
            view.WondersAndProjects.CompetitiveDeeds.Add(new(){DefinitionName=dto.DefinitionName});
            Assert(Error().Contains("competitive deeds") && Error().Contains("DefinitionNotFound"),
                "The native error or known panel was dropped.");
        });
        Run("Bilateral observations exclude other negotiations and unread sections",()=>
        {
            var a=TacticalView();
            a.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,Conflict=new(){ViewerEmpireIndex=1,
                PartnerEmpireIndex=2,CrisisStatus="OnGoing",LastRefuserEmpireIndex=1}}];
            a.Diplomacy.Demands=[new(){Index=1122,InitiatorEmpireIndex=1,TargetEmpireIndex=2},
                new(){Index=3344,InitiatorEmpireIndex=3,TargetEmpireIndex=1}];
            string View()=>Note(a,a,"diplomatic_action")!.Input.GetRawText();
            Assert(View().Contains("OnGoing") && View().Contains("1122") && !View().Contains("3344"),
                "Bilateral selection crossed the partner boundary.");
            a.Diplomacy.MajorRelations[0].Conflict.PartnerEmpireIndex=3;
            Assert(!View().Contains("OnGoing"),"A changed embassy attached to an old ticket.");
            a.Diplomacy.MajorRelations[0].Conflict.PartnerEmpireIndex=2;
            a.UnavailableSections.Add("Diplomacy");
            Assert(!View().Contains("OnGoing"),"Unavailable rows looked current.");
        });
    }
}
