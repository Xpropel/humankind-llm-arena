using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFirstReligionTests(Action<string,Action> run)
    {
        EmpireCompleteHumanView Read(bool later){
            var v=FieldView(2);var m=v.Meta;m.GameId="g";m.LoadId="l";m.Turn=9;m.EmpireIndex=2;m.NumberOfMajorEmpires=4;
            m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=later?130:127;m.SeatObservationSequence=later?42:41;
            v.UnavailableSections.Clear();
            v.Religion=new(){StateReligionIndex=later?3:-1,CurrentTierIndex=later?0:null,CanCreateFirstReligion=!later,
                Tenets=[new(){DefinitionName="A",TierIndex=0,IsAvailable=true}],NextTierFailureFlags=later?"NotEnoughFollowers":"NoStateReligion"};
            var r=v.Religion;
            if(later){
                r.FollowersCount=0;r.StateReligionTotalFollowersCount=0;
                r.KnownReligions.Add(new(){ReligionIndex=3,Tier=0,ReligionStatus="Active",LeaderEmpireIndex=2,AdoptedTenetNames=["A"],
                    FollowersCount=0,ViewerFollowers=0});
                r.TenetTiers.Add(new(){TierIndex=1,FollowersThreshold=25,CanChoose=false,FailureFlags="NotEnoughFollowers"});
            }
            return v;
        }
        Dictionary<string,string> Order()=>new(){{"tenetName","A"},{"orderKind","OrderCreateFirstReligion"},
            {"expectedTier","0"},{"expectedReligion","-1"}};
        run("SR37 adoption validates the requested religion and avoids attributing existing followers to the change",()=>{
            for(int i=0;i<=29;i++){
                var a=Read(false);var b=Read(true);const string act="change_state_religion";
                foreach(var v in new[]{a,b}){
                    bool post=v==b;var m=v.Meta;m.EmpireIndex=3;m.Turn=17;m.IsAlive=true;m.WorldSeed=null;
                    m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
                    v.Religion=new(){StateReligionIndex=post?3:4,StateReligionName=post?"Target":"Prior",
                        CurrentTierIndex=post?1:0,FollowersCount=post?11:0,StateReligionTotalFollowersCount=post?27:0,
                        KnownReligions=[new(){ReligionIndex=3,ReligionStatus="Active",Name="Target",ViewerFollowers=11,FollowersCount=27,
                            Tier=1,CanBeStateReligion=true,ConversionKnown=true,CanConvertTo=!post,
                            ConvertFailureFlags=post?"AlreadyStateReligion":"None"}]};
                }
                var cmd=new GameActionCommandDto{ActionType=act,ActionId="adopt",Parameters=new(){{"religionIndex","3"}}};
                var res=new GameActionResultDto{ActionId="adopt",ActionType=act,OrderType="OrderChangeReligion",
                    Succeeded=true,PostOrderResponse="Valid",OrderResponse="Valid",PostOrderResponseValue=1};
                var x=a.Religion.KnownReligions.Single();var y=b.Religion.KnownReligions.Single();
                switch(i){
                    case 1:res.OrderType="OrderChooseNextTenet";break;
                    case 2:res.ActionId="other";break;
                    case 3:res.IsTimeout=true;break;
                    case 4:res.PostOrderResponseValue=2;break;
                    case 5:res.FailureCode="Failed";break;
                    case 6:cmd.Parameters["religionIndex"]="03";break;
                    case 7:cmd.Parameters["religionIndex"]="2";break;
                    case 8:a.Religion.StateReligionIndex=3;break;
                    case 9:a.Religion.KnownReligions.Add(x);break;
                    case 10:x.CanConvertTo=false;break;
                    case 11:x.ConversionKnown=null;break;
                    case 12:x.ConvertFailureFlags="AlreadyStateReligion";break;
                    case 13:b.Meta.LoadId="another";break;
                    case 14:b.Meta.EmpireIndex=2;break;
                    case 15:b.Meta.Turn++;break;
                    case 16:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 17:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 18:b.UnavailableSections.Add("Religion");break;
                    case 19:b.Meta.WorldSeed=1;break;
                    case 20:b.Religion.FollowersCount=null;break;
                    case 21:b.Religion.StateReligionTotalFollowersCount=10;break;
                    case 22:y.Tier=0;break;
                    case 23:b.Religion.KnownReligions.Add(y);break;
                    case 24:y.ConvertFailureFlags=null;break;
                    case 25:y.Name="other";break;
                    case 26:y.ViewerFollowers=0;break;
                    case 27:a.Religion.StateReligionIndex=-1;break;
                    case 28:x.ViewerFollowers=10;break;
                    case 29:x.FollowersCount=26;break;
                }
                string extra=SimulationOrderToolHandler.AdoptionDetails(cmd,res,a,b);
                Assert(SimulationOrderToolHandler.ConfirmAdoption(cmd,res,a,b)==(i==0 || i>=20),"adoption binding "+i);
                const string part=" State religion 4 -> 3. F130 religion 3, tier 1, followers 11 local and 27 worldwide.";
                const string same=" Both counts for this religion were the same before adoption.";
                Assert(extra==(i==0?part+same:i>=28?part:""),"adoption details "+i);
            }
        });
        run("SR37 next tenet binds the chosen tier, leader and thresholds to current follower totals",()=>{
            EmpireCompleteHumanView Snapshot(bool post){
                var v=FieldView(2);var m=v.Meta;m.IsAlive=true;m.GameId="g";m.LoadId="l";m.Turn=17;
                m.SandboxFrame=post?37:34;m.SeatObservationSequence=post?36:35;m.EmpireIndex=2;m.WorldSeed=null;
                m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);m.BridgeVersion=ArenaRelease.Current;
                v.UnavailableSections.Clear();
                v.Religion=new(){StateReligionIndex=3,CurrentTierIndex=post?1:0,MaxTenetTierIndex=4,TenetsExclusive=true,
                    StateReligionTotalFollowersCount=27,FollowersCount=16,NextTierFailureFlags=post?"NotEnoughFollowers":"None",
                    StateReligionHolySiteCount=1,StateReligionHolySiteCap=post?2:1,
                    KnownReligions=[new(){ReligionIndex=3,Tier=post?1:0,LeaderEmpireIndex=2,ReligionStatus="Active",
                        ViewerFollowers=16,FollowersCount=27,AdoptedTenetNames=post?["Old","Requested"]:["Old"]}],
                    Tenets=[new(){DefinitionName="Requested",TierIndex=1,FollowersThreshold=25,RemainingTenets=post?7:8,
                        OwnerReligionIndex=post?3:null,IsAvailable=!post}],
                    TenetTiers=[new(){TierIndex=1,CanChoose=post?null:true,FailureFlags=post?null:"None",
                        NumberOfRemainingTenets=post?7:8,FollowersThreshold=25},
                        new(){TierIndex=2,CanChoose=post?false:null,FailureFlags=post?"NotEnoughFollowers":null,FollowersThreshold=45}]};
                return v;
            }
            for(int i=0;i<47;i++){
                var a=Snapshot(false);var b=Snapshot(true);var x=a.Religion;var y=b.Religion;
                var cmd=new GameActionCommandDto{ActionId="id",ActionType="choose_religious_tenet",Parameters=new(){
                    {"tenetName","Requested"},{"expectedReligion","3"},{"expectedTier","1"},{"orderKind","OrderChooseNextTenet"}}};
                var res=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderChooseNextTenet",
                    Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
                var selected=x.Tenets[0];var adopted=y.Tenets[0];var faith=y.KnownReligions[0];
                switch(i){
                    case 1:faith.AdoptedTenetNames.Reverse();break;
                    case 2:b.Meta.EmpireIndex=0;break;
                    case 3:b.Meta.Turn++;break;
                    case 4:b.Meta.LoadId="new";break;
                    case 5:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 6:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 7:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 8:b.Meta.WorldSeed=1;break;
                    case 9:cmd.Parameters["tenetName"]="Other";break;
                    case 10:cmd.Parameters["expectedTier"]="2";break;
                    case 11:cmd.Parameters["expectedReligion"]="4";break;
                    case 12:cmd.Parameters["orderKind"]="OrderCreateFirstReligion";break;
                    case 13:res.OrderType="OrderCreateFirstReligion";break;
                    case 14:res.PostOrderResponseValue=0;break;
                    case 15:res.ActionId="other";break;
                    case 16:res.IsTimeout=true;break;
                    case 17:res.Succeeded=false;break;
                    case 18:x.TenetsExclusive=null;break;
                    case 19:x.NextTierFailureFlags="NotEnoughFollowers";break;
                    case 20:x.Tenets.Add(selected);break;
                    case 21:selected.OwnerReligionIndex=3;break;
                    case 22:selected.IsAvailable=false;break;
                    case 23:adopted.OwnerReligionIndex=null;break;
                    case 24:adopted.IsAvailable=true;break;
                    case 25:adopted.RemainingTenets=6;break;
                    case 26:x.TenetTiers[0].FollowersThreshold=26;break;
                    case 27:x.TenetTiers[0].CanChoose=false;break;
                    case 28:y.TenetTiers.Add(y.TenetTiers[0]);break;
                    case 29:faith.LeaderEmpireIndex=1;break;
                    case 30:faith.ViewerFollowers=17;break;
                    case 31:faith.FollowersCount=null;break;
                    case 32:faith.AdoptedTenetNames[0]="Other";break;
                    case 33:faith.AdoptedTenetNames.Add("Requested");break;
                    case 34:x.StateReligionTotalFollowersCount=x.KnownReligions[0].FollowersCount=23;break;
                    case 35:y.CurrentTierIndex=2;break;
                    case 36:faith.Tier=2;break;
                    case 37:y.StateReligionIndex=1;break;
                    case 38:x.KnownReligions.Clear();break;
                    case 39:b.UnavailableSections.Add("Religion");break;
                    case 40:a.Meta.IsAlive=false;break;
                    case 41:y.StateReligionHolySiteCap=null;break;
                    case 42:y.StateReligionHolySiteCount=3;break;
                    case 43:y.TenetTiers[1].CanChoose=true;break;
                    case 44:y.TenetTiers[1].FollowersThreshold=27;break;
                    case 45:y.TenetTiers[1].FailureFlags="Other";break;
                    case 46:y.TenetTiers.Add(y.TenetTiers[1]);break;
                }
                string detail=SimulationOrderToolHandler.NextTenetReading(cmd,res,a,b);
                if(i<2)Assert(detail==" Tier 0 -> 1. Worldwide followers 27 at choice, threshold 25. F37 followers 16 local, 27 worldwide. Holy sites 1/1 -> 1/2. Tier 2 requires 45 worldwide followers. Short by 18.","receipt "+i);
                else if(i<=40)Assert(detail=="","unbound "+i);
                else if(i<43)Assert(detail.Contains("threshold 25") && !detail.Contains("Holy sites"),"missing cap");
                else Assert(detail.Contains("threshold 25") && !detail.Contains("Short by"),"inconsistent next threshold");
            }
        });
        run("SR37 first religion requires original availability, exact order, leader and tier evidence",()=>{
            Assert(SimulationOrderToolHandler.FoundingRecord(Read(false),Read(true),Order()),"first adoption");
            for(int n=0;n<21;n++){
                var a=Read(false);var b=Read(true);var chosen=b.Religion.KnownReligions[0];var p=Order();
                switch(n){
                    case 0:p.Remove("orderKind");break;
                    case 1:p["expectedReligion"]="0";break;
                    case 2:p["expectedTier"]="1";break;
                    case 3:p["religionAffinity"]="X";break;
                    case 4:p["tenetName"]="a";break;
                    case 5:chosen.LeaderEmpireIndex=0;break;
                    case 6:chosen.AdoptedTenetNames.Add("a");break;
                    case 7:chosen.AdoptedTenetNames.Clear();break;
                    case 8:chosen.Tier=1;break;
                    case 9:chosen.ReligionStatus="Inactive";break;
                    case 10:b.Religion.CurrentTierIndex=null;break;
                    case 11:b.Religion.KnownReligions.Add(chosen);break;
                    case 12:a.Religion.Tenets[0].IsAvailable=false;break;
                    case 13:a.Religion.Tenets[0].OwnerReligionIndex=4;break;
                    case 14:a.Religion.Tenets.Add(a.Religion.Tenets[0]);break;
                    case 15:a.Religion.KnownReligions.Add(chosen);break;
                    case 16:a.Religion.CanCreateFirstReligion=null;break;
                    case 17:b.Meta.EmpireIndex=0;break;
                    case 18:b.Meta.SandboxFrame=127;break;
                    case 19:b.Meta.SeatObservationSequence=41;break;
                    case 20:a.Religion.StateReligionIndex=-2;break;
                }
                Assert(!SimulationOrderToolHandler.FoundingRecord(a,b,p),"first religion input "+n);
            }
        });
        run("SR37 first religion confirms the next threshold separately from the founding threshold",()=>{
            var v=Read(true);var rel=v.Religion;var row=rel.KnownReligions[0];rel.FirstReligionPopulationThreshold=10;
            Assert(SimulationOrderToolHandler.NextFaithStep(v).Contains("Short by 25 religion-wide"),"next not initial");
            row.ViewerFollowers=rel.FollowersCount=2;row.FollowersCount=rel.StateReligionTotalFollowersCount=11;
            Assert(SimulationOrderToolHandler.NextFaithStep(v).Contains("Short by 14 religion-wide"),"religion wide count");
            for(int n=0;n<14;n++){
                var b=Read(true);var r=b.Religion;var current=r.KnownReligions[0];var t=r.TenetTiers[0];
                switch(n){
                    case 0:r.NextTierFailureFlags=null;break;
                    case 1:t.FailureFlags="Unavailable";break;
                    case 2:t.FollowersThreshold=0;break;
                    case 3:t.CanChoose=true;break;
                    case 4:t.TierIndex=2;break;
                    case 5:r.TenetTiers.Add(t);break;
                    case 6:r.FollowersCount=1;break;
                    case 7:r.StateReligionTotalFollowersCount=null;break;
                    case 8:current.ViewerFollowers=null;break;
                    case 9:current.FollowersCount=-1;break;
                    case 10:current.LeaderEmpireIndex=null;break;
                    case 11:r.FollowersCount=current.ViewerFollowers=10;break;
                    case 12:r.KnownReligions.Add(current);break;
                    case 13:b.UnavailableSections.Add("Domain7.Religion");break;
                }
                Assert(SimulationOrderToolHandler.NextFaithStep(b)=="","uncertain threshold "+n);
            }
        });
    }
}
