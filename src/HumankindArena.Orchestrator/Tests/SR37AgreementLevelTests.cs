using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAgreementLevelChecks(Action<string,Action> run)
    {
        const string mask="DiplomaticAbilityFlags=IgnoreZonesOfControl|ForbidTradeLeech";
        EmpireCompleteHumanView V()
        {
            var v=FieldView(2);var m=v.Meta;
            m.GameId="g";m.LoadId="l";m.EmpireIndex=2;m.Turn=5;m.SandboxFrame=915;
            m.NumberOfMajorEmpires=4;m.KnownFameStandings=[new(){EmpireIndex=2},new(){EmpireIndex=3}];
            m.BridgeVersion=ArenaRelease.Current;
            v.UnavailableSections.Clear();
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=3,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState="Peace",ActiveAgreements="'Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'",
                CurrentLevels=new(){Military="Skirmish",Cultural="ClosedBorder",Economical="ForbidNewTrade",Information="ShareCapitalPosition"},
                NextLevels=new(){Military="NonAggression"},MaximumLevels=new(){Military="NonAggression"},
                PendingAgreementProposition=new(){InitiatorEmpireIndex=3,SignerEmpireIndex=2,Category="Military",
                    Status="Proposed",TurnProposed=5,Bribe=4.945f,BribeExact=4.945m},
                AvailableActions=[new(){Action="SignAgreement",CanAfford=true,IsAvailable=true,DestinationState="Peace",
                    FailureFlags="None",DestinationAgreements="'NonAggression, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'"}]}];
            return v;
        }
        DefinitionInspectionRequestDto Q()=>new(){DefinitionName="Military",DefinitionType="agreement",MaxLines=12};
        DefinitionInspectionDto Card()=>new(){Succeeded=true,Source=DefinitionInspectionCodes.SourceEngine,
            GameId="g",LoadId="l",ViewerEmpireIndex=2,Turn=5,SandboxFrame=915,DefinitionName="Military",
            DefinitionType="agreement",ChoiceName="NonAggression",Warnings=["EmptyEffects"],Groups=[new(){
            Context="DiplomaticAbility",Label="Agreement / Diplomatic ability: Military:NonAggression",
            EngineSource="DiplomaticAgreementHelper.GetAbilityFor + DiplomaticAbilityUIMapper",Notes=[mask,mask]}]};
        int requested=0;
        ToolProcessOutcome? Inspect(EmpireCompleteHumanView v,DefinitionInspectionRequestDto q,Func<DefinitionInspectionDto?> callback)=>
            InspectionAndMetaToolHandler.InspectPendingAgreementAsync(q,v,"agreement:Military",(seat,query,ct)=>{
                requested++;
                Assert(seat==2 && query.DefinitionType=="agreement" && query.DefinitionName=="Military" &&
                    query.ChoiceName=="NonAggression" && query.MaxLines==12 && query.ContextTileIndex==-1 &&
                    query.ContextCityId=="" && query.ContextArmyId=="" && query.ContextUnitId=="","Wrong definition request.");
                return Task.FromResult(callback());},CancellationToken.None).GetAwaiter().GetResult();
        run("SR37 agreement proposal gives a conditional exact selector and one copy of native flags",()=>
        {
            var v=V();var q=Q();var card=Card();requested=0;
            var read=Inspect(v,q,()=>card)!;
            Assert(requested==1 && q.ChoiceName=="" && card.Groups[0].Notes.Count==2 &&
                read.Succeeded && read.AuditedActions.Count==0 && read.Feedback.Contains("E2 T5 F915") &&
                read.Feedback.Contains("Proposed with E3") && read.Feedback.Contains("Current Military:Skirmish.") &&
                read.Feedback.Contains("If signed Military:NonAggression.") && read.Feedback.Contains("choiceName=\"NonAggression\"") &&
                read.Feedback.Contains("EmptyEffects") && read.Feedback.Split(mask).Length==2 &&
                !read.Feedback.Contains("4.945"),"Wrong price, duplicated flags or missing proposal.");
            var prop=v.Diplomacy.MajorRelations[0].PendingAgreementProposition!;
            prop.InitiatorEmpireIndex=2;prop.Status="Countered";
            Assert(Inspect(v,q,Card) is {Succeeded:true},"A returning counter may have the same signer and initiator.");
            prop.BribeExact=null;
            Assert(Inspect(v,q,Card) is {Succeeded:false} && requested==2,"Counter without a price was promoted.");
        });
        run("SR37 agreement category requires a unique visible pair and the exact signing preview",()=>
        {
            requested=0;
            foreach(var corrupt in new Action<MajorDiplomaticRelationDto>[] {
                r=>r.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=3,EffectiveState="Peace"},
                r=>r.Conflict=new(){ViewerEmpireIndex=2,PartnerEmpireIndex=3,EffectiveState="Peace",Agreement=new(){
                    InitiatorEmpireIndex=3,SignerEmpireIndex=2,Status="Proposed",TurnProposed=5,Category="Economical"}},
                r=>r.IsFullyKnown=false,r=>r.OtherIsAlive=false,r=>r.OtherEmpireIndex=1,
                r=>r.PendingAgreementProposition!.InitiatorEmpireIndex=1,
                r=>r.PendingAgreementProposition!.TurnRefused=4,r=>r.PendingAgreementProposition!.TurnProposed=6,
                r=>r.CurrentLevels.Military="Unknown",r=>r.CurrentLevels=null!,r=>r.NextLevels=null!,
                r=>r.MaximumLevels.Military="Skirmish",r=>r.NextLevels.Military="Skirmish",
                r=>r.AvailableActions[0].FailureFlags="Missing",r=>r.AvailableActions[0].CanAfford=false,
                r=>r.AvailableActions[0].IsAvailable=false,r=>r.AvailableActions[0].DestinationState="Alliance",
                r=>r.AvailableActions[0].DestinationAgreements=r.ActiveAgreements,
                r=>r.AvailableActions[0].DestinationAgreements="'NonAggression, NonAggression, ClosedBorder, ShareCapitalPosition'",
                r=>r.AvailableActions.Add(r.AvailableActions[0]),r=>r.ActiveAgreements="Skirmish",
                r=>{r.NextLevels.Military="OpenBorder";r.MaximumLevels.Military="OpenBorder";
                    r.AvailableActions[0].DestinationAgreements=r.ActiveAgreements.Replace("Skirmish","OpenBorder");}})
            {
                var v=V();var r=v.Diplomacy.MajorRelations[0];corrupt(r);
                Assert(Inspect(v,Q(),Card) is {Succeeded:false,ErrorCode:"AgreementLevelRequired"} &&
                    PendingAgreementLevel.Hint(v,r)=="","Promoted an unsafe preview.");
            }
            var x=V();var extra=V().Diplomacy.MajorRelations[0];
            extra.OtherEmpireIndex=1;extra.PendingAgreementProposition!.InitiatorEmpireIndex=1;
            extra.PendingAgreementProposition.Category="military";x.Diplomacy.MajorRelations.Add(extra);
            Assert(Inspect(x,Q(),Card) is {Succeeded:false} && requested==0,"An ambiguous selector became a request.");
        });
        run("SR37 agreement explicit and unrelated queries retain the ordinary definition route",()=>
        {
            var v=V();requested=0;
            foreach(var mutate in new Action<DefinitionInspectionRequestDto>[] {q=>q.DefinitionType="diplomaticAbility",
                q=>q.DefinitionName="Military:Skirmish",q=>q.ChoiceName="Skirmish",q=>q.ContextTileIndex=19,
                q=>q.ContextCityId="736",q=>q.DurationTurns=1,q=>q.DefinitionName="Economical"})
            {var q=Q();mutate(q);Assert(Inspect(v,q,Card)==null,"Explicit query overridden.");}
            v.Diplomacy.MajorRelations[0].PendingAgreementProposition!.SignerEmpireIndex=3;
            Assert(Inspect(v,Q(),Card)==null && requested==0,"Resolved someone else's incoming offer.");
        });
        run("SR37 agreement rejects foreign stale and contradictory cards and rechecks offers after the read",()=>
        {
            foreach(var corrupt in new Action<DefinitionInspectionDto>[] {r=>r.ViewerEmpireIndex=3,r=>r.Turn=6,r=>r.SandboxFrame=914,
                r=>r.GameId="g2",r=>r.LoadId="l2",r=>r.DefinitionType="diplomaticAbility",r=>r.DefinitionName="Economical",
                r=>r.EffectiveDurationTurns=5,r=>r.FailureReason="Invalid",r=>r.ChoiceName="Other:NonAggression",r=>r.ChoiceName="Skirmish",r=>r.ContextCityId="736",r=>r.Source="Manual",
                r=>r.Groups[0].Context="Other",r=>r.Groups[0].Label="Military:Skirmish",r=>r.Groups[0].EngineSource="Other",
                r=>r.Groups[0].Notes.Add("DiplomaticAbilityFlags=Other"),r=>r.Groups.Add(r.Groups[0]),r=>r.Groups=null!})
            {
                var card=Card();corrupt(card);var a=Inspect(V(),Q(),()=>card)!;
                Assert(!a.Succeeded && a.AuditedActions.Count==0 && !a.Feedback.Contains(mask),"Wrong card exposed.");
            }
            foreach(var invalidate in new Action<EmpireCompleteHumanView,DefinitionInspectionDto>[]{
                (v,c)=>v.Meta.LoadId=c.LoadId="new",(v,c)=>v.Meta.GameId=c.GameId="new",
                (v,c)=>v.Meta.SandboxFrame=c.SandboxFrame=917,(v,c)=>v.Diplomacy.MajorRelations.Add(V().Diplomacy.MajorRelations[0]),
                (v,c)=>v.Diplomacy.MajorRelations[0].PendingAgreementProposition!.BribeExact=7m,
                (v,c)=>v.Diplomacy.MajorRelations[0].PendingAgreementProposition=null})
            {
                var v=V();var a=Inspect(v,Q(),()=>{var card=Card();invalidate(v,card);return card;})!;
                Assert(!a.Succeeded && a.AuditedActions.Count==0 && !a.Feedback.Contains("NonAggression"),"Stale proposal exposed.");
            }
            var failed=Inspect(V(),Q(),()=>null)!;
            Assert(!failed.Succeeded && failed.Feedback.Contains("If signed") && !failed.Feedback.Contains(mask),"Offline card invented.");
        });
    }
}
