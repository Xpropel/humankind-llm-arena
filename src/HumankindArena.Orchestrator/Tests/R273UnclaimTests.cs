using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Pure DTOs and public formatting paths. Compile in the isolated Orchestrator test assembly.
// Run(false,false) = original, (true,false) = quote only, (false,true) = panel only, (true,true) = both.
public static class R273UnclaimTests
{
    private const string Name="Extension_ArtificialWonder_Era3_ExampleStar";
    private const string Flag="NotEnoughWonderCulturalStock";
    private const string OldFlags="ArtificialWonderAlreadyClaimed, "+Flag;
    private const string Note="\nObserved T51 E1 F18 -> F21 | Claim threshold 5250 -> 3450 Influence. Influence stock unchanged. ClaimableNow=0 at F21.";
    private const string Op="unclaim_wonder";
    private sealed record Pair(EmpireCompleteHumanView Before,EmpireCompleteHumanView After,
        GameActionCommandDto Cmd,GameActionResultDto Ticket);
    private static ArtificialWonderDto Card(EmpireCompleteHumanView v)=>v.WondersAndProjects.ArtificialWonders[0];

    private static void Quote(EmpireCompleteHumanView v,decimal? amount)
    {
        v.WondersAndProjects.ClaimInfluenceExact=amount;
        v.WondersAndProjects.WonderClaimInfluenceThreshold=(float?)amount;
        Card(v).WonderInfluenceThreshold=(float?)amount;
    }
    private static void Stock(EmpireCompleteHumanView v,decimal? balance)
    {
        v.Economy.InfluenceStockRaw=(int?)(balance*1000m);
        v.Economy.InfluenceStockExact=balance;
        v.Economy.InfluenceStock=(float?)balance;
    }
    private static EmpireCompleteHumanView View(bool claimed)
    {
        var v=new EmpireCompleteHumanView
        {
            Meta=new()
            {
                Turn=51,SandboxFrame=claimed?18:21,SeatObservationSequence=claimed?33:34,IsAlive=true,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(claimed?1:2),BridgeVersion="0.6.20",
                GameId="synthetic-game",LoadId="synthetic-load",EmpireIndex=1,NumberOfMajorEmpires=4,
                WorldWidth=76,WorldHeight=42,EmpireGuid=74
            },
            Economy=new(){FixedPointScale=1000,MoneyStockRaw=1183838,MoneyStockExact=1183.838m,MoneyStock=(float)1183.838m},
            WondersAndProjects=new()
            {
                ClaimableWondersTotalCount=0,ClaimAnyWonderFailures=Flag,
                ArtificialWonders=[new()
                {
                    DefinitionName=Name,LocalizedName="Example",Status=claimed?"Claimed":"Unclaimed",
                    IsClaimedByViewer=claimed,ClaimerEmpireIndex=claimed?1:null,ClaimedByEmpireIndex=claimed?1:null,
                    CurrentEmpireIndex=claimed?1:null,IsBuilt=false,IsInConstruction=false,
                    CanUnclaimNow=claimed,UnclaimAvailabilityKnown=claimed,UnclaimFailureFlags=claimed?"None":"",
                    ClaimCheckKnown=true,CanClaimNow=false,ClaimFailureFlags=claimed?OldFlags:Flag
                }]
            }
        };
        Quote(v,claimed?5250m:3450m);
        Stock(v,1387.755m);
        return v;
    }
    private static Pair Fixture()
    {
        var a=View(true);var b=View(false);
        var (failure,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("offline","city_admin",
            new(){{"op",Op},{"item",Name}},a);
        if(failure!=null || cmd==null || cmd.ActionType!=Op || cmd.Parameters.Count!=1 ||
            cmd.Parameters["wonderName"]!=Name || SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,a)!=null)
            throw new InvalidOperationException("unclaim selection");
        return new(a,b,cmd,new()
        {
            ActionId=cmd.ActionId,ActionType=Op,OrderType="OrderUnclaimArtificialWonder",Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            OutcomeKind=OrderOutcomeKind.PendingOrUnverified
        });
    }
    private static (OrderOutcomeKind Outcome,string Feedback) Read(Pair s)=>
        SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,s.Cmd,s.Ticket,s.Before,s.After);

    public static int Run(bool quote=true,bool panel=true)
    {
        int n=0;
        void Check(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException("R273-unclaim/"+reason);
            n++;
        }
        var input=Fixture();
        var result=Read(input);
        string original=$"Released the claim on {Name}. The wonder is unclaimed. Net Influence change 0 ({1387.755m:G29} to {1387.755m:G29}).";
        Check(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==original+(quote?Note:""),"whole verification");
        Check(("SUCCESS: "+result.Feedback).Length==(quote?266:147),"bounded signed shape");
        Check(!result.Feedback.Contains("refund",StringComparison.OrdinalIgnoreCase) &&
            !result.Feedback.Contains("1800") && !result.Feedback.Contains("Money"),"no transaction inference");
        Check(input.Ticket.OutcomeKind==OrderOutcomeKind.PendingOrUnverified && input.Ticket.VerificationMessage==null,
            "formatting does not issue, authorize or amend the ticket");
        var used=new HashSet<string>{"claim_wonder","use_affinity"};
        input.Ticket.OutcomeKind=OrderOutcomeKind.Applied;
        Check(!SimulationOrderToolHandler.RecheckWonderClaim(used,1,input.Cmd,input.Ticket,input.Before,input.After) &&
            used.SetEquals(["claim_wonder","use_affinity"]),"insufficient stock keeps claim guard");
        Check(SimulationOrderToolHandler.TranslateToBridgeCommand("offline","city_admin",
            new(){{"op",Op},{"item",Name},{"cityId","1"}},input.Before).Error!=null,"no city override");
        Check(SimulationOrderToolHandler.TranslateToBridgeCommand("offline","city_admin",
            new(){{"op",Op},{"item",Name+" "}},input.Before).Error!=null,"no trimmed alias");
        var split=Fixture();
        Card(split.Before).ClaimFailureFlags=Flag+"|ArtificialWonderAlreadyClaimed";
        Check(Read(split).Feedback==result.Feedback,"flag order and separator");
        var sub=Fixture();
        Quote(sub.After,3450.001m);
        Check(Read(sub).Feedback.Contains("5250 -> 3450.001 Influence")==quote,"fixed precision");
        var unrelated=Fixture();
        unrelated.After.Economy.MoneyStockRaw=1183839;
        unrelated.After.Economy.MoneyStockExact=1183.839m;
        unrelated.After.Economy.MoneyStock=(float)1183.839m;
        Check(Read(unrelated).Feedback==result.Feedback,"unrelated money not reported or attributed");

        // These assert only the presence of evidence for the optional line.
        // The original release decision is not changed by suppressing a note.
        void Suppress(string reason,Action<Pair> edit,bool pending=false)
        {
            var s=Fixture();
            edit(s);
            var r=Read(s);
            Check(!r.Feedback.Contains("\nObserved ") && !r.Feedback.Contains("ClaimableNow=") &&
                !r.Feedback.Contains("Influence stock unchanged.") &&
                (!pending || r.Outcome==OrderOutcomeKind.PendingOrUnverified),reason);
        }
        Suppress("legacy",s=>s.Before.Meta.BridgeVersion=s.After.Meta.BridgeVersion="0.6.19");
        Suppress("mixed versions",s=>s.After.Meta.BridgeVersion="0.6.19");
        Suppress("game",s=>s.After.Meta.GameId="changed",true);
        Suppress("load",s=>s.After.Meta.LoadId="changed",true);
        Suppress("empire",s=>s.After.Meta.EmpireGuid++,false);
        Suppress("empire absent",s=>s.Before.Meta.EmpireGuid=s.After.Meta.EmpireGuid=0);
        Suppress("other seat",s=>s.After.Meta.EmpireIndex=2,true);
        Suppress("inactive seat",s=>s.After.Meta.IsAlive=false);
        Suppress("other turn",s=>s.After.Meta.Turn++,true);
        Suppress("stale frame",s=>s.After.Meta.SandboxFrame=18,true);
        Suppress("same observation",s=>s.After.Meta.SeatObservationSequence=33);
        Suppress("no observation",s=>s.Before.Meta.SeatObservationSequence=null);
        Suppress("non-increasing UTC",s=>s.After.Meta.CapturedAtUtc=s.Before.Meta.CapturedAtUtc);
        Suppress("missing source",s=>s.Before.UnavailableSections.Add("Domain11.Wonders"),true);
        Suppress("wrong ticket",s=>s.Ticket.OrderType="OrderClaimArtificialWonder",true);
        Suppress("different action",s=>s.Ticket.ActionId="other",true);
        Suppress("extra parameter",s=>s.Cmd.Parameters["cityId"]="1",true);
        Suppress("name changed",s=>s.Cmd.Parameters["wonderName"]="Other",true);
        Suppress("ticket post absent",s=>s.Ticket.PostOrderResponse=null!);
        Suppress("ticket failed",s=>s.Ticket.Succeeded=false);
        Suppress("ticket code",s=>s.Ticket.PostOrderResponseValue=2);
        Suppress("ticket flags",s=>s.Ticket.EngineFailureFlags=["Blocked"]);
        Suppress("failure",s=>s.Ticket.FailureCode="Busy");
        Suppress("timeout",s=>s.Ticket.IsTimeout=true,true);
        Suppress("card not known",s=>Card(s.After).ClaimCheckKnown=false);
        Suppress("hidden status",s=>Card(s.Before).ClaimFailureFlags="ArtificialWonderLockedByEra");
        Suppress("contradictory flags",s=>Card(s.After).ClaimFailureFlags="None");
        Suppress("missing denial",s=>Card(s.Before).ClaimFailureFlags=null!);
        Suppress("unknown claimable state",s=>Card(s.After).ClaimCheckKnown=false);
        Suppress("owner disagreement",s=>Card(s.Before).CurrentEmpireIndex=3);
        Suppress("unreleased owner",s=>Card(s.After).CurrentEmpireIndex=1);
        Suppress("wrong prior claim",s=>Card(s.Before).ClaimerEmpireIndex=2,true);
        Suppress("placement",s=>Card(s.Before).PlacementSettlementGuid=12);
        Suppress("started",s=>Card(s.After).IsInConstruction=true,true);
        Suppress("finished",s=>Card(s.After).IsBuilt=true,true);
        Suppress("no unclaim reading",s=>Card(s.Before).UnclaimAvailabilityKnown=false,true);
        Suppress("contradictory release button",s=>Card(s.After).CanUnclaimNow=true);
        Suppress("unclaim still known",s=>Card(s.After).UnclaimAvailabilityKnown=true);
        Suppress("confirmed count unavailable",s=>s.After.WondersAndProjects.ClaimableWondersTotalCount=-1);
        Suppress("another choice",s=>s.After.WondersAndProjects.ClaimableWondersTotalCount=1);
        Suppress("counter disagrees",s=>Card(s.After).CanClaimNow=true);
        Suppress("other claimable card",s=>s.After.WondersAndProjects.ArtificialWonders.Add(new(){
            DefinitionName="Other",ClaimCheckKnown=true,CanClaimNow=true,Status="Unclaimed"}));
        Suppress("duplicate identity",s=>s.After.WondersAndProjects.ArtificialWonders.Add(Card(s.After)),true);
        Suppress("case alias",s=>s.After.WondersAndProjects.ArtificialWonders.Add(new(){DefinitionName=Name.ToUpperInvariant()}));
        Suppress("matching project",s=>s.After.WondersAndProjects.EmpireWideConstructions.Add(new(){
            DefinitionName=Name,EmpireIndex=1,IsAllocated=true}),true);
        Suppress("missing exact threshold",s=>s.After.WondersAndProjects.ClaimInfluenceExact=null);
        Suppress("unusual raw fraction",s=>Quote(s.After,3450.0001m));
        Suppress("negative threshold",s=>Quote(s.After,-1m));
        Suppress("sentinel threshold",s=>Quote(s.Before,2147483.647m));
        Suppress("no price change",s=>Quote(s.After,5250m));
        Suppress("price and mirror disagree",s=>s.After.WondersAndProjects.WonderClaimInfluenceThreshold=0);
        Suppress("card and parent disagree",s=>Card(s.Before).WonderInfluenceThreshold=1);
        Suppress("stock could cover",s=>Quote(s.After,1387.755m));
        Suppress("other incoming income",s=>Stock(s.After,1387.756m));
        Suppress("other expenses",s=>Stock(s.After,1387.754m));
        Suppress("missing exact stock",s=>s.Before.Economy.InfluenceStockExact=null);
        Suppress("missing raw stock",s=>s.After.Economy.InfluenceStockRaw=null);
        Suppress("balance float mismatch",s=>s.After.Economy.InfluenceStock=0f);
        Suppress("raw stock discrepancy",s=>s.After.Economy.InfluenceStockRaw=1387754);
        Suppress("stock scale",s=>s.After.Economy.FixedPointScale=100);

        static string Panel(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"wonders",null);
        static string Rule(string text)=>text.Split('\n').Single(l=>l.StartsWith("- *Engine Rule*:",StringComparison.Ordinal));
        foreach(decimal? stock in new decimal?[]{500m,400m,null})
        {
            var v=View(false);
            Quote(v,400m);
            Stock(v,stock);
            string text=Panel(v),rule=Rule(text);
            Check(text.Contains("ClaimAny=LOCKED(`NotEnoughWonderCulturalStock`)") &&
                !text.Contains("Current stock covers this threshold"),"engine failure preserved");
            Check(rule.Contains("stock `< 400`")==!panel &&
                rule.Contains("Check the current claim flags for each wonder.")==panel,"contradictory or absent stock");
        }
        var noPrice=View(false);
        Quote(noPrice,null);
        Check(Rule(Panel(noPrice)).Contains("stock `< unknown`")==!panel,"missing threshold");
        var denial=View(false);
        denial.WondersAndProjects.ClaimAnyWonderFailures="";
        Card(denial).ClaimFailureFlags="OtherArtificialWonderInConstruction";
        string low=Rule(Panel(denial));
        Check(low.Contains(Flag)==!panel &&
            low.Contains("Current stock is below the shared claim threshold of 3450 Influence.")==panel,
            "arithmetic does not invent a failure flag");
        var rich=View(false);
        Stock(rich,3450m);
        rich.WondersAndProjects.ClaimAnyWonderFailures="";
        Card(rich).ClaimFailureFlags="None";
        Card(rich).CanClaimNow=true;
        rich.WondersAndProjects.ClaimableWondersTotalCount=1;
        Check(Rule(Panel(rich)).Contains("WonderClaimInfluenceThreshold") &&
            Panel(rich).Contains("ClaimableNow=1"),"available state survives");
        var realShape=Panel(input.After);
        Check(realShape.Contains("ClaimableNow=0") && realShape.Contains("shortfall=2062.245 Inf") &&
            realShape.Contains("Current stock below this threshold") && realShape.Contains(Flag),
            "shape with true shortage retains stock, shortfall and denial");
        Check(!Rule(realShape).Contains("1800"),"no constructed price difference");
        return n;
    }
}
