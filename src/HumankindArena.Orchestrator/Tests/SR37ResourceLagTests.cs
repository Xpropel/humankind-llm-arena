using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResourceLagTests(Action<string,Action> run)
    {
        (EmpireCompleteHumanView,EmpireResourceStateDto) Fixture(){
            var v=FieldView(2);var m=v.Meta;m.GameId="g";m.LoadId="l";m.Turn=9;m.EmpireIndex=2;
            m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=21;m.SeatObservationSequence=7;
            v.UnavailableSections.Clear();
            v.Settlements=[new(){SettlementGuid=1014,Status="Camp"}];
            var item=new EmpireResourceStateDto{MapResourceName="Resource01",Name="Strategic01",IsDiscovered=true,IsStrategic=true,
                IsExtractionUnlocked=true,HasAppeared=true,TotalAccessCount=3,TotalAccessCountExact=3m,DepositsInOwnTerritories=6,
                ExtractedInOwnTerritories=0,ProducedAccessCount=3,Receipt=new(){Cities=0,Outposts=3,AccessesFromCities=[],
                    AccessesFromOutposts=[new(){SettlementGuid=1014,Value=3}]}};
            v.Economy.Resources=[item];return (v,item);
        }
        string Read(EmpireCompleteHumanView v,EmpireResourceStateDto r,bool compact)=>EnginePanelInspector.FormatOwnResourceAccessSummary(v,r,compact,compact,compact);
        run("SR37 resource evidence separates AI territory amounts from produced access units",()=>{
            var(v,r)=Fixture();
            foreach(bool compact in new[]{false,true}){
                string full=Read(v,r,compact);
                Assert(full.Contains("OwnAccesses=`0/6`") && full.Contains("Produced=`3`") && full.Contains("F21 AI territory count differs") &&
                    full.Contains("Output from cities=0, outposts=3.") && r.ExtractedInOwnTerritories==0,"component notice");
            }
            r.ExtractedInOwnTerritories=3;v.Meta.SeatObservationSequence=12;
            Assert(!Read(v,r,false).Contains("AI territory count differs") && Read(v,r,false).Contains("OwnAccesses=`3/6`"),"refreshed");
            r.ExtractedInOwnTerritories=0;
            r.TotalAccessCount=4;r.TotalAccessCountExact=4;r.Receipt.Foreign=1;
            Assert(Read(v,r,true).Contains("Output from cities=0, outposts=3."),"foreign excluded");
        });
        run("SR37 resource evidence rejects hidden, contradictory, unbound or partial producer ledgers",()=>{
            for(int k=0;k<21;k++){
                var(v,r)=Fixture();var source=r.Receipt.AccessesFromOutposts[0];
                switch(k){
                    case 0:r.IsDiscovered=false;break;
                    case 1:r.IsExtractionUnlocked=null;break;
                    case 2:r.HasAppeared=false;break;
                    case 3:r.HaveGodAccess=true;break;
                    case 4:r.ExtractedInOwnTerritories=null;break;
                    case 5:r.ExtractedInOwnTerritories=7;break;
                    case 6:r.DepositsInOwnTerritories=-1;break;
                    case 7:r.ProducedAccessCount=4;break;
                    case 8:r.Receipt.Cities=1;break;
                    case 9:r.Receipt.AccessesFromCities=null!;break;
                    case 10:r.TotalAccessCount=2;break;
                    case 11:r.TotalAccessCountExact=null;break;
                    case 12:source.SettlementGuid=4;break;
                    case 13:source.Value=0;break;
                    case 14:source.Frozen=true;break;
                    case 15:source.LeechedResources=1;break;
                    case 16:v.Settlements[0].Status="City";break;
                    case 17:v.Settlements.Add(v.Settlements[0]);break;
                    case 18:v.Economy.Resources.Add(r);break;
                    case 19:v.UnavailableSections.Add("Economy");break;
                    case 20:v.Meta.SeatObservationSequence=0;break;
                }
                Assert(!Read(v,r,true).Contains("Output from cities="),"unsupported reading "+k);
            }
        });
    }
}
