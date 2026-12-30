using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCivicInspectionLabelTests(Action<string,Action> run)
    {
        (EmpireCompleteHumanView V, DefinitionInspectionDto D) Sample(){
            var v=FieldView(2);var m=v.Meta;m.GameId="g";m.LoadId="l";m.Turn=14;m.EmpireIndex=2;
            m.SandboxFrame=277;m.SeatObservationSequence=74;m.WorldSeed=null;m.BridgeVersion=ArenaRelease.Current;
            v.UnavailableSections.Clear();
            v.CultureAndCivics.Civics=[new(){DefinitionName="Subject",LocalizedName="Topic",Status="Available",
                Choices=[new(){Name="NotBySuffix02",ChoiceIndex=0,LocalizedName="Tolerate"},
                    new(){Name="NotBySuffix01",ChoiceIndex=1,LocalizedName="Resist "}] }];
            return (v,new(){Source="Engine",Succeeded=true,DefinitionName="Subject",ChoiceName="NotBySuffix01",DefinitionType="civic",
                LocalizedName="Topic",GameId="g",LoadId="l",Turn=14,ViewerEmpireIndex=2,SandboxFrame=277,
                Groups=[new(){Context="Definition",SimpleEffectLines=["+2 Stability"]}]});
        }
        run("Ambiguous civic label never selects the first child by array order",()=>{
            var (v,_)=Sample();var rows=v.CultureAndCivics.Civics[0].Choices;
            rows[0].LocalizedName=rows[1].LocalizedName="Shared";
            Dictionary<string,string> Select(string child)=>new(){{"definitionType","civic"},{"definitionName","Subject"},{"choiceName",child}};
            for(int i=0;i<2;++i){
                var bad=DefinitionInspectFormatter.BuildInspectionRequest(Select("Shared"),v);
                Assert(bad.Request==null && bad.ErrorCode=="AmbiguousCivicChoice","Duplicate civic title accepted.");
                var id=DefinitionInspectFormatter.BuildInspectionRequest(Select("NotBySuffix01"),v);
                var index=DefinitionInspectFormatter.BuildInspectionRequest(Select("1"),v);
                Assert(id.Request?.ChoiceName=="NotBySuffix01" && index.Request?.ChoiceName=="NotBySuffix01","Lost exact child.");
                rows.Reverse();
            }
        });
        run("Visible resource aliases bind one object or fail before the query",()=>{
            var (v,_)=Sample();
            v.Economy.Resources=[new(){Name="Luxury17",MapResourceName="Resource12",LocalizedName="Shared",HasAppeared=true,IsDiscovered=true},
                new(){Name="Luxury12",MapResourceName="Resource12",HasAppeared=true,IsDiscovered=false}];
            foreach(string key in new[]{"POI_ResourceDeposit12","Resource12"})
                Assert(DefinitionInspectFormatter.NormalizeResourceDefinitionName(key,v)=="Luxury17","Resolved through a hidden resource.");
            v.Economy.Resources[1].IsDiscovered=true;
            var (q,_,code)=DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionType","resource"},{"definitionName","Resource12"}},v);
            Assert(q==null && code=="AmbiguousDefinition","Two resource IDs accepted.");
            Assert(DefinitionInspectFormatter.NormalizeResourceDefinitionName("Luxury17",v)=="Luxury17","Lost explicit ID.");
        });
        run("Settlement inspection labels each page and rejects a changed menu or second city",()=>{
            var (v,_)=Sample();v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;v.Meta.IsAlive=true;
            v.Settlements=[new(){SettlementGuid=11,Status="City",AvailableConstructions=[new(){DefinitionName="Fort",IsAvailable=true}]},
                new(){SettlementGuid=22,Status="City"}];
            var q=new DefinitionInspectionRequestDto{DefinitionType="constructible",DefinitionName="Fort",ContextCityId="11",MaxLines=1};
            var r=new DefinitionInspectionDto{Succeeded=true,Source="Engine",CacheStatus="Bypass",ViewerEmpireIndex=2,
                Turn=14,SandboxFrame=279,GameId="g",LoadId="l",DefinitionType=q.DefinitionType,DefinitionName="Fort",ContextCityId="11"};
            var frozen=SettlementDefinitionScope.Capture(q,v,2,14);
            string? Stamp()=>frozen?.Caption(q,v,r,false,"test");
            var line=Stamp();
            Assert(line?.Contains("contextCityId=11 | E2 T14 | Input F277 | Definition F279.")==true &&
                PanelPages.TryDefinition("first\nsecond","2",1,out var page,line) && page.Contains(line) &&
                page.Contains("second") && !page.Contains("first"),"Missing settlement context.");
            q.ContextCityId=r.ContextCityId="22";Assert(Stamp()==null,"Paired city mutation.");
            q.ContextCityId=r.ContextCityId="11";v.Settlements[0].AvailableConstructions[0].IsAvailable=false;
            Assert(Stamp()==null,"Updated menu paired with earlier observation.");
        });
        run("SR37 civic choice reports the exact child index and its title with an unaltered effect",()=>{
            var (v,d)=Sample();var choices=v.CultureAndCivics.Civics[0].Choices;
            choices.Reverse();
            foreach(var c in choices){
                d.ChoiceName=c.Name;
                string text=DefinitionInspectFormatter.FormatResult(d,v,false);
                Assert(text.Contains($" | Civic title=`Topic` | Option=`{c.LocalizedName.Trim()}` | `choice={c.ChoiceIndex}`") &&
                    text.Contains("+2 Stability") && !text.Contains(" | Localized=") &&
                    !DefinitionInspectFormatter.FormatResult(d,v,false,true).Contains(" | Option="),"wrong child "+text);
            }
        });
        run("SR37 civic choice requires a unique scoped engine lookup and unambiguous row",()=>{
            for(int k=0;k<27;k++){
                var (v,d)=Sample();var p=v.CultureAndCivics.Civics[0];var right=p.Choices[1];
                switch(k){
                    case 0:d.DefinitionType="event";break;
                    case 1:d.GameId="else";break;
                    case 2:d.LoadId="else";break;
                    case 3:d.Turn++;break;
                    case 4:d.SandboxFrame++;break;
                    case 5:d.ViewerEmpireIndex=0;break;
                    case 6:d.Succeeded=false;break;
                    case 7:d.Source="Humanizer";break;
                    case 8:d.FailureReason="Failed";break;
                    case 9:d.ContextCityId="746";break;
                    case 10:d.ContextArmyId="693";break;
                    case 11:d.ResolvedFromParticipationName="Other";break;
                    case 12:d.DefinitionName="Other";break;
                    case 13:d.ChoiceName="Other";break;
                    case 14:d.LocalizedName="Different";break;
                    case 15:v.CultureAndCivics.Civics.Add(p);break;
                    case 16:v.UnavailableSections.Add("Civics");break;
                    case 17:p.Choices[0].ChoiceIndex=1;break;
                    case 18:p.Choices[0].Name=right.Name.ToUpperInvariant();break;
                    case 19:right.LocalizedName="Topic";break;
                    case 20:right.LocalizedName="No\nOther";break;
                    case 21:right.LocalizedName="A`";break;
                    case 22:right.ChoiceIndex=-1;break;
                    case 23:p.Choices.Clear();break;
                    case 24:v.Meta.SeatObservationSequence=null;break;
                    case 25:v.Meta.BridgeVersion="0.6.19";break;
                    case 26:v.Meta.WorldSeed=4;break;
                }
                Assert(CivicInspectionLabel.Describe(d,v)=="","unverified label "+k);
            }
        });
    }
}