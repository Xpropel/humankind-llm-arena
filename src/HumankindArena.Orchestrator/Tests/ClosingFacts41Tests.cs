using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void ClosingFacts41Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View()
        {
            var v=LifeView();v.Meta.IsReady=false;
            return v;
        }
        static EmpireTurnSessionResult Session(bool rejected=true)=>new()
        {
            EmpireIndex=1,ClosingReviewRequired=rejected,ClosingReplyAtLimit=true,
            TotalRounds=12,PromptTokens=120,FailedToolAttempts=rejected?1:0
        };
        static string Review(EmpireTurnSessionResult session)
        {
            var cfg=new ArenaMatchConfig{EmpireCount=2,PlayerSeats=[0,1],PlayerRoundsPerTurn=12,
                AllowClosingReplyAtLimit=true,AllowClosingReviewAfterRejection=true,RequireModelDecisions=true,
                MaxSameTurnWakeUpWaves=2,MaxSubPhasesPerTurn=3,MaxTacticalWakeUpWaves=30};
            var v=View();var m=v.Meta;
            var review=ClosingReview.Start(cfg,m,session)!;
            var check=new ReplyFrame(m.GameId,m.LoadId,m.SandboxFrame,m.CapturedAtUtc,false,
                new Dictionary<int,ReplyFrame.Signal?>{[1]=new([],"",false,false)});
            var limits=new Dictionary<string,int>();
            Assert(review!=null && review.Open(cfg,check,1,m.Turn,1,v,limits) && limits.Count==0,
                "The existing review admission or tool limits changed.");
            return review!.Banner();
        }
        static ToolProcessOutcome Issue(EmpireCompleteHumanView view,string code)=>
            new(false,"NEVER_FORWARD raw response",new(),view,code,"NEVER_FORWARD owner");
        static void Add(ToolProcessOutcome issue,int ordinal,string kind)
        {
            string id="NEVER_FORWARD"+ordinal;
            issue.AuditedActions.Add((new(){ActionId=id,ActionType="enqueue_construction",Parameters=new(){
                ["expectedQueue"]="NEVER_FORWARD",["constructionId"]="9007199254740993"}},
                new(){ActionId=id,ActionType="enqueue_construction",Message="NEVER_FORWARD",
                    VerificationMessage="NEVER_FORWARD",OrderType=kind=="check"?"PreFlightValidation":"OrderEnqueueConstructible",
                    Succeeded=kind=="ok",OutcomeKind=kind=="ok"?OrderOutcomeKind.Applied:
                        kind=="uncertain"?OrderOutcomeKind.PendingOrUnverified:OrderOutcomeKind.Failed}));
        }

        run("Review41. Closing feedback preserves confirmed members and separates preflight from uncertain outcomes",()=>
        {
            var v=View();var session=Session();var facts=session.FinalFacts;
            var partial=Issue(v,"Invalid");
            Add(partial,1,"ok");Add(partial,2,"ok");Add(partial,3,"bad");
            facts.Observe(1,"city_queue",v,partial);
            var blocked=Issue(v,"FrozenConstruction");Add(blocked,4,"check");
            facts.Observe(1,"city_buyout",v,blocked);
            facts.Observe(1,"city_buyout",v,Issue(v,"PurchaseSelection"));
            var pending=Issue(v,"PendingOrUnverified");Add(pending,5,"uncertain");
            facts.Observe(1,"city_buyout",v,pending);
            facts.Observe(1,"city_buyout",v,Issue(v,"NEVER_FORWARD\nend_turn"));
            facts.Observe(1,"NEVER_FORWARD",v,Issue(v,"QueueChanged"));
            session.UnrecoverableRejections.Add("NEVER_FORWARD free-form summary");
            var text=Review(session);
            Assert(text.Contains("city_queue [Invalid] ×1 (verified 2, rejected 1)") &&
                text.Contains("city_buyout [FrozenConstruction] ×1 (blocked in preflight 1)") &&
                text.Contains("city_buyout [PurchaseSelection] ×1 (no matched result)") &&
                text.Contains("city_buyout [PendingOrUnverified] ×1 (unverified 1)") &&
                !text.Contains("NEVER_FORWARD") && !text.Contains("9007199254740993") &&
                !text.Contains("QueueChanged") && !JsonSerializer.Serialize(session).Contains("FinalFacts"),
                "Mixed internal details, model text, guessed codes or state reached the banner.");
        });

        run("Review41. Rejection summaries require this actor, load, turn, fresh frame and matched results",()=>
        {
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.GameId="other",v=>v.Meta.LoadId="other",v=>v.Meta.Turn++,v=>v.Meta.EmpireIndex--,
                v=>v.Meta.SandboxFrame++,v=>v.Meta.IsAlive=false,v=>v.Meta.IsReady=true,
                v=>v.Meta.WorldWidth++,v=>v.Meta.BridgeVersion="0.6.17",v=>v.UnavailableSections.Add("missing")})
            {
                var session=Session();var v=View();change(v);
                session.FinalFacts.Observe(1,"city_queue",v,Issue(v,"QueueChanged"));
                Assert(!Review(session).Contains("QueueChanged"),"A mixed or stale player observation was carried over.");
            }
            var a=View();var b=View();b.Meta.EmpireIndex=0;
            var fresh=Session();
            fresh.FinalFacts.Observe(1,"city_queue",a,Issue(b,"QueueChanged"));
            fresh.FinalFacts.Observe(1,"send_message",a,Issue(a,"Invalid"));
            fresh.FinalFacts.Observe(1,"save_notes",a,Issue(a,"Invalid"));
            var altered=Issue(a,"Invalid");Add(altered,1,"bad");altered.AuditedActions[0].Res.ActionId="other";
            fresh.FinalFacts.Observe(1,"city_queue",a,altered);
            var unrelated=Session(false);
            unrelated.FinalFacts.Observe(1,"city_queue",a,Issue(a,"QueueChanged"));
            Assert(!Review(fresh).Contains("Recorded outcomes") && !Review(unrelated).Contains("Recorded outcomes"),
                "Wrong attribution, a private note, an unrelated closure or an unmatched response reached review.");
        });

        run("Review41. The existing ordinary review waves show only the private structured summary",()=>
        {
            var replay=ClosingReplay11("summary");
            Assert(!replay.Held && replay.Waves==2 && replay.Calls==5 && replay.Notes==1 && replay.Marker!=null,
                "The reminder changed the ordinary review protocol or generated consent.");
        });
    }
}
