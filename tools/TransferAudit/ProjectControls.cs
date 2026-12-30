using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void ProjectControls(Action<bool,string> check)
    {
        StampedHeadControls(check);
        SharedInvestmentSummaryControls(check);
        WonderPanelControls(check);
        J Data(object input)=>JsonSerializer.SerializeToElement(input);
        J Change(J seed,Action<JsonNode> edit){var n=JsonNode.Parse(seed.GetRawText())!;edit(n);return Data(n);}
        var header=new{Seat=1,VerifiedSlot=true,Project="Garden",Participation="Contribute",Status="InConstruction",Tile=1634,Cost=700000,Invested=415730};
        var sim=Data(new{Seat=1,OwnSites=new[]{new{Id=949,Constructions=new[]{new{Id=671,Definition="Contribute",Invested=0,Cost=700000}}}},
            Simulation=new{Seat=1,Frame=454,ProjectReadback=1,Projects=new[]{new{Observed=header,Contributors=new[]{949}}},
                Settlements=new[]{new{Id=949,Construction=new{Items=new[]{new{Id=671,Definition="Contribute",Shared=true,Invested=0,Cost=700000}}}}}}});
        var item=new{DefinitionName="Contribute",ConstructionId=671,QueueIndex=0,Category="EmpireWideConstructionParticipation",
            TargetTileIndex=-1,InvestedProductionExact=415.73m,ProductionCostExact=700,Presentation=new{ProductionInvestedExact=0}};
        var v=Data(new{Meta=new{EmpireIndex=1,SandboxFrame=453,WorldWidth=76,WorldHeight=43},
            Settlements=new[]{new{SettlementGuid=949,ObservedConstructionQueueLength=1,ConstructionQueue=new[]{item}}},
            WondersAndProjects=new{EmpireWideConstructions=new[]{new{EmpireIndex=1,Status="InConstruction",DefinitionName="Garden",
                ParticipationDefinitionName="Contribute",ParticipantsObserved=true,IsAllocated=true,TileIndex=1634,
                CostExact=700,InvestedExact=415.73m,ParticipatingSettlementGuids=new[]{949}}}}});
        ProjectAmount Sample(J raw,J shown)=>PooledAmount(raw,shown,1,453,1000,"949",0,"Invested","AsOf");
        var fact=Sample(sim,v);
        check(AmountScope(fact)=="DistinctLevelsVerified" && AmountScope(fact with {Local=""})=="ProjectOnlyNoLocalReading" &&
            AmountScope(fact with {Ui=""})=="ProjectOnlyPartialLocalReading","29.local-coverage");
        check(AmountScope(fact with {Ui="5"})=="LocalUiMismatch" &&
            AmountScope(fact with {Projection="7"})=="LocalProjectionMismatch" &&
            AmountScope(fact with {Simulation="8"})=="ProjectTotalMismatch","29.detect-wrong-level");
        string prompt="Garden (`Garden`) @(0,2) (Owner=E1, `InConstruction` | Progress=`59.3%`, `415.73/700` Ind, time unknown)";
        bool Delivered(params string[] body)=>ScopePrompt(body,"Garden",1,"Invested","415.73")=="Match";
        check(Delivered(prompt) && ScopePrompt([prompt],"Garden",1,"Cost","700")=="Match" &&
            !Delivered(prompt.Replace("415.73","0")) && !Delivered(prompt,prompt),"29.single-exact-project-line");
        check(!Delivered(prompt.Replace("E1","E10")) && !Delivered(prompt.Replace("Garden","Other")) &&
            !Delivered("## [L4] Notebook",prompt) && !Delivered(prompt+"  `415.73/700` Ind") &&
            !Delivered(prompt+" (Owner=E1, `Other`)"),"29.reject-foreign-project-or-notes");

        check(fact.Status=="ProjectTotalMatches" && fact.Projection=="0" && fact.Ui=="0" && fact.Local=="0" &&
            fact.Simulation=="415.73" && fact.Shown=="415.73" && fact.Parent=="Garden","29.shared-amounts-have-distinct-scope");
        check(Sample(sim,Change(v,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["InvestedProductionExact"]=0)).Status=="ProjectTotalMismatch" &&
            Sample(sim,Change(v,n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["InvestedExact"]=0)).Status=="ProjectTotalMismatch",
            "29.local-value-substituted-for-pooled");
        check(!Sample(Change(sim,n=>n["Simulation"]!["Projects"]![0]!["Observed"]!["Seat"]=2),v).Compared &&
            !Sample(Change(sim,n=>n["Simulation"]!["Projects"]![0]!["Observed"]!["VerifiedSlot"]=false),v).Compared &&
            !Sample(Change(sim,n=>n["Simulation"]!["Projects"]![0]!["Contributors"]![0]=950),v).Compared,"29.owner-allocation-contributor");
        check(!Sample(Change(sim,n=>n["Simulation"]!["Frame"]=455),v).Compared &&
            !Sample(Change(sim,n=>n["Simulation"]!["Projects"]!.AsArray().Add(n["Simulation"]!["Projects"]![0]!.DeepClone())),v).Compared &&
            !Sample(sim,Change(v,n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["ParticipantsObserved"]=false)).Compared,"29.clock-duplicate-and-hidden-owners");
        check(!Sample(Change(sim,n=>n["Simulation"]!["Settlements"]![0]!["Construction"]!["Items"]![0]!["Id"]=670),v).Compared &&
            Sample(Change(sim,n=>n["Simulation"]!.AsObject().Remove("ProjectReadback")),v) is
                {Status:"NoDirectRule",Compared:false,Shown:"415.73",Projection:"0"},"29.no-inferred-historical-proof");
        string line="- `[0]` Garden (`Contribute`) | `415.73/700` Ind | Game UI queued · shared project total 415.73/700 Ind · local participation UI 0/? Ind";
        bool Show(string text)=>PrintedFinalRow(text,Data(item),false,76,43);
        check(Show(line) && !Show(line.Replace("0/?","999/?")) && !Show(line.Replace("total 415.73","total 0")) &&
            !Show(line+" · local participation UI 999/? Ind"),"29.bound-city-and-parent-labels");
        string legacy=line.Split(" · shared")[0]+" · UI progress 0/? Ind";
        check(Show(legacy) && !Show(legacy.Replace("0/?","999/?")) && !Show(legacy.Replace("0/?","?/0")),
            "29.legacy-participation-ui-amount");
        check(ProjectVersion(Data(new{}))==0 && ProjectVersion(Data(new{ProjectReadback=1}))<0 &&
            ProjectVersion(Data(new{DetailSchema=3,EconomicReadback=1,BilateralReadback=1,CommandReadback=1,TravelReadback=1,ProjectReadback=1}))==1,
            "29.require-sequential-observer-version");
    }
}
