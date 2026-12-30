using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCultureCard20Tests(Action<string,Action> Run)
    {
        const string current="Civilization_Era3_KhmerEmpire";
        const string quarter="Extension_Era3_FrankishKingdom";
        const string culture="Civilization_Era3_FrankishKingdom";
        const string unit="LandUnit_Era3_FrankishKingdom_CapetianKnights";
        const string trait="LegacyTrait_Era3_FrankishKingdom";
        static EmpireCompleteHumanView Opening()
        {
            var v=CivicComparisonView();
            v.Meta.IsAlive=true;
            v.Meta.BridgeVersion="0.6.20";
            v.EraAndCulture=new()
            {
                CurrentEraIndex=3,CurrentFactionName=current,
                HistoricalFactionNames=["Previous",current],
                HasNextFactionCatalog=true,
                CurrentEmblematicQuarterNames=["CurrentQuarter"],
                EmblematicUnitNames=["CurrentUnit"],LegacyTraitNames=["EarlierTrait"],
                NextEraCultureOptions=[
                    new(){FactionName=current,EraIndex=3,EmblematicQuarters=[new(){DefinitionName="CurrentQuarter"}]},
                    new(){FactionName=culture,EraIndex=3,Status="LockedByEraStars",IsAvailable=false,
                        EmblematicQuarters=[new(){DefinitionName=quarter,LocalizedName="Example district title"}],
                        EmblematicUnits=[new(){DefinitionName=unit}],LegacyTraits=[new(){DefinitionName=trait}]}]
            };
            return v;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string id,
            Action<DefinitionInspectionRequestDto,DefinitionInspectionDto>? callback=null,int? seat=null,string? page=null)
            =>LiveEffectPanel.ReadAsync(v,seat??v.Meta.EmpireIndex,"cultures","effects:"+id,page,(i,q,_)=>
            {
                Assert(q.ContextArmyId=="" && q.ContextUnitId=="" && q.ContextCityId=="" &&
                    q.ContextTileIndex<0 && q.ChoiceName=="","A menu card inferred instance context.");
                var d=new DefinitionInspectionDto{
                    ViewerEmpireIndex=i,GameId=v.Meta.GameId,Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,
                    SandboxFrame=v.Meta.SandboxFrame,DefinitionName=q.DefinitionName,DefinitionType=q.DefinitionType,
                    Succeeded=true,Source="Engine",Groups=[new(){SimpleEffectLines=["CardPayload"]}]
                };
                callback?.Invoke(q,d);
                return Task.FromResult<DefinitionInspectionDto?>(d);
            },CancellationToken.None).GetAwaiter().GetResult();
        static void Denied(EmpireCompleteHumanView v,string id,int? seat=null)
        {
            var result=Read(v,id,(_,_)=>throw new InvalidOperationException("Unlisted culture reached the database."),seat);
            Assert(!result.Succeeded && result.ErrorCode is "EffectTargetUnavailable" or "DefinitionInspectUnavailable" &&
                !result.Feedback.Contains("CardPayload"),"Unverified card exposed.");
        }
        Run("Culture20 one locked gallery member selects exactly its own engine definition",()=>{
            var v=Opening();
            foreach (var (id,type) in new (string,string)[]{
                (quarter,"constructible"),(unit,"unit"),(trait,"factionTrait"),(culture,"faction"),
                (current,"faction"),("CurrentQuarter","constructible"),("CurrentUnit","unit"),
                ("EarlierTrait","factionTrait"),("Previous","faction")})
            {
                int calls=0;
                var res=Read(v,id.ToLowerInvariant(),(q,d)=>{calls++;Assert(q.DefinitionType==type && q.DefinitionName==id,
                    "Wrong culture item or noncanonical name.");});
                Assert(res.Succeeded && calls==1 && res.Feedback.Contains("CardPayload"),"Listed card unavailable "+id+" "+res.Feedback);
            }
            var result=Read(v,culture+":"+quarter);
            Assert(result.Feedback.Contains("LockedByEraStars") && result.Feedback.Contains(culture) &&
                result.Feedback.Contains(quarter) && !v.EraAndCulture.NextEraCultureOptions[1].IsAvailable &&
                !result.Feedback.Contains(unit),"Definition card confused eligibility, owner or siblings.");
            Denied(v,"Example district title");Denied(v,"Extension_Era3_Unknown");Denied(v,current+":"+quarter);
            Denied(v,"Unknown:"+quarter);Denied(v,"Previous:"+trait);Denied(v,culture+"::"+quarter);
            Denied(v,quarter,v.Meta.EmpireIndex-1);
            Assert(Read(v,quarter,(_,_)=>throw new Exception("Invalid page reached the reader."),page:"0")
                .ErrorCode=="InvalidPage","A malformed page was silently replaced.");
            v.EraAndCulture.NextEraCultureOptions[1].EmblematicUnitNames=["LocalizedAlias"];
            Denied(v,"LocalizedAlias");
            v.EraAndCulture.NextEraCultureOptions[1].EmblematicQuarterName="LegacyAlias";
            Denied(v,"LegacyAlias");
            v.EraAndCulture.HasNextFactionCatalog=false;
            Denied(v,quarter);
            v.EraAndCulture.NextEraCultureOptions.Clear();
            Assert(EnginePanelInspector.InspectPanel(v,"cultures",null).Contains("CurrentQuarter") &&
                !EnginePanelInspector.InspectPanel(v,"cultures","stars").Contains("CurrentQuarter"),
                "Missing current card without a next-era menu or a card leaked into compact stars.");
            Assert(Read(v,"CurrentQuarter").Succeeded && Read(v,"CurrentUnit").Succeeded,
                "Current culture items disappeared with the next-era gallery.");
        });
        Run("Culture20 shared names require the exact visible parent and duplicate rows fail closed",()=>{
            var v=Opening();
            var rows=v.EraAndCulture.NextEraCultureOptions;
            rows.Add(new(){FactionName="Second",EmblematicQuarters=[new(){DefinitionName=quarter}]});
            Denied(v,quarter);
            Assert(Read(v,"Second:"+quarter).Succeeded && Read(v,culture+":"+quarter).Succeeded,
                "A distinct listed parent could not disambiguate shared members.");
            rows[2].EmblematicQuarters.Add(new(){DefinitionName=quarter});
            Denied(v,"Second:"+quarter);
            rows[1].EmblematicUnits.Add(new(){DefinitionName=quarter});
            Denied(v,culture+":"+quarter);
            rows.Add(new(){FactionName=culture.ToLowerInvariant()});
            Denied(v,culture);Denied(v,trait);
        });
        Run("Culture20 selected card needs matching reservation evidence and cannot certify adoption",()=>{
            var v=Opening();var e=v.EraAndCulture;
            e.NextEraCultureOptions.Clear();
            e.HasNextFactionCatalog=false;
            e.HasChosenNextFaction=true;e.NextFactionName=culture;
            Denied(v,culture);
            e.NextFactionChoice=new(){IsChosen=true,NextFactionName=culture,IsConfirmed=false};
            e.IsNextFactionConfirmed=false;
            Assert(Read(v,culture).Feedback.Contains("unconfirmed culture reservation") &&
                EnginePanelInspector.InspectPanel(v,"cultures",null).Contains("effects:"+culture),"Confirmed or lost a pending choice.");
            e.NextFactionChoice.IsConfirmed=true;
            Denied(v,culture);
            e.IsNextFactionConfirmed=true;
            Assert(Read(v,culture).Feedback.Contains("confirmed next culture"),"Confirmed choice unavailable.");
            e.NextFactionChoice.NextFactionName="Other";
            Denied(v,culture);
            v.Meta.IsAlive=false;
            Denied(v,current);
        });
        Run("Culture20 rechecks the original member, turn, status, actor and load across an asynchronous card read",()=>{
            foreach(var alter in new Action<EmpireCompleteHumanView,DefinitionInspectionDto>[]{
                (v,d)=>v.EraAndCulture.NextEraCultureOptions[1].EmblematicQuarters.Clear(),
                (v,d)=>v.EraAndCulture.NextEraCultureOptions[1].FactionName="Other",
                (v,d)=>v.EraAndCulture.NextEraCultureOptions[1].Status="Unlocked",
                (v,d)=>v.EraAndCulture.NextEraCultureOptions[1].IsAvailable=true,
                (v,d)=>v.EraAndCulture.CurrentEraIndex++,
                (v,d)=>v.Meta.LoadId=d.LoadId="another-load",
                (v,d)=>v.Meta.Turn=d.Turn=v.Meta.Turn+1,
                (v,d)=>{v.EraAndCulture.NextEraCultureOptions.Clear();d.Succeeded=false;
                    d.Message="CardPayload";d.FailureReason="DefinitionNotFound";},
                (v,d)=>d.ViewerEmpireIndex=1,
                (v,d)=>d.ResolvedFromParticipationName=quarter,
                (v,d)=>d.DefinitionType="faction",
                (v,d)=>d.DefinitionName="Other",
                (v,d)=>v.UnavailableSections.Add("Domain2.EraAndCulture")})
            {
                var v=Opening();
                var r=Read(v,quarter,(_,d)=>alter(v,d));
                Assert(!r.Succeeded && !r.Feedback.Contains("CardPayload"),"Stale, foreign or relabeled item accepted.");
            }
            var longView=Opening();
            var second=Read(longView,quarter,(_,d)=>d.Groups[0].SimpleEffectLines=[new string('a',34000),"LastEffect"],page:"2");
            Assert(second.Succeeded && second.Feedback.Contains("LastEffect"),"Long culture cards lost later pages.");
        });
    }
}
