using System;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Standalone control. No manual repository, clock, service, executable command or fixture file.
// Use the identical source against an untouched R276/R277 mirror and then the candidate.
public static class R277SharedTailTests
{
    private const string Name = "Demo_Participation";
    private const string Kind = "EmpireWideConstructionParticipation";
    private const string Mark = " | project 14t · local UI 5t";
    private const string Rate = " at city rate";
    private const string Local = "City UI invested/cost 0/? Ind.";
    private const string Legacy = " [**PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`**]";
    private const string Short = " [**PAUSED SHARED** 0/t here]";
    private static QueuedConstructionDto Tail(EmpireCompleteHumanView v)=>v.Settlements[0].ConstructionQueue[1];
    private static EmpireWideConstructionDto Parent(EmpireCompleteHumanView v)=>v.WondersAndProjects.EmpireWideConstructions[0];
    private static ConstructionQueueTiming Timing(EmpireCompleteHumanView v)=>
        ConstructionQueueTiming.For(Tail(v),v.Settlements[0],v);

    private static EmpireCompleteHumanView Sample()
    {
        var v=new EmpireCompleteHumanView{
            Meta=new(){BridgeVersion="0.6.20",IsAlive=true,EmpireIndex=0,NumberOfMajorEmpires=4,EmpireGuid=111,
                GameId="synthetic",LoadId="only",Turn=56,SandboxFrame=21,SeatObservationSequence=25,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(21),WorldWidth=76,WorldHeight=42},
            Economy=new(){FixedPointScale=1000},Map=new(){HexTilesIncluded=true,TotalWorldTiles=3192}
        };
        v.WondersAndProjects.EmpireWideConstructions.Add(new(){
            DefinitionName="Demo_Project",ParticipationDefinitionName=Name,Status="InConstruction",
            IsAllocated=true,VisibleSiteOnly=false,EmpireIndex=0,TileIndex=923,IsFrozen=false,FailureFlags="None",
            CostExact=2800m,Cost=2800,InvestedExact=42.6m,Invested=42.6f,InvestedResource=42.6f,
            ProductionGainPerTurnExact=206.8m,ProductionGainPerTurn=206.8f,ParticipantsObserved=true,
            ParticipatingSettlementGuids=[746UL,2097UL],RemainingTurns=14,RawProductionTimer=14,
            NumberOfRemainingProductionTurns=14
        });
        void City(ulong id,int territory,bool first)
        {
            int turns=first?14:5;
            var c=new SettlementCompleteState{SettlementGuid=id,Name="Twin",Status="City",IsAbleToProduce=true,
                CityFlags="None",MainTerritoryIndex=territory,TileIndex=territory,Column=territory,Row=0,
                ObservedConstructionQueueLength=first?1:2,CurrentProductionInvested=first?42.6m:0m,
                CurrentProductionStock=0,Yields=new(){Industry=first?206.8f:387.4f}};
            if(!first)c.ConstructionQueue.Add(new(){QueueIndex=0,DefinitionName="Demo_District",
                Category="ExtensionDistrict",LocalizedName="District",ConstructionId=401,FailureFlags="None",
                ProductionCostExact=125m,ProductionCost=125,InvestedProductionExact=0,InvestedProduction=0,
                TargetTileIndex=3,TargetColumn=3,TargetRow=0,
                Presentation=new(){ConstructionQueueFrame=2,FailureFlags="None",RemainingProductionTurns=1}});
            c.ConstructionQueue.Add(new(){QueueIndex=first?0:1,DefinitionName=Name,LocalizedName="Participation",
                Category=Kind,ConstructionId=first?402UL:403UL,FailureFlags="None",TargetTileIndex=-1,
                TargetColumn=-1,TargetRow=-1,ProductionCostExact=2800m,ProductionCost=2800,
                InvestedProductionExact=42.6m,InvestedProduction=42.6f,TurnsRemainingEstimate=turns,
                Presentation=new(){ConstructionQueueFrame=2,FailureFlags="None",ProductionCostExact=null,
                    ProductionInvestedExact=0m,RemainingProductionTurns=turns,Frozen=false}});
            v.Settlements.Add(c);
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=territory,Claimed=true,OwnerEmpireIndex=0,
                IsOwnedByCity=true,SettlementGuid=id,SettlementCenterTileIndex=territory,SettlementName="Twin",
                SettlementStatus="City"});
        }
        City(746,1,false);City(2097,2,true);
        foreach(int i in new[]{1,2,3,923})v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i%76,Row=i/76,
            TerritoryIndex=i==2?2:1,VisibilityState="LiveVisible",TerrainType="TerrainType_Prairie",MovementType="Ground"});
        v.Map.ExploredTileCount=v.Map.VisibleTileCount=4;
        return v;
    }

    private static string Opening(EmpireCompleteHumanView v,SettlementCompleteState city)
    {
        // Invoke only the pure L2.4 formatter. This is not evidence of an actual send.
        var render=typeof(TurnPromptAssembler).GetMethod("AppendCityQueueAndBuildMenu",
            BindingFlags.NonPublic|BindingFlags.Static) ?? throw new MissingMethodException("L2.4");
        var sb=new StringBuilder();
        render.Invoke(null,new object?[]{sb,v,city,city.Name,PromptVerbosity.Full,false,null,null});
        return sb.ToString();
    }
    private static string Line(string text,string part)=>text.Split('\n').Single(x=>x.Contains(part,StringComparison.Ordinal)).TrimEnd('\r');
    private static string Receipt(EmpireCompleteHumanView v)=>EditableQueueToolHandler.FormatLiveCityQueueTimeline(v.Settlements[0],v);
    private static void Timer(EmpireWideConstructionDto p,int n)=>
        p.RawProductionTimer=p.NumberOfRemainingProductionTurns=p.RemainingTurns=n;

    public static int Run(bool patched=true)
    {
        int checks=0;
        void Check(bool pass,string name)
        {
            if(!pass)throw new InvalidOperationException("SharedTail277 "+name);
            checks++;
        }
        var v=Sample();
        var home=v.Settlements[0];
        var row=Tail(v);
        var linked=Parent(v);
        var timing=Timing(v);
        Check(timing.IsShared && timing.IsQueuedBehindHead && timing.ActiveCities==1 &&
            !timing.UsesPool && !timing.ProjectTimer && !timing.ProjectRate,"funding");
        Check(timing.Rate==387.4m && timing.Turns==8 && timing.Duration=="8" &&
            timing.Progress=="42.6/2800" && timing.UiTurns==null,"city-only");
        Check(ConstructionQueueTiming.DisplayedTurns(row)==5 && row.TurnsRemainingEstimate==5 &&
            linked.RawProductionTimer==14 && linked.ProductionGainPerTurnExact==206.8m,"distinct");
        Check(timing.PooledTag()==(patched?Rate:" own-rate") && timing.PooledTag(true)==timing.PooledTag() &&
            timing.SharedStatus(Legacy)==(patched?Short:Legacy) && timing.Observation==(patched?Mark:""),"wording");
        Check(timing.SharedStatus("")=="","lost link");
        Check(Short.Length+Rate.Length+Mark.Length+3<=Legacy.Length+" own-rate".Length,"three-digit budget");

        var opening=Line(Opening(v,home),"42.6/2800");
        string label=patched?Rate:" own-rate";
        Check(opening.Contains("**`8`t**"+label+" (Cumul ~`9`t)") &&
            opening.EndsWith("[Empire-wide progress. Count once per project. "+Local+"]",StringComparison.Ordinal),
            "opening amounts or Cumul");
        string receipt=Line(Receipt(v),"42.6/2800");
        string panel=Line(EnginePanelInspector.RenderCitiesPanelForPolicy(v,"746","queue"),"42.6/2800");
        string map=Line(LiveMapDatabase.ExecuteMapCity(v,"746",null),"42.6/2800");
        string queued=Line(LiveMapDatabase.ExecuteMapCity(v,"746",Name,true),"42.6/2800");
        foreach(var text in new[]{opening,panel,receipt,map,queued})
        {
            Check(text.Split(Mark,StringSplitOptions.None).Length==(patched?2:1),"missing or repeated label");
            Check(!text.Contains("project 5t") && !text.Contains("local UI 14t") &&
                !text.Contains("ProjectReference") && !text.Contains("expectedQueue"),"confused scopes");
        }
        foreach(var text in new[]{opening,panel,receipt})
            Check(text.Contains(patched?Short:Legacy) && text.Contains(label),"same timing basis");
        foreach(var text in new[]{panel,receipt,queued})
            Check(text.Contains("shared project total 42.6/2800 Ind") &&
                text.Contains("local participation UI 0/? Ind") && text.Contains("remaining 5t")!=patched,
                "local and parent amount");
        Check(map.Contains("turns for this row"+label) && map.Contains(Local),"full city");
        Check(queued.Contains("at city rate `+387.4` Ind/t")==patched,"queued preview basis");
        Check(receipt.Contains("(Cumul ~`9`t)") && panel.Contains("Cumul `~9`t"),"ETA arithmetic");
        Check(ReferenceEquals(row,Tail(v)) && row.QueueIndex==1 && row.Presentation.ProductionInvestedExact==0m &&
            row.Presentation.ProductionCostExact==null && row.Presentation.RemainingProductionTurns==5 &&
            linked.RawProductionTimer==14 && home.CurrentProductionInvested==0,"render mutated the data");
        var other=v.Settlements[1];
        var active=ConstructionQueueTiming.For(other.ConstructionQueue[0],other,v);
        Check(active.Turns==14 && active.ProjectTimer && active.UiTurns==14 &&
            active.PooledTag()==" (native project timer)" && !active.Observation.Contains("local UI"),"other head");

        // Move only the displayed slot in an independent fixture, never post an order.
        var moved=Sample();
        var c=moved.Settlements[0];
        c.ConstructionQueue.Reverse();
        for(int i=0;i<2;i++)c.ConstructionQueue[i].QueueIndex=i;
        c.CurrentProductionInvested=42.6m;
        Timer(Parent(moved),5);
        Parent(moved).ProductionGainPerTurnExact=594.2m;
        Parent(moved).ProductionGainPerTurn=594.2f;
        foreach(var member in moved.Settlements)
        {
            var first=member.ConstructionQueue[0];
            first.Presentation.RemainingProductionTurns=5;first.TurnsRemainingEstimate=5;
            var now=ConstructionQueueTiming.For(first,member,moved);
            Check(now.ProjectTimer && now.ActiveCities==2 && now.Turns==5 && now.Rate==594.2m &&
                now.PooledTag()==" (native project timer)" && !now.Observation.Contains("local UI"),"promoted head");
        }
        Check(!Receipt(moved).Contains(Mark) && Timing(v).Observation==(patched?Mark:""),"no cross-view timer");

        // Change the UI by itself. No formula may infer it from a later pooled rate.
        var uiOnly=Sample();
        Tail(uiOnly).Presentation.RemainingProductionTurns=6;Tail(uiOnly).TurnsRemainingEstimate=6;
        Check(Timing(uiOnly).Turns==8 &&
            Timing(uiOnly).Observation==(patched?" | project 14t · local UI 6t":""),"UI independent");
        var parentOnly=Sample();Timer(Parent(parentOnly),16);
        Check(Timing(parentOnly).Turns==8 &&
            Timing(parentOnly).Observation==(patched?" | project 16t · local UI 5t":""),"project independent");
        var cityOnly=Sample();cityOnly.Settlements[0].Yields.Industry=400f;
        Check(Timing(cityOnly).Turns==7 && Timing(cityOnly).Observation==(patched?Mark:""),"city independent");
        var afterAffinity=Sample();
        afterAffinity.Settlements[0].LiveMeasures=new(){ProductionNetAfterAffinityBonusesExact=310m};
        Check(Timing(afterAffinity).Rate==310m && Timing(afterAffinity).Turns==9 &&
            Timing(afterAffinity).Observation==(patched?Mark:""),"net first");
        var plusOne=Sample();Tail(plusOne).Presentation.ConstructionQueueFrame=22;
        Check(Timing(plusOne).Observation==(patched?Mark:""),"supported F+1 stamp");

        void NoJoin(string name,Action<EmpireCompleteHumanView> change)
        {
            var x=Sample();change(x);var read=Timing(x);
            Check(!read.Observation.Contains(" · local UI ") && read.PooledTag()!=Rate &&
                read.SharedStatus(Legacy)!=Short,name);
        }
        NoJoin("version",x=>x.Meta.BridgeVersion="0.6.19");
        NoJoin("recorder",x=>x.Meta.WorldSeed=7);
        NoJoin("clock",x=>x.Meta.CapturedAtUtc=default);
        NoJoin("sequence",x=>x.Meta.SeatObservationSequence=0);
        NoJoin("load",x=>x.Meta.LoadId="");
        NoJoin("identity",x=>x.Meta.EmpireGuid=0);
        NoJoin("seat",x=>x.Meta.EmpireIndex=1);
        NoJoin("scope",x=>x.UnavailableSections.Add("D"));
        NoJoin("scale",x=>x.Economy.FixedPointScale=1);
        NoJoin("foreign",x=>Parent(x).EmpireIndex=1);
        NoJoin("only site",x=>Parent(x).VisibleSiteOnly=true);
        NoJoin("unknown participants",x=>Parent(x).ParticipantsObserved=false);
        NoJoin("missing participant",x=>Parent(x).ParticipatingSettlementGuids.RemoveAt(0));
        NoJoin("participant alias",x=>Parent(x).ParticipatingSettlementGuids.Add(746));
        NoJoin("missing other",x=>x.Settlements.RemoveAt(1));
        NoJoin("duplicate parent",x=>x.WondersAndProjects.EmpireWideConstructions.Add(Parent(x)));
        NoJoin("same tile",x=>x.WondersAndProjects.EmpireWideConstructions.Add(new(){
            EmpireIndex=0,TileIndex=923,IsAllocated=true,DefinitionName="Other",ParticipationDefinitionName="OtherPart"}));
        NoJoin("foreign city",x=>x.Settlements[1].SettlementGuid=8);
        NoJoin("membership mismatch",x=>x.Settlements[1].ConstructionQueue[0].InvestedProductionExact=0);
        NoJoin("category mismatch",x=>x.Settlements[1].ConstructionQueue[0].Category="District");
        NoJoin("count",x=>x.Settlements[0].ObservedConstructionQueueLength=1);
        NoJoin("row alias",x=>Tail(x).ConstructionId=401);
        NoJoin("row index",x=>Tail(x).QueueIndex=2);
        NoJoin("city disabled",x=>x.Settlements[0].IsAbleToProduce=false);
        NoJoin("no active head",x=>x.Settlements[1].IsAbleToProduce=false);
        NoJoin("captured",x=>x.Settlements[0].CityFlags="Captured");
        NoJoin("siege",x=>x.Settlements[0].CityFlags="Besieged");
        NoJoin("blocked",x=>Tail(x).FailureFlags="ConstructionInsideBattle");
        NoJoin("no city rate",x=>x.Settlements[0].Yields.Industry=0);
        NoJoin("UI absent",x=>Tail(x).Presentation=null!);
        NoJoin("UI future",x=>Tail(x).Presentation.ConstructionQueueFrame=23);
        NoJoin("UI unstamped",x=>Tail(x).Presentation.ConstructionQueueFrame=null);
        NoJoin("UI failure",x=>Tail(x).Presentation.FailureFlags="Unavailable");
        NoJoin("UI frozen",x=>Tail(x).Presentation.Frozen=true);
        NoJoin("UI mirror",x=>Tail(x).TurnsRemainingEstimate=6);
        NoJoin("UI missing",x=>Tail(x).Presentation.RemainingProductionTurns=null);
        NoJoin("UI zero",x=>{Tail(x).Presentation.RemainingProductionTurns=0;Tail(x).TurnsRemainingEstimate=0;});
        NoJoin("unknown rate",x=>Parent(x).ProductionGainPerTurnExact=null);
        NoJoin("project blocked",x=>Parent(x).FailureFlags="Unavailable");
        NoJoin("project frozen",x=>Parent(x).IsFrozen=true);
        NoJoin("project amount",x=>Parent(x).InvestedExact=0);
        NoJoin("raw timer",x=>Parent(x).RawProductionTimer=null);
        NoJoin("wrong timer",x=>Parent(x).NumberOfRemainingProductionTurns=3);
        NoJoin("sentinel",x=>Timer(Parent(x),int.MaxValue));
        NoJoin("no finite project",x=>Timer(Parent(x),0));
        NoJoin("noisy pair",x=>Timer(Parent(x),5));
        NoJoin("same as estimate",x=>Timer(Parent(x),8));
        NoJoin("city same as UI",x=>{Tail(x).Presentation.RemainingProductionTurns=8;Tail(x).TurnsRemainingEstimate=8;});
        NoJoin("timer budget",x=>Timer(Parent(x),1000));
        NoJoin("UI budget",x=>{Tail(x).Presentation.RemainingProductionTurns=1000;Tail(x).TurnsRemainingEstimate=1000;});
        var isolated=Sample();
        isolated.WondersAndProjects.EmpireWideConstructions.Add(new(){DefinitionName="Hidden",EmpireIndex=2,
            TileIndex=923,Status="InConstruction",ParticipationDefinitionName=Name,RawProductionTimer=777});
        Check(Receipt(isolated)==Receipt(v),"foreign row affected text");
        var duplicate=Sample();
        duplicate.Settlements.Add(duplicate.Settlements[0]);
        Check(!Timing(duplicate).Observation.Contains(" · local UI "),"ambiguous city");
        return checks;
    }
}
