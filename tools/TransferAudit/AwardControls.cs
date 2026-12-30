using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void AwardControls(Action<bool,string> verify)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        var native=new{Name="Fame_EraStar_Builder",Orientation="Builder",Score=5125,Count=3,Unlocked=1,Target=9000,
            BaseReward=200000,Reward=250125,Goals=new[]{2000,9000,25000},History=new[]{new{Level=1,Turn=1,Fame=0}}};
        var actual=new{DefinitionName=native.Name,native.Orientation,CurrentScoreExact=5.125m,MaxLevel=3,UnlockedLevel=1,
            NextThresholdExact=9,FameRewardKnown=true,FameRewardExact=250.125m,CurrentRewardBeforeFameBonusExact=200,
            AllThresholdsExact=new[]{2,9,25},EarnedTiers=new[]{new{Level=1,UnlockTurn=1,UnlockedRewardExact=0}}};
        var data=new{Viewer=3,Era=1,Rows=new[]{native}};
        var sim=new{Seat=3,Frame=142,StarReadback=1,StarAwards=data};
        var ai=new{Seat=3,StarReadback=1,StarTargets=data,Simulation=sim};
        var schema=new{DetailSchema=3,PersonalReadback=1,StarReadback=1,Seats=new[]{ai}};
        verify(AwardSchema(Data(schema))==1 && AwardSchema(Data(new{DetailSchema=3}))==0,"22.star.schema");
        verify(AwardSchema(Data(schema with{StarReadback=2}))<0 &&
            AwardSchema(Data(new{DetailSchema=3,schema.Seats}))<0 &&
            AwardSchema(Data(schema with{Seats=new[]{ai with{Simulation=sim with{StarReadback=2}}}}))<0,"22.star.partial-or-unknown");
        Check[] Read(object player,object sample,bool direct=true,bool first=true,int scale=1000){
            checks.Clear();
            var view=new{Meta=new{EmpireIndex=3,Turn=2,SandboxFrame=141},EraAndCulture=new{CurrentEraIndex=1,EraStars=new[]{player}}};
            CompareAwards(Data(view),Data(sample),2,3,141,scale,first,direct);
            return checks.ToArray();
        }
        var clean=Read(actual,sim);
        verify(clean.Length>=12 && clean.All(c=>c.Status=="Match") &&
            clean.Any(c=>c.Key.EndsWith(".Earned1") && c.Seen=="0"),"22.star.complete");
        bool Bad(object row,string key)=>Read(row,sim).Any(c=>c.Key.EndsWith("."+key) && c.Status=="Mismatch");
        verify(Bad(actual with{FameRewardExact=100},"Payout"),"22.star.no-basis-as-gain");
        verify(Bad(actual with{FameRewardKnown=false},"Known"),"22.star.unknown");
        verify(Bad(actual with{CurrentRewardBeforeFameBonusExact=250},"BeforeBonus"),"22.star.not-after");
        verify(Bad(actual with{NextThresholdExact=10},"Target"),"22.star.target");
        verify(Bad(actual with{AllThresholdsExact=new[]{2,9,26}},"Goal3"),"22.star.later-goal");
        verify(Bad(actual with{EarnedTiers=new[]{actual.EarnedTiers[0] with{UnlockTurn=2}}},"EarnedTurn1"),"22.star.unlock");
        verify(Bad(actual with{EarnedTiers=new[]{actual.EarnedTiers[0] with{UnlockedRewardExact=100}}},"Earned1"),"22.star.zero-payout");
        verify(Bad(actual with{EarnedTiers=new[]{actual.EarnedTiers[0],actual.EarnedTiers[0]}},"History"),"22.star.duplicate-payout");
        verify(Read(actual,sim with{StarAwards=data with{Rows=new[]{native,native}}}).Single().Status=="InvalidSource","22.star.duplicate-definition");
        verify(Read(actual,sim with{Frame=141}).Single().Status=="OffClock","22.star.off-clock");
        verify(Read(actual,sim with{StarAwards=data with{Viewer=2}}).Single().Status=="Mismatch","22.star.foreign");
        verify(Read(actual,sim with{StarAwards=data with{Era=2}}).Single().Status=="Mismatch","22.star.foreign-era");
        var projection=Read(actual with{FameRewardExact=1},ai,false,false);
        verify(projection.Length==6 && projection.All(c=>c.Status=="Match" && c.Stage=="NativeStarsRepeat"),"22.star.projection-no-award");
        verify(Read(actual,sim,true,false).All(c=>c.Stage=="SimulationStarsRepeat"),"22.star.repeat");
        verify(Read(actual,sim,true,true,0).Single().Status=="Unavailable","22.star.unit-scale");
        var last=sim with{StarAwards=data with{Rows=new[]{native with{Count=1,Goals=new[]{2000}}}}};
        verify(Read(actual with{MaxLevel=1},last).Any(c=>c.Key.EndsWith(".Payout") && c.Status=="Mismatch"),"22.star.completed");
        checks.Clear();
    }
}
