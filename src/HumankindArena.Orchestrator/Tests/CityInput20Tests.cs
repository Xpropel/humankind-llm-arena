using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunCityInput20Tests(Action<string,Action> Run)
    {
        const string district="Extension_Base_PublicOrder";
        static EmpireCompleteHumanView Scene()=>new(){
            Meta=new(){GameId="G",LoadId="L",Turn=54,SandboxFrame=9000,BridgeVersion="0.6.20",EmpireIndex=0,WorldWidth=76,WorldHeight=41},
            Map=new(){HexTilesIncluded=true,ExploredHexTiles=[new(){TileIndex=1775,Column=27,Row=23,TerritoryIndex=31,
                VisibilityState="ExploredFogged"}],ExploredTerritories=[new(){TerritoryIndex=31,SettlementGuid=776,OwnerEmpireIndex=0}]},
            Settlements=[new(){SettlementGuid=776,Status="City",MainTerritoryIndex=31,
                Workplaces=[new(){WorkplaceType="Food"},new(){WorkplaceType="Industry"},new(){WorkplaceType="Money"},new(){WorkplaceType="Science"}],
                AvailableConstructions=[new(){DefinitionName=district,Category="ExtensionDistrict",IsPositionable=true}]}]};
        static NativeEmpireQueryRequest Select(string input)
        {
            if(!LiveEmpirePreviewPanel.TryParseSelector("cities",input,out var req) || req==null)throw new Exception(input);
            req.Viewer=0;req.GameId="G";req.LoadId="L";req.Turn=54;
            return req;
        }
        static ToolProcessOutcome FromTool(EmpireCompleteHumanView v,string id,int seat=0) =>
            new InspectionAndMetaToolHandler().ExecuteAsync(new ToolSessionContext(54,seat,new(),null!,null!,null!),
                new LlmToolCall{Id="test",Name="view_panel"},new ToolSpec{Name="view_panel"},
                new(){{"tab","cities"},{"targetId",id}},v,CancellationToken.None).GetAwaiter().GetResult();

        Run("T54 rejected transfer placeholders and malformed previews cannot fall through to a full city response",()=>{
            var v=Scene();
            foreach(var token in new[]{"776:outputs:Money:dest:10","776:outputs:Science:dest:10","776:outputs:Industry:dest:10",
                "776:outputs:Food:Money","776:outputs:Food:Money:1.5","776:outputs:Food:Food:1",
                "776:district_fail:"+district+":27:23","776:district_xy:"+district+":27","prop:list"})
            {
                var result=FromTool(v,token);
                Assert(!result.Succeeded && result.AuditedActions.Count==0 &&
                    result.ErrorCode is "InvalidEmpirePreviewSelector" or "EmpirePreviewOutOfScope",
                    "Malformed preview fell back to a general panel. "+result.ErrorCode);
                if (token.Contains("outputs"))
                    Assert(result.Feedback.Contains("destinationWorkplace") && result.Feedback.Contains("Food, Industry, Money, Science"),"Lost observed slots.");
            }
            var prop=FromTool(v,"prop:list");
            Assert(prop.Feedback.Contains("<cityId>:prop:list") && !prop.Feedback.Contains("776:"),"Guessed a settlement.");
            Assert(!FromTool(v,"776:outputs:Food:dest:1",2).Feedback.Contains("Science"),"Cross-seat slot hint.");
            Assert(!LiveEmpirePreviewPanel.IsCityRequest("cities","776:catalog") &&
                !LiveEmpirePreviewPanel.IsCityRequest("military","776:prop:list"),"Captured unrelated reads.");
        });
        Run("T54 coordinate path binds the unique observed cell and keeps the original index list distinct",()=>{
            var v=Scene();int reads=0;
            ToolProcessOutcome Read(string selector)=>LiveEmpirePreviewPanel.ReadAsync(v,0,54,"cities",selector,null,
                (q,_,_)=>{
                    reads++;
                    Assert(q.Kind==EmpirePreviewChecks.DistrictFailuresKind && q.SettlementGuid==776 &&
                        q.DefinitionName==district && q.TileIndices.SequenceEqual(new[]{1775}),"Incorrect tile selector.");
                    return Task.FromResult<NativeEmpireQueryResponse?>(new(){Selection=q,Succeeded=true,
                        RequestStatus="Completed",SandboxFrame=9000,DistrictFailures=new(){
                            SettlementGuid=776,DistrictName=district,Tiles=[new(){TileIndex=1775,Column=27,Row=23,
                                CanPlace=false,FailureFlags="IsInQueue"}]}});
                },CancellationToken.None).GetAwaiter().GetResult();
            string xy="776:district_xy:"+district+":27,23";
            string list="776:district_fail:"+district+":";
            Assert(Read(xy).Succeeded && Read(list+"1775").Feedback.Contains("IsInQueue") && reads==2,"Lost valid observed site.");
            var wrong=Read(list+"27,23");
            Assert(!wrong.Succeeded && wrong.Feedback.Contains("district_xy") && wrong.Feedback.Contains("indices"),"Inferred a coordinate from two indices.");
            Assert(!Read("776:district_xy:Hidden:27,23").Succeeded,"Guessed an unavailable card.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=1;
            Assert(!Read(xy).Succeeded && !Read(list+"1775").Succeeded,"Foreign territory.");
            v=Scene();v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);
            Assert(!Read(xy).Succeeded && !Read(list+"1775").Succeeded,"Duplicate cell.");
            v=Scene();v.Map.HexTilesIncluded=false;
            Assert(!Read(xy).Succeeded && !Read(list+"1775").Succeeded && reads==2,"Unbound read reached the engine.");
        });
        Run("District previews bind name, tile, geometry and the exact native placement verdict",()=>{
            var v=Scene();var q=Select("776:district_fail:"+district+":1775");
            var row=new DistrictTileFailureDto{TileIndex=1775,Column=27,Row=23,CanPlace=false,FailureFlags="IsInQueue"};
            var r=new NativeEmpireQueryResponse{Selection=q,Succeeded=true,RequestStatus="Completed",SandboxFrame=9000,
                DistrictFailures=new(){SettlementGuid=776,DistrictName=district,Tiles=[row]}};
            bool Safe()=>EmpirePreviewChecks.SafeResponse(v,v,q,r);
            Assert(Safe(),"Visible failure rejected.");
            row.CanPlace=true;Assert(!Safe(),"Inverted verdict.");row.CanPlace=false;
            row.Column=26;Assert(!Safe(),"Incorrect site.");row.Column=27;
            r.DistrictFailures.DistrictName="Another";Assert(!Safe(),"Cross-definition echo.");r.DistrictFailures.DistrictName=district;
            q.TileIndex=1775;Assert(!Safe(),"Ambiguous request.");q.TileIndex=null;
            v.Settlements[0].AvailableConstructions.Clear();
            Assert(!Safe(),"Arbitrary database lookup.");
            v.Settlements[0].ConstructionQueue.Add(new(){DefinitionName=district,Category="ExtensionDistrict",TargetTileIndex=1775});
            Assert(Safe(),"Missing owned queued card.");
        });
        Run("Settlement output simulation requires explicit matching selections including zero",()=>{
            var v=Scene();var q=Select("776:outputs:Food:Science:0");
            var d=new SettlementOutputsPreviewDto{SettlementGuid=776,OriginWorkplace="Food",DestinationWorkplace="Science",
                MovedPopulationsCount=0,MoneyNetExact=0};
            var r=new NativeEmpireQueryResponse{Selection=q,Succeeded=true,RequestStatus="Completed",SandboxFrame=9000,SettlementOutputs=d};
            bool Safe()=>EmpirePreviewChecks.SafeResponse(v,v,q,r);
            Assert(Safe(),"An explicit zero was lost.");
            q.MovedPopulationsCount=null;Assert(!Safe(),"Missing amount defaulted to zero.");q.MovedPopulationsCount=0;
            q.OriginWorkplace=null;Assert(!Safe(),"Missing workplace defaulted to Food.");q.OriginWorkplace="Food";
            d.DestinationWorkplace="Money";Assert(!Safe(),"Cross-workplace reply.");d.DestinationWorkplace="Science";
            d.MovedPopulationsCount=2;Assert(!Safe(),"Cross-count reply.");d.MovedPopulationsCount=0;
            v.Settlements[0].Workplaces.RemoveAt(0);Assert(!Safe(),"Workplace absent.");
        });
    }
}
