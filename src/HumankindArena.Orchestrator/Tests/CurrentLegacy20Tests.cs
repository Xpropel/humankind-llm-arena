using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCurrentLegacy20Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Own(string[]? group=null,string[]? names=null)
        {
            var v=CivicComparisonView();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.EmpireGuid=321;
            v.Meta.SandboxFrame=72;
            v.Meta.IsAlive=true;
            v.EraAndCulture=JsonSerializer.Deserialize<EraAndCultureState>(JsonSerializer.Serialize(new
            {
                CurrentEraIndex=3,CurrentFactionName="SelectedActor",
                LegacyTraitNames=names??["Earlier","Visible_B","Visible_A"],
                CurrentEraLegacyTooltipTraits=group??["Visible_B","Visible_A"]
            }))!;
            return v;
        }
        static NativeEmpireQueryRequest Select(EmpireCompleteHumanView v) => new()
        {
            Viewer=v.Meta.EmpireIndex,Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,GameId=v.Meta.GameId,Kind="current_legacy_tooltip"
        };
        static NativeEmpireQueryResponse Reply(NativeEmpireQueryRequest q,string[]? names=null,string?[]? lines=null,
            int era=3,int owner=321,string culture="SelectedActor",int frame=73,string? title="UI title")
        {
            var ordered=names??["Visible_B","Visible_A"];
            var text=lines??["Tooltip line B","Tooltip line A"];
            var rows=ordered.Select((trait,i)=>new {TraitName=trait,Title=title,Effects=i<text.Length?text[i]:null}).ToArray();
            return JsonSerializer.Deserialize<NativeEmpireQueryResponse>(JsonSerializer.Serialize(new
            {
                Selection=q,Succeeded=true,RequestStatus="Completed",SandboxFrame=frame,
                CurrentLegacyTooltip=new { ViewerEmpireGuid=owner,CurrentEraIndex=era,CurrentFactionName=culture,Rows=rows }
            }))!;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string selector,
            Func<NativeEmpireQueryRequest,NativeEmpireQueryResponse> respond) =>
            LiveEmpirePreviewPanel.ReadAsync(v,v.Meta.EmpireIndex,v.Meta.Turn,"cultures",selector,null,
                (q,_,_)=>Task.FromResult<NativeEmpireQueryResponse?>(respond(q)),CancellationToken.None).GetAwaiter().GetResult();
        static NativeEmpireQueryResponse Never(NativeEmpireQueryRequest _) =>
            throw new InvalidOperationException("Rejected selection reached the bridge.");

        Run("LegacyTooltip20 the current acquisition exposes one typed read in native display order",()=>
        {
            var v=Own();
            string panel=EnginePanelInspector.InspectPanel(v,"cultures",null);
            Assert(panel.Contains("legacy_current") && !EnginePanelInspector.InspectPanel(v,"cultures","stars").Contains("legacy_current"),
                "The collection belongs only on the full culture panel.");
            int dispatches=0;
            var outcome=Read(v,"legacy_current",q=>
            {
                dispatches++;
                Assert(EmpirePreviewChecks.SameRequest(q,Select(v)),"A player selector injected a trait, context or another actor.");
                return Reply(q);
            });
            string t=outcome.Feedback;
            Assert(dispatches==1 && outcome.Succeeded && t.Contains("UI title") && t.Contains("Empire screen") && t.Contains("era 3") &&
                t.Contains("Tooltip line B") && t.IndexOf("Tooltip line A",StringComparison.Ordinal)>
                t.IndexOf("Tooltip line B",StringComparison.Ordinal) && !t.Contains("Earlier"),
                "A collection was sorted, combined with the history, or not shown.");
        });
        Run("LegacyTooltip20 absent or partial menus, other actors and narrative parameters never select a collection",()=>
        {
            var v=Own();
            var q=Select(v);
            Assert(EmpirePreviewChecks.CanQuery(v,q),"A verified collection was rejected.");
            foreach (Action<NativeEmpireQueryRequest> inject in new Action<NativeEmpireQueryRequest>[] {
                a=>a.DefinitionName="Next",a=>a.PartnerEmpireIndex=1,a=>a.Viewer++,a=>a.GameId="other",a=>a.LoadId="other",
                a=>a.Turn++,a=>a.NarrativeEventGuid=74,a=>a.ChoiceIndex=0,a=>a.OsmosisEventId="story",
                a=>a.PropertyName="condition",a=>a.EntityGuid=1,a=>a.TileIndices=[],a=>a.ContextGuid=23})
            {
                var poisoned=Select(v);inject(poisoned);
                Assert(!EmpirePreviewChecks.CanQuery(v,poisoned),"A supplied subject or query context escaped the empty selector.");
            }
            foreach (var id in new[]{"legacy_current:1","legacy_current:Earlier","legacy_current:story:7","legacy_current:","legacy_current 0"})
                Assert(!Read(v,id,Never).Succeeded,"A malformed selector bound to the current tooltip.");
            Assert(!LiveEmpirePreviewPanel.TryParseSelector("events","legacy_current",out _),"A story can address a collection.");
            foreach (var invalid in new[]{Own([]),Own(["Visible_A"]),Own(["Visible_A","Visible_B"]),
                Own(["Earlier","Visible_B"]),Own(["Visible_B","Hidden"]),Own(["","Visible_A"])})
                Assert(!Read(invalid,"legacy_current",Never).Succeeded,"A missing or unrelated collection was requested.");
            v.EraAndCulture=new EraAndCultureState {CurrentEraIndex=3,CurrentFactionName="SelectedActor",LegacyTraitNames=["Visible_B","Visible_A"]};
            Assert(!Read(v,"legacy_current",Never).Succeeded,"The flat history was promoted to an era collection.");
        });
        Run("LegacyTooltip20 every visible receipt binds all names, frame, seat, era and payload",()=>
        {
            var v=Own();var q=Select(v);
            Assert(EmpirePreviewChecks.SafeResponse(v,v,q,Reply(q)),"A full native pair should be readable.");
            var mixed=Reply(q);mixed.NarrativeEvent=new NarrativeEventDetailsPreviewDto();
            var failed=Reply(q);failed.RequestStatus="Timeout";
            foreach (var invalid in new[]{Reply(q,["Visible_B"]),Reply(q,["Visible_B","Hidden"]),
                Reply(q,["Visible_A","Visible_B"]),Reply(q,["Visible_B","Visible_A","Future"]),
                Reply(q,lines:["Only",null]),Reply(q,era:4),Reply(q,owner:322),Reply(q,culture:"Other"),
                Reply(q,frame:71),Reply(q,title:null),Reply(q,title:"%unresolved"),mixed,failed})
            {
                Assert(!EmpirePreviewChecks.SafeResponse(v,v,q,invalid),"A mismatched or incomplete receipt passed.");
                var r=Read(v,"legacy_current",_=>invalid);
                Assert(!r.Succeeded && !r.Feedback.Contains("Tooltip line") && !r.Feedback.Contains("Hidden"),
                    "A rejected receipt reached the player.");
            }
        });
        Run("LegacyTooltip20 changed post-observations cannot authenticate an earlier group",()=>
        {
            var v=Own();var q=Select(v);
            foreach (var mutate in new Action<EmpireCompleteHumanView>[] {
                x=>x.Meta.IsAlive=false,x=>x.Meta.Turn++,x=>x.Meta.SandboxFrame=74,x=>x.Meta.SandboxFrame=71,
                x=>x.Meta.LoadId="load2",x=>x.Meta.EmpireIndex++,x=>x.Meta.EmpireGuid++,
                x=>x.EraAndCulture.CurrentEraIndex++,x=>x.EraAndCulture.CurrentFactionName="Other",
                x=>x.EraAndCulture.LegacyTraitNames.Reverse(),x=>x.UnavailableSections.Add("Domain2.EraAndCulture")})
            {
                var after=Own();mutate(after);
                Assert(!EmpirePreviewChecks.SafeResponse(v,after,q,Reply(q)),"Post-observation ownership changed.");
            }
            var good=Own();good.Meta.SandboxFrame++;
            Assert(EmpirePreviewChecks.SafeResponse(v,good,q,Reply(q)),"A later same-turn observation was rejected.");
        });
        Run("LegacyTooltip20 repeated names keep native positions and empty text remains distinct from unknown",()=>
        {
            var v=Own(["Same","Same"],["Earlier","Same","Same"]);
            var result=Read(v,"legacy_current",q=>Reply(q,["Same","Same"],["","Second line"]));
            Assert(result.Succeeded && result.Feedback.Contains("empty text") && result.Feedback.Contains("Second line") &&
                result.Feedback.Split("(`Same`)").Length==3,"Repeated rows were collapsed or empty text was fabricated.");
            Assert(!Read(v,"legacy_current",q=>Reply(q,["Same","Same"],[null,"Second line"])).Succeeded,
                "A missing result was accepted as explicitly empty.");
        });
    }
}
