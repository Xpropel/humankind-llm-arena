using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPublicStarFormulaTests(Action<string,Action> run)
    {
        const string owner="Fame_EraStar_Builder",key=owner+"_Level1",basis=owner+"_Base",other="Fame_EraStar_Other";
        const string text="NbEra * 4 + 6";
        var v=FieldView(0);
        var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;m.Turn=4;m.SandboxFrame=689;
        var request=new DefinitionInspectionRequestDto{DefinitionType="era",DefinitionName=key};
        LiveRpnFormulaDto Expr(string name,string expr)=>new(){Key=name,TargetType="MajorEmpire",InfixFormula=expr};
        MatchRulesSnapshotDto Rules()=>new(){GameId=m.GameId,LoadId=m.LoadId,ExtractedTurn=4,SandboxFrame=689,
            Formulas=new(){[key]=Expr(key,text),[basis]=Expr(basis,"(NbEra + 1) ^ 1.8 * 7")},
            TimelineAndEras=new(){EraStars=[new(){DefinitionName=owner,BaseRpnName=basis,LevelsCount=2,
                GameplayOrientation="Builder",MaxFameRewardExact=100,Levels=[
                    new(){LevelIndex=1,DeltaRpnName=key,UseCustomDelta=false},
                    new(){LevelIndex=2,DeltaRpnName=owner+"_Level2",UseCustomDelta=false}]}]}};
        string? Read(MatchRulesSnapshotDto rules)=>InspectionAndMetaToolHandler.ExplainStarFormula(v,0,4,request,rules);
        run("SR37 Catch-Up labels stay read-only and only an exact listed formula gets a search hint",()=>{
            const string id="Fame_EraStar_Catchup_Threshold",label="Fame_EraStar_Catchup";
            const string hint="Search view_panel(tab=\"rules\",targetId=\"formulas:"+id+"\")";
            var own=FieldView(0);
            own.Meta.BridgeVersion="0.6.20";own.Meta.Turn=4;own.Meta.SandboxFrame=689;
            var data=Rules();
            data.TimelineAndEras.EraStarCatchups.Add(new(){DefinitionName=label,ThresholdRpnName=id});
            string Panel()=>CurrentRulesPanel.Format(own,data,null,"eras_stars");
            string Row()=>Panel().Split('\n').Single(l=>l.Contains("ThresholdRpn=")).TrimEnd('\r');
            string Search()=>CurrentRulesPanel.Format(own,data,null,"formulas:"+id);
            bool Missing()=>Row().EndsWith("Exact formula unconfirmed.",StringComparison.Ordinal) && !Row().Contains("formulas:");
            Assert(Missing(),"no such formula");
            data.Formulas[id+"_Other"]=Expr(id+"_Other",text);
            Assert(Search().Contains(id+"_Other") && Missing(),"keyword match substituted for the key");
            data.Formulas[id]=Expr(id,text);
            Assert(Row().Contains("Skip inspect_definition for this row.") && Row().Contains(hint) &&
                Search().Contains($"- `{id}` = `{text}`") &&
                CurrentRulesPanel.SupportsSection("formulas:"+id),"missing exact rule search");
            foreach(string name in new[]{label,id,id.ToLowerInvariant(),id+"_Other"})
                Assert(InspectionAndMetaToolHandler.ExplainStarSelection(own,0,4,
                    new(){DefinitionType="era",DefinitionName=name},data)==null,"new unsupported era alias");
            Assert(InspectionAndMetaToolHandler.ExplainStarSelection(own,0,4,
                new(){DefinitionType="era",DefinitionName=key},data)?.Contains("L1 threshold increment")==true,
                "ordinary formula failed");
            data.Formulas["Duplicate"]=Expr(id.ToLowerInvariant(),text);
            Assert(Missing(),"case-ambiguous entry");data.Formulas.Remove("Duplicate");
            data.Formulas[id]=Expr(id.ToLowerInvariant(),text);
            Assert(Missing(),"row key differs from dictionary key");
            foreach(string value in new[]{"","  ","unknown","x ...","x …","partial?","x\ny"}){
                data.Formulas[id]=Expr(id,value);
                Assert(Missing(),"missing or incomplete expression");
            }
            data.Formulas[id]=Expr(id,text);
            data.TimelineAndEras.EraStarCatchups[0].ThresholdRpnName=id.ToLowerInvariant();
            Assert(Missing(),"only case-insensitive match");
            data.TimelineAndEras.EraStarCatchups[0].ThresholdRpnName=id;
            own.UnavailableSections.Add("EraAndCulture");
            Assert(Missing(),"incomplete source");own.UnavailableSections.Clear();
            data.Formulas[id]=Expr(id,text);
            Assert(Row().Contains(hint),"valid lookup did not recover");
            data.SandboxFrame=688;
            Assert(!Panel().Contains(hint),"stale panel");data.SandboxFrame=689;
            data.LoadId="other";
            Assert(!Panel().Contains(hint),"wrong load");data.LoadId=m.LoadId;
            own.Meta.BridgeVersion="0.6.19";
            Assert(Row().Contains("ThresholdRpn="+id) && !Row().Contains("Skip inspect_definition") &&
                !Row().Contains(hint),"legacy output changed");
        });
        run("SR37 public star groups identical increments without blending basis, level or earned Fame",()=>{
            var rules=Rules();string second=owner+"_Level2";
            rules.Formulas[second]=Expr(second,text);
            var selected=new DefinitionInspectionRequestDto{DefinitionType="era",DefinitionName=owner};
            v.EraAndCulture.EraStars=[new(){DefinitionName=owner,Orientation="Builder",MaxLevel=2,CurrentScoreExact=1,
                NextThresholdExact=11,AllThresholdsExact=[11,35],FameRewardKnown=true,FameRewardExact=250}];
            string? Full()=>InspectionAndMetaToolHandler.ExplainStarSelection(v,0,4,selected,rules);
            var result=Full()!;
            Assert(result.Contains("Base = (NbEra + 1) ^ 1.8 * 7") && result.Contains("L1, L2 increment = "+text) &&
                result.Split(text).Length==2 && result.Contains("Current L1 Fame 250") && result.Contains("Goals L1 11, L2 35"),"wrong group");
            Assert(!Read(rules)!.Contains("Public objective formulas (unevaluated)") &&
                Read(rules)!.Contains("Expression (unevaluated) "+text),"single-key reply changed");
            rules.Formulas[second].InfixFormula="NbEra * 7";
            Assert(Full()!.Contains("L1 increment = "+text) && Full()!.Contains("L2 increment = NbEra * 7"),"merged different rules");
            rules.Formulas[second].TargetType="Unit";
            Assert(!Full()!.Contains("Base = ") && !Full()!.Contains("NbEra"),"incomplete set");
            rules.Formulas[second].TargetType="MajorEmpire";rules.Formulas[second].InfixFormula="bad\nformula";
            Assert(!Full()!.Contains("Base = "),"unsafe expression");
            rules.Formulas[second].InfixFormula=text;rules.SandboxFrame--;
            Assert(Full()==null,"stale view");
        });
        run("SR37 definition selector advertises only canonical trait and construction types",()=>{
            var spec=System.Text.Json.JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["inspect_definition"].OpenAiDefinition);
            var selected=spec.GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("definitionType");
            var options=selected.GetProperty("enum").EnumerateArray().Select(x=>x.GetString()).ToList();
            string description=selected.GetProperty("description").GetString()!;
            Assert(description.Contains("LegacyTrait_ IDs use factionTrait") && !description.Contains("legacyTrait") &&
                description.Contains("Extension_ArtificialWonder_ IDs use constructible") &&
                options.Contains("factionTrait") && !options.Contains("legacyTrait"),"canonical menu");
            foreach(string alias in new[]{"legacyTrait","legacyFactionTrait","district","infrastructure"}){
                var kind=HumankindArena.PlayerScope.DefinitionInspectionCodes.NormalizeDefinitionType(alias);
                Assert(!options.Contains(alias) && options.Contains(kind),"input alias "+alias);
            }
        });
        run("SR37 public formula references bind one base or increment and keep player thresholds distinct",()=>{
            var rules=Rules();request.DefinitionName=key;
            v.EraAndCulture.EraStars=[new(){DefinitionName=other,Orientation="Builder",MaxLevel=2,CurrentScoreExact=444}];
            string first=Read(rules)!;
            Assert(first.Contains(key+" | L1 threshold increment for "+owner) &&
                first.Contains("Expression (unevaluated) "+text) && first.Contains("No unique current progress") &&
                !first.Contains("444") && InspectionAndMetaToolHandler.ExplainEraStar(v,0,4,request,rules)==null,
                "A formula was treated as a star or aligned by orientation.");
            v.EraAndCulture.EraStars=[new(){DefinitionName=owner,Orientation="Builder",MaxLevel=2,UnlockedLevel=0,CurrentScoreExact=1,
                NextThresholdExact=11,FameRewardKnown=true,FameRewardExact=250,AllThresholdsExact=[11,35]}];
            string current=Read(rules)!;
            Assert(current.Contains("Next 11") && current.Contains("Current L1 Fame 250") && current.Contains("MaxFame basis 100") &&
                current.Contains("Goals L1 11, L2 35"),"The symbolic increment displaced the actual objective.");
            request.DefinitionName=basis;
            Assert(Read(rules)?.Contains("threshold base for "+owner)==true &&
                Read(rules)!.Contains("(NbEra + 1) ^ 1.8 * 7"),"Wrong base relationship.");
            request.DefinitionName=other;
            rules.Formulas[other]=Expr(other,text);
            Assert(Read(rules)==null,"An unreferenced formula became an era.");
            // No parsing of suffixes. Only the relationship from the current table matters.
            rules.TimelineAndEras.EraStars[0].Levels[1].DeltaRpnName=other;
            Assert(Read(rules)?.Contains("L2 threshold increment")==true,"A legitimate nonstandard key was guessed from its spelling.");
            request.DefinitionName=key;
        });
        run("SR37 public formula references reject duplicate owners, inactive deltas, unsafe text and stale frames",()=>{
            request.DefinitionName=key;
            foreach(Action<MatchRulesSnapshotDto> change in new Action<MatchRulesSnapshotDto>[]{
                r=>r.GameId="other",r=>r.LoadId="other",r=>r.ExtractedTurn=3,r=>r.SandboxFrame=688,
                r=>r.TimelineAndEras.Eras.Add(new(){DefinitionName=key}),
                r=>r.TimelineAndEras.EraStars.Add(new(){DefinitionName=key}),
                r=>r.TimelineAndEras.EraStars.Add(new(){DefinitionName=other,BaseRpnName=key}),
                r=>r.TimelineAndEras.EraStars.Add(new(){DefinitionName=owner}),
                r=>r.TimelineAndEras.EraStars.Add(null!),
                r=>r.TimelineAndEras.EraStars[0].Levels[0].LevelIndex=2,
                r=>r.TimelineAndEras.EraStars[0].Levels[0].UseCustomDelta=null,
                r=>{var a=r.TimelineAndEras.EraStars[0].Levels[0];a.UseCustomDelta=true;a.CustomDeltaExact=5;},
                r=>r.TimelineAndEras.EraStars[0].Levels[1].DeltaRpnName=key.ToLowerInvariant(),
                r=>r.TimelineAndEras.EraStars[0].BaseRpnName=key,
                r=>r.TimelineAndEras.EraStars[0].LevelsCount=3,
                r=>r.Formulas.Clear(),r=>r.Formulas[key].Key=other,r=>r.Formulas[key].TargetType="Unit",
                r=>r.Formulas[other]=Expr(key,text),r=>r.Formulas[owner]=Expr(owner,text),
                r=>r.Formulas[key.ToUpperInvariant()]=Expr(key.ToUpperInvariant(),text),
                r=>r.Formulas[key].InfixFormula="bad\ntext",r=>r.Formulas[key].InfixFormula=" ",
                r=>r.Formulas[key].InfixFormula=new string('1',769),r=>r.Formulas[key]=null!
            }){
                var r=Rules();change(r);Assert(Read(r)==null,"Unverified formula was shown.");
            }
            var valid=Rules();
            Assert(InspectionAndMetaToolHandler.ExplainStarFormula(v,2,4,request,valid)==null &&
                InspectionAndMetaToolHandler.ExplainStarFormula(v,0,5,request,valid)==null,"Wrong clock or seat.");
            request.ContextTileIndex=3;Assert(Read(valid)==null,"Unrelated tile attached.");request.ContextTileIndex=-1;
            request.DefinitionType="unitAbility";Assert(Read(valid)==null,"Wrong definition type.");request.DefinitionType="era";
            request.DefinitionName=key.ToLowerInvariant();Assert(Read(valid)==null,"Case mismatch.");
            request.DefinitionName=key;Assert(Read(valid)!=null,"Unmodified evidence stopped resolving.");
        });
    }
}
