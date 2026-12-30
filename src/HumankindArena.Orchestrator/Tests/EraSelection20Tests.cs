using HumankindArena.Contracts;
using HumankindArena.CliHost;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunEraSelection20Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Sample()
        {
            var v=Batch2BaseView(2);
            v.Meta.BridgeVersion="0.6.20";v.Meta.Turn=53;
            var e=v.EraAndCulture;e.CurrentEraIndex=3;e.CurrentFactionName="Civilization_Era3_GhanaEmpire";
            e.HasChosenNextFaction=true;e.IsNextFactionConfirmed=true;e.NextFactionName="Civilization_Era4_Holland";
            e.NextFactionChoice=new(){NextFactionName=e.NextFactionName,IsChosen=true,IsConfirmed=true};
            v.Technology.AllTechnologies=[
                new(){DefinitionName="Technology_Era4_01",State="LockedByEra",EraIndex=4,IsEraLocked=true},
                new(){DefinitionName="Technology_Era4_05",State="LockedByEra",EraIndex=4,IsEraLocked=true}];
            return v;
        }
        static EmpireCompleteHumanView Cultural()
        {
            var v=Sample();var m=v.Meta;
            m.EmpireIndex=3;m.IsAlive=true;m.SandboxFrame=353;m.GameId="score";m.LoadId="local";
            v.EraAndCulture.EraStars=[new(){DefinitionName="Fame_EraStar_Cultural",Orientation="Cultural",MaxLevel=3,
                UnlockedLevel=0,CurrentScoreExact=135,NextThresholdExact=150}];
            return v;
        }
        Run("SR37 Aesthete score remains independent of one-time Influence gains and spending",()=>{
            var v=Cultural();string note=EraProgress.InfluenceNote(v);
            Assert(note.Contains("Aesthete") && note.Contains("turn start") && note.Contains("displayed star score"),"scope missing");
            foreach(int balance in new[]{45,55,72,9}){
                v.Economy.InfluenceStockExact=balance;
                var panel=EnginePanelInspector.InspectPanel(v,"cultures","stars");
                Assert(panel.Contains("135 / 150") && panel.Split(note).Length==2 &&
                    !EnginePanelInspector.InspectPanel(v,"cultures","options").Contains(note),"stock affected scoring");
            }
        });
        Run("SR37 Aesthete score guide needs unique current native identity and a visible unearned target",()=>{
            for(int i=0;i<16;i++){
                var v=Cultural();var s=v.EraAndCulture.EraStars.Single();
                switch(i){
                    case 0:v.Meta.BridgeVersion="0.6.19";break;
                    case 1:s.Orientation="Merchant";break;
                    case 2:s.DefinitionName="Custom_Cultural";break;
                    case 3:s.CurrentScoreExact=null;break;
                    case 4:s.NextThresholdExact=null;break;
                    case 5:s.IsLocked=true;break;
                    case 6:s.UnlockedLevel=3;break;
                    case 7:s.CurrentScoreExact=-1;break;
                    case 8:s.CurrentScoreExact=150;break;
                    case 9:v.EraAndCulture.EraStars.Add(s);break;
                    case 10:v.EraAndCulture.CurrentEraIndex=0;break;
                    case 11:v.UnavailableSections.Add("EraAndCulture");break;
                    case 12:v.Meta.GameId="";break;
                    case 13:v.Meta.WorldSeed=1;break;
                    case 14:v.Meta.LoadId="";break;
                    case 15:v.Meta.IsAlive=false;break;
                }
                Assert(EraProgress.InfluenceNote(v)=="","ambiguous star "+i);
            }
        });
        static EmpireCompleteHumanView StarWindow()
        {
            var v=Cultural();var m=v.Meta;m.EmpireIndex=1;m.Turn=17;m.SandboxFrame=15;m.SeatObservationSequence=12;
            m.WorldSeed=null;
            v.EraAndCulture=new(){CurrentEraIndex=1,CurrentFactionName="Civilization_Era1_Babylon",
                EraStarsRequired=7,EraStarsEarned=10,IsNextEraUnlocked=true,IsNextFactionConfirmed=false,
                EraStars=[new(){DefinitionName="Fame_EraStar_Scientist",Orientation="Scientist",UnlockedLevel=2,
                    MaxLevel=3,CurrentScoreExact=14,NextThresholdExact=15,FameRewardKnown=true,FameRewardExact=450,
                    EarnedTiers=[new(){Level=1,UnlockTurn=10,UnlockedRewardExact=250},new(){Level=2,UnlockTurn=13,UnlockedRewardExact=350}]}]};
            return v;
        }
        Run("SR37 current-era star awards end on actual change and remain distinct from completion estimates",()=>{
            var v=StarWindow();string full=EraProgress.AwardWindow(v),brief=EraProgress.AwardWindow(v,true);
            Assert(full.Contains("Unearned tiers expire when your era changes") && full.Contains("even if you transcend") &&
                full.Contains("Earned Fame stays") && full.Contains("can carry over") && full.Contains("research ETA") &&
                !full.Contains("450") && brief.Contains("before confirming"),"award boundary");
            foreach(var target in new string?[]{null,"stars","options"}){
                var panel=EnginePanelInspector.InspectPanel(v,"cultures",target);
                Assert(panel.Split(full).Length==2 && (target=="options" || (panel.Contains("14 / 15") &&
                    panel.Contains("+450") && panel.Contains("T13"))),"culture panel "+target);
            }
            var ec=v.EraAndCulture;
            ec.HasChosenNextFaction=true;ec.NextFactionChoice.IsChosen=true;
            ec.NextFactionChoice.NextFactionName=ec.NextFactionName=ec.CurrentFactionName;
            ec.IsNextEraUnlocked=false;
            foreach(var confirmed in new[]{false,true}){
                ec.IsNextFactionConfirmed=ec.NextFactionChoice.IsConfirmed=confirmed;
                Assert(EraProgress.AwardWindow(v)==full,"reservation alone changed the active era");
            }
            ec.NextFactionChoice.IsConfirmed=false;
            Assert(EraProgress.AwardWindow(v)=="","mixed confirmation");
        });
        Run("SR37 culture decision help follows the current seat through repeated tool personalization",()=>{
            var v=StarWindow();
            var prop=new System.Text.Json.Nodes.JsonObject{["description"]="Reserve or confirm."};
            var props=new System.Text.Json.Nodes.JsonObject{["defer"]=prop};
            var tool=new System.Text.Json.Nodes.JsonObject{["function"]=new System.Text.Json.Nodes.JsonObject{
                ["name"]="advance_era",["parameters"]=new System.Text.Json.Nodes.JsonObject{["properties"]=props}}};
            string Read(){
                DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{tool},v);
                return prop["description"]!.GetValue<string>();
            }
            string expected=EraProgress.AwardWindow(v,true);var a=Read();
            Assert(expected.Length>0 && a.Split(expected).Length==2 && a.Contains("defer=true") &&
                a.Contains("defer=false") && Read()==a,"missing or repeated reminder");
            v.EraAndCulture.EraStars.Single().UnlockedLevel=3;
            Assert(!Read().Contains("Unearned tiers") && !Read().Contains("450"),"stale reminder");
        });
        Run("SR37 no active star award hint on final, capped, unknown or ambiguous data",()=>{
            for(int i=0;i<30;i++){
                var v=StarWindow();var e=v.EraAndCulture;var s=e.EraStars.Single();
                switch(i){
                    case 0:v.Meta.BridgeVersion="0.6.19";break;
                    case 1:v.Meta.GameId="";break;
                    case 2:v.Meta.LoadId="";break;
                    case 3:v.Meta.WorldSeed=0;break;
                    case 4:v.Meta.SeatObservationSequence=0;break;
                    case 5:v.Meta.SandboxFrame=-1;break;
                    case 6:v.Meta.EmpireIndex=-1;break;
                    case 7:v.Meta.Turn=0;break;
                    case 8:v.Meta.IsAlive=false;break;
                    case 9:e.CurrentEraIndex=0;break;
                    case 10:e.EraStarsRequired=0;break;
                    case 11:e.EraStarsEarned=6;break;
                    case 12:e.IsNextEraUnlocked=false;break;
                    case 13:e.IsNextEraUnlocked=null;break;
                    case 14:e.HasChosenNextFaction=true;break;
                    case 15:e.IsNextFactionConfirmed=true;break;
                    case 16:e.EraStars.Add(s);break;
                    case 17:s.MaxLevel=2;break;
                    case 18:s.UnlockedLevel=-1;break;
                    case 19:s.FameRewardKnown=null;break;
                    case 20:s.FameRewardExact=null;break;
                    case 21:s.FameRewardExact=0;break;
                    case 22:s.CurrentScoreExact=null;break;
                    case 23:s.CurrentScoreExact=15;break;
                    case 24:s.CurrentScoreExact=-1;break;
                    case 25:s.NextThresholdExact=null;break;
                    case 26:s.Orientation="Merchant";break;
                    case 27:s.IsLocked=true;break;
                    case 28:v.UnavailableSections.Add("EraAndCulture");break;
                    case 29:v.LateSocietyEconomy=new(){ClimateAndTimeline=new(){EndingEraIndex=1}};break;
                }
                Assert(EraProgress.AwardWindow(v)=="" && EraProgress.AwardWindow(v,true)=="","unverified award "+i);
            }
        });
        Run("T53 confirmed culture keeps current technology locks and observes the following turn independently",()=>{
            var v=Sample();
            string confirmed=LiveEraReadout.Transition(v);
            Assert(confirmed.Contains("CurrentEra=3") && confirmed.Contains("SelectedCulture=Civilization_Era4_Holland") &&
                confirmed.Contains("IsConfirmed=True") && confirmed.Contains("era:4 (2)"),confirmed);
            foreach(var tab in new[]{"research","cultures","cities"})
            {
                var panel=EnginePanelInspector.InspectPanel(v,tab,null);
                Assert(panel.Contains(confirmed) && !panel.Contains("unlocks apply at the start") &&
                    !panel.Contains("ScoreAtEntry") && !panel.Contains("EraBase"),"Unsupported or missing "+tab+" transition.");
            }
            var prior=v.EraAndCulture;
            v.Meta.Turn++;
            v.EraAndCulture=new(){CurrentEraIndex=4,CurrentFactionName=prior.NextFactionName};
            v.Technology.AllTechnologies[0].IsEraLocked=false;v.Technology.AllTechnologies[0].State="Available";
            v.Technology.AllTechnologies[1].IsEraLocked=false;v.Technology.AllTechnologies[1].State="LockedByTechnology";
            var after=EnginePanelInspector.InspectPanel(v,"research",null);
            Assert(LiveEraReadout.Transition(v)=="" && LiveEraReadout.Locks(v)=="" &&
                after.Contains("LockedByTechnology=1") && !after.Contains("CurrentEra=3"),"Leaked a prior-frame lock or invented full availability.");
        });
        Run("Transcending does not predict a new era number or invent a confirmation from mismatched readings",()=>{
            var v=Sample();var ec=v.EraAndCulture;
            ec.NextFactionName=ec.NextFactionChoice.NextFactionName=ec.CurrentFactionName;
            v.Technology.AllTechnologies.Clear();
            var s=LiveEraReadout.Transition(v);
            Assert(s.Contains("CurrentEra=3") && s.Contains("IsConfirmed=True") &&
                !s.Contains("Era 4") && !s.Contains("LockedByEra"),s);
            ec.NextFactionChoice.IsConfirmed=false;
            Assert(!LiveEraReadout.Transition(v).Contains("IsConfirmed="),"Contradictory confirmation.");
        });
    }
}
