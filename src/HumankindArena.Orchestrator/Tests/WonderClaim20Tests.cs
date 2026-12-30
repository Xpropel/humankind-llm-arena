using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunWonderClaim20Tests(Action<string,Action> Run)
    {
        Run("R276. An absent claim check cannot direct wonder placement to the district survey",()=>{
            var v=Batch2BaseView(1);v.Meta.BridgeVersion="0.6.20";
            var w=new ArtificialWonderDto{DefinitionName="Extension_ArtificialWonder_Era4_Test",EraIndex=4,
                Status="Unclaimed",CanClaimNow=true,ClaimCheckKnown=null};
            v.WondersAndProjects.ArtificialWonders=[w];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"wonders",null);
            string missing=Panel();
            Assert(missing.Contains("CanClaimNow=unreported. Confirm your claim before map_city(cityId=") &&
                missing.Contains("previewItem=") && !missing.Contains(":placements"),"Missing or wrong wonder fallback.");
            foreach(bool available in new[]{true,false}){
                w.ClaimCheckKnown=true;w.CanClaimNow=available;
                string full=Panel();
                Assert(full.Contains(EnginePanelInspector.WonderClaimCard(v,w)) && !full.Contains("Confirm your claim before"),
                    "A known claim reading was replaced.");
            }
        });
        Run("T48 summary and panel never turn a hidden completed wonder into an available claim",()=>{
            var v=Batch2BaseView(3);v.Meta.BridgeVersion="0.6.20";v.EraAndCulture.CurrentEraIndex=3;
            var built=new ArtificialWonderDto{DefinitionName="Extension_ArtificialWonder_Era1_HangingGardensOfBabylon",
                Status="Built",IsBuilt=true,EraIndex=1,ClaimCheckKnown=true,CanClaimNow=false,
                ClaimFailureFlags="ArtificialWonderAlreadyClaimed|NotEnoughWonderCulturalStock"};
            var open=new ArtificialWonderDto{DefinitionName="Extension_ArtificialWonder_Era3_AngkorWat",
                Status="Unclaimed",EraIndex=3,ClaimCheckKnown=true,CanClaimNow=false,
                ClaimFailureFlags="NotEnoughWonderCulturalStock"};
            v.WondersAndProjects.ArtificialWonders=[built,open];
            var read=EnginePanelInspector.WonderClaimCard(v,built);
            Assert(read.Contains("Status=Built | CanClaimNow=False") && read.Contains("CurrentOwner=unreported") &&
                read.Contains("ClaimedBy=unreported") && !read.Contains("Unclaimed"),"Unreported owner reopened a wonder.");
            foreach(var text in new[]{EnginePanelInspector.InspectPanel(v,"wonders",null),Batch2Prompt(v)})
                Assert(text.Contains(read) && text.Contains("Status=Unclaimed | CanClaimNow=False") &&
                    !text.Contains("Unclaimed [`ArtificialWonderAlreadyClaimed"),"Two player surfaces disagreed. "+text[..Math.Min(200,text.Length)]);
        });
        Run("T48 all visible statuses survive a late-game list without inferring an owner",()=>{
            var v=Batch2BaseView(3);v.Meta.BridgeVersion="0.6.20";v.EraAndCulture.CurrentEraIndex=3;
            var cards=Enumerable.Range(0,14).Select(i=>new ArtificialWonderDto{
                DefinitionName=$"Extension_ArtificialWonder_Era3_Test_{i:00}",
                Status=i<11?"Built":"Unclaimed",EraIndex=3,IsBuilt=i<11,ClaimCheckKnown=true,
                CanClaimNow=false,ClaimerEmpireIndex=i<7?3:null,ClaimedByEmpireIndex=i<7?3:null,
                CurrentEmpireIndex=i<7?3:null,IsClaimedByViewer=i<7,
                ClaimFailureFlags=i==10?"ArtificialWonderAlreadyClaimed":i<11?
                    "ArtificialWonderAlreadyClaimed|NotEnoughWonderCulturalStock":"NotEnoughWonderCulturalStock"
            }).ToList();
            v.WondersAndProjects.ArtificialWonders=cards;
            var prompt=Batch2Prompt(v);
            foreach(var card in cards)
            {
                string? row=prompt.Split('\n').SingleOrDefault(s=>s.Contains(card.DefinitionName));
                Assert(row!=null && row.TrimEnd('\r').EndsWith(EnginePanelInspector.WonderClaimCard(v,card),StringComparison.Ordinal),
                    "Mixed public information or lost card "+card.DefinitionName+" line="+(row??"<none>"));
            }
        });
        Run("Claimant, present owner and eligibility have separate disclosure and contact checks",()=>{
            var v=new EmpireCompleteHumanView{Meta=new(){EmpireIndex=0,NumberOfMajorEmpires=4,BridgeVersion="0.6.20"}};
            var card=new ArtificialWonderDto{DefinitionName="Card",Status="Built",IsBuilt=true,
                ClaimerEmpireIndex=0,ClaimedByEmpireIndex=0,CurrentEmpireIndex=3,IsClaimedByViewer=true};
            string Detail()=>EnginePanelInspector.WonderClaimCard(v,card);
            Assert(Detail().Contains("CanClaimNow=unreported") && Detail().Contains("ClaimedBy=E0") &&
                Detail().Contains("CurrentOwner=unreported") && !Detail().Contains("E3"),"Owner inferred through fog.");
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            Assert(Detail().Contains("CurrentOwner=E3"),"A public change of owner was lost.");
            ProjectViewerRules.RestrictWonder(v.Meta,card,0,_=>false);
            Assert(card.ClaimerEmpireIndex==0 && card.CurrentEmpireIndex==3 && card.Column<0,"Site implied ownership.");
            v.WondersAndProjects.ArtificialWonders=[card];
            Assert(PlayerViewBoundary.HasSafeProjects(v,[]),"Known transfer not accepted.");
            card.ClaimedByEmpireIndex=2;Assert(!PlayerViewBoundary.HasSafeProjects(v,[]),"Conflicting claimants.");
            card.ClaimedByEmpireIndex=0;card.Status="Unclaimed";
            Assert(!PlayerViewBoundary.HasSafeProjects(v,[]),"Built object appeared unclaimed.");
        });
    }
}
