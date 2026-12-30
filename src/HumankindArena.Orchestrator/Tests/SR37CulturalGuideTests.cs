using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCulturalGuideChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView Stage(bool post)
        {
            var v=FieldView(0);var m=v.Meta;m.GameId="g";m.LoadId="l";m.EmpireIndex=0;m.Turn=7;m.IsAlive=true;
            m.SandboxFrame=post?1275:1272;m.BridgeVersion=ArenaRelease.Current;
            v.UnavailableSections.Clear();
            v.EraAndCulture.AffinityOrientation="Cultural";
            v.Map.ExploredTerritories=[new(){TerritoryIndex=29,OwnerEmpireIndex=0,DominantCultureEmpireIndex=post?0:-1,SettlementGuid=966},
                new(){TerritoryIndex=30,OwnerEmpireIndex=0,DominantCultureEmpireIndex=0,SettlementGuid=746}];
            v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=0,Turn=7,SandboxFrame=m.SandboxFrame,
                Ability="aesthete_culture_bomb",Targets=[new(){TargetId=29,MoneyCost=10,CooldownTurns=post?2:0,
                    FailureFlags=post?"ActionNotReady, NotEnoughMoney":"None"},
                    new(){TargetId=30,MoneyCost=10,CooldownTurns=post?2:0,FailureFlags=post?"ActionNotReady, NotEnoughMoney":"None"}]};
            return v;
        }
        run("SR37 cultural guide separates target count from shared cooldown and reads the installed description",()=>
        {
            var v=Stage(false);var later=Stage(true);
            var x=AffinityChoicePanel.Render(v,int.MaxValue);var y=AffinityChoicePanel.Render(later,int.MaxValue);
            Assert(x.Contains("targets ready 2/2 | shared cooldown remaining 0t") && x.Contains("territoryId=29") &&
                x.Contains("10 Money") && y.Contains("targets ready 0/2 | shared cooldown remaining 2t"),"Unknown cooldown.");
            var (request,answer,error)=DefinitionInspectFormatter.BuildInspectionRequest(new(){
                ["definitionType"]="unitAbility",["definitionName"]="aesthete_culture_bomb"},v);
            Assert(request==null && answer!=null && error=="DefinitionTypeMismatch" && answer.Contains("sent no order") &&
                answer.Contains("territoryId=29 10 Money") && !answer.Contains("use_affinity("),"Lookup attempted activation.");
            var rule=OfficialEnglishLocalization.TryResolveExactEnKey("%ActionTypeUseInfluenceBombDescription");
            var restriction=OfficialEnglishLocalization.TryResolveExactEnKey("%AffinityActionTypeInfluenceBombDescription");
            var title=OfficialEnglishLocalization.TryResolveExactEnKey("%AffinityActionTypeInfluenceBombTitle");
            if(!string.IsNullOrWhiteSpace(rule) && !string.IsNullOrWhiteSpace(title)){
                Assert(x.Contains(rule) && y.Contains(rule) && answer!.Contains(rule) && x.Contains(title) &&
                    !x.Contains("7.5") && !x.Contains("{1}"),"Missing ability explanation or unsupported estimate.");
                if(!string.IsNullOrWhiteSpace(restriction))Assert(x.Contains(restriction) && answer!.Contains(restriction),"Missing limit.");
            }
            v.EraAndCulture.AffinityTargets.Targets[0].CooldownTurns=null;
            Assert(CulturalActionGuide.Readiness(v).Contains("unknown"),"Missing timer assumed zero.");
        });
        run("SR37 cultural guide withholds mismatched cards and reports only the selected territory's observed culture",()=>
        {
            var note=CulturalActionGuide.Observation(Stage(false),Stage(true),29);
            Assert(note.Contains("Territory 29 dominant culture F1272 unreported -> F1275 yours") &&
                !note.Contains("E-1") && !note.Contains("7.5"),"Unknown origin was assigned an identity.");
            foreach(var bad in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex=3,v=>v.Meta.Turn=8,v=>v.Meta.SandboxFrame=1279,
                v=>v.EraAndCulture.AffinityOrientation="Builder",v=>v.EraAndCulture.AffinityTargets.Targets.Add(
                    v.EraAndCulture.AffinityTargets.Targets[0]),v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=2})
            {var v=Stage(true);bad(v);Assert(CulturalActionGuide.Rules(v)=="" && CulturalActionGuide.Readiness(v)=="" &&
                CulturalActionGuide.Observation(Stage(false),v,29)=="","Unbound source.");}
            foreach(var bad in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId="changed",v=>v.Meta.GameId="other",v=>v.Map.ExploredTerritories[0].SettlementGuid=567,
                v=>v.Map.ExploredTerritories[0].DominantCultureEmpireIndex=2})
            {var v=Stage(true);bad(v);Assert(CulturalActionGuide.Observation(Stage(false),v,29)=="","Unverified effect.");}
        });
    }
}
