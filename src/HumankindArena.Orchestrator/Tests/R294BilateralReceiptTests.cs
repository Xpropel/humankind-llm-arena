using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBilateralReceipt294Tests(Action<string,Action> run,
        Func<EmpireCompleteHumanView> page,Func<SurrenderPropositionDto> forced)
    {
        static MajorDiplomaticRelationDto Peer(EmpireCompleteHumanView v,int index=2)=>
            v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==index);

        static void Later(EmpireCompleteHumanView v)
        {
            v.Meta.SandboxFrame++;
            v.Meta.SeatObservationSequence++;
            v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
        }

        static GameActionCommandDto Select(EmpireCompleteHumanView v,string tool,string key,string name)
        {
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("reviewed",tool,
                new(){{"empireId","2"},{key,name}},v);
            Assert(error==null && cmd!=null && cmd.Parameters.Count==3 && cmd.Parameters.ContainsKey("review") &&
                SurrenderDecision.Capture(v,1,v.Meta.Turn).Check(cmd,v)==null,
                "The synthetic decision must translate and pass its original review.");
            return cmd!;
        }

        static GameActionResultDto Ticket(GameActionCommandDto cmd)=>new()
        {
            ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderType="OrderDiplomaticAction",
            Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            OutcomeKind=OrderOutcomeKind.PendingOrUnverified
        };

        void Disposition(string mode,EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionCommandDto command,GameActionResultDto ticket,bool expected,string phrase)
        {
            switch(mode)
            {
                case "wrong-call":ticket.ActionId="different";break;
                case "wrong-type":ticket.ActionType="move_army";break;
                case "wrong-tick":ticket.PostOrderResponseValue=2;break;
                case "flags":ticket.EngineFailureFlags=["Invalid"];break;
                case "expired":b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                case "clock":b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                case "same-frame":b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                case "other-load":b.Meta.LoadId="different";break;
                case "other-seat":b.Meta.EmpireIndex=3;break;
                case "changed-owner":b.Meta.EmpireGuid++;break;
                case "partial-read":b.UnavailableSections.Add("Domain10.Diplomacy");break;
                case "timeout":ticket.Succeeded=false;ticket.IsTimeout=true;ticket.OrderResponse="Timeout";
                    ticket.PostOrderResponse=null;ticket.PostOrderResponseValue=null;break;
                case "rejected":ticket.Succeeded=false;ticket.OrderResponse=ticket.PostOrderResponse="Invalid";
                    ticket.PostOrderResponseValue=2;ticket.OutcomeKind=OrderOutcomeKind.Failed;break;
            }
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,command,ticket,a,b);
            var required=mode=="rejected"?OrderOutcomeKind.Failed:
                expected?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified;
            Assert(result.Outcome==required && result.Feedback.Contains(phrase,StringComparison.Ordinal)==expected &&
                !result.Feedback.Contains(command.Parameters["review"],StringComparison.Ordinal),
                "Unexpected disposition or disclosure for "+mode);
        }

        string[] shared=["wrong-call","wrong-type","wrong-tick","flags","expired","clock","same-frame",
            "other-load","other-seat","changed-owner","partial-read","timeout","rejected"];
        static void Credit(EmpireCompleteHumanView v,decimal amount)
        {
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=(int)(amount*1000);
            v.Economy.MoneyStockExact=amount;v.Economy.MoneyStock=(float)amount;
            v.Economy.InfluenceStockRaw=0;v.Economy.InfluenceStockExact=0;v.Economy.InfluenceStock=0;
        }

        EmpireCompleteHumanView Gift(bool pending)
        {
            var v=page();
            v.Diplomacy.SurrenderPropositions.Clear();
            foreach(var r in v.Diplomacy.MajorRelations)
            {
                r.DiplomaticState="Peace";r.IsAtWar=false;r.WarScoreStatus="None";
                r.WarStartingTurn=-1;r.WarInitiatorEmpireIndex=-1;
                r.Conflict.RelationState=r.Conflict.EffectiveState="Peace";
                r.Conflict.SurrenderSlotsRead=null;
                r.AvailableActions.Clear();
            }
            Credit(v,50);
            if(pending)
            {
                Peer(v).AvailableActions=[new(){Action="AcceptGift",IsAvailable=true,CanAfford=true,FailureFlags="None"},
                    new(){Action="RefuseGift",IsAvailable=true,CanAfford=true,FailureFlags="None"}];
                v.Diplomacy.PendingGifts=[new(){InitiatorEmpireIndex=2,OtherEmpireIndex=1,IsInitiator=false,
                    Status="Proposed",ProposedAtTurn=v.Meta.Turn,MoneyExact=15,MoneyCurrent=15,InfluenceExact=0,
                    InfluenceCurrent=0,Review=new string('C',64)}];
            }
            else Later(v);
            return v;
        }

        void Reply(bool accept,string mode)
        {
            var a=Gift(true);var b=Gift(false);
            if(accept)Credit(b,65);
            if(mode=="legacy")
            {
                foreach(var v in new[]{a,b})
                {
                    v.Meta.BridgeVersion="0.6.19";v.Meta.EmpireGuid=0;
                    v.Meta.SeatObservationSequence=null;v.Meta.CapturedAtUtc=default;
                }
            }
            var command=Select(a,"diplomacy","action",accept?"AcceptGift":"RefuseGift");
            var ticket=Ticket(command);var r=Peer(b);
            switch(mode)
            {
                case "legacy":ticket.PostOrderResponseValue=null;break;
                case "dead":r.OtherIsAlive=false;break;
                case "standing":b.Meta.KnownFameStandings.Single(x=>x.EmpireIndex==2).IsAlive=false;break;
                case "partial":r.IsFullyKnown=false;break;
                case "unknown":r.OtherIsAlive=null;break;
                case "no-contact":b.Meta.KnownFameStandings.RemoveAll(x=>x.EmpireIndex==2);break;
                case "effective":r.Conflict.EffectiveState="PartialyEliminated";break;
                case "PartialyEliminated":case "BothEliminated":case "Eliminated":r.DiplomaticState=mode;break;
                case "still-open":b.Diplomacy.PendingGifts.Add(a.Diplomacy.PendingGifts.Single());break;
                case "less":Credit(b,64.999m);break;
                case "other-war":Peer(b,3).OtherIsAlive=false;break;
                case "concurrent":Credit(b,80);break;
            }
            bool ok=mode is "complete" or "other-war" or "concurrent" or "legacy";
            Disposition(mode,a,b,command,ticket,ok,accept?"Accepted gift from E2.":"Declined the current gift from E2.");
        }

        foreach(bool accept in new[]{true,false})
        foreach(string kind in new[]{"complete","other-war","concurrent","legacy","dead","standing","partial","unknown",
            "no-contact","effective","PartialyEliminated","BothEliminated","Eliminated","still-open"}.Concat(shared))
            run("R294 receipt gift "+(accept?"accept ":"refuse ")+kind,()=>Reply(accept,kind));
        run("R294 receipt gift partial credit is insufficient",()=>Reply(true,"less"));
        run("R294 receipt outgoing cancel-only gift remains independent",()=>{
            var a=Gift(false);var b=Gift(false);Later(b);
            Peer(a).OtherIsAlive=Peer(b).OtherIsAlive=false;
            Peer(a).GiftDraft=new(){Sender=1,Recipient=2,CancelOnly=true,Review=new string('D',64),Entities=[]};
            var cmd=Select(a,"diplomacy","action","CancelGift");
            Disposition("cleanup",a,b,cmd,Ticket(cmd),true,"Private draft for E2 cancelled.");
        });

        EmpireCompleteHumanView Editors(bool later)
        {
            var v=page();
            Peer(v).Conflict.EffectiveState="War";
            if(later)
            {
                Later(v);
                v.Diplomacy.SurrenderPropositions.RemoveAll(p=>p.WinnerEmpireIndex==2);
            }
            var other=forced();
            other.ReceivesEdits=later;other.MustIncludeDemands=later?true:null;
            other.OverallDemandCost=0;
            v.Diplomacy.SurrenderPropositions.Add(other);
            return v;
        }

        void Cancel(string mode)
        {
            var a=Editors(false);var b=Editors(true);
            if(mode=="order")a.Diplomacy.SurrenderPropositions.Reverse();
            var cmd=Select(a,"surrender_terms","op","cancel");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,a)==null,
                "Cancel must pass live preflight for the voluntary editor.");
            var prior=a.Diplomacy.SurrenderPropositions.Single(x=>x.LoserEmpireIndex==2);
            var remaining=b.Diplomacy.SurrenderPropositions.Single(x=>x.LoserEmpireIndex==2);
            switch(mode)
            {
                case "replaced":remaining.OfferReference=new string('F',64);break;
                case "new-war":Peer(b).TurnWhenStateBegun=++Peer(b).WarStartingTurn;break;
                case "locked":remaining.ReceivesEdits=false;break;
                case "no-mandate":remaining.MustIncludeDemands=null;break;
                case "already-known":prior.MustIncludeDemands=false;break;
                case "clause":remaining.TerritoryTerms.Single().WarCostExact=7;break;
                case "incomplete":remaining.IncludedTermsComplete=false;break;
                case "reused":b.Diplomacy.SurrenderPropositions.Single(x=>x.WinnerEmpireIndex==3)
                    .OfferReference=remaining.OfferReference;break;
                case "reassigned":b.Diplomacy.SurrenderPropositions.Single(x=>x.WinnerEmpireIndex==3)
                    .OfferReference=a.Diplomacy.SurrenderPropositions.Single(x=>x.WinnerEmpireIndex==2).OfferReference;break;
                case "gone":b.Diplomacy.SurrenderPropositions.Remove(remaining);break;
                case "unreadable":Peer(b).Conflict.SurrenderSlotsRead=false;break;
                case "extra":b.Diplomacy.SurrenderPropositions.Add(forced());break;
                case "stale-review":cmd.Parameters["review"]=SurrenderSelection.Review(prior);break;
                case "unchanged":b=Editors(false);Later(b);break;
                case "other-peer":Peer(b,3).OtherIsAlive=false;
                    b.Diplomacy.SurrenderPropositions.RemoveAll(x=>x.WinnerEmpireIndex==3);break;
            }
            string initial=SurrenderSelection.Review(prior),final=SurrenderSelection.Review(remaining);
            Disposition(mode,a,b,cmd,Ticket(cmd),mode is "complete" or "order" or "other-peer",
                "The existing forced draft now receives edits.");
            Assert(initial==SurrenderSelection.Review(prior) && final==SurrenderSelection.Review(remaining),
                "An editor was changed by receipt verification.");
        }
        foreach(string mode in new[]{"complete","order","other-peer","replaced","new-war","locked","no-mandate",
            "already-known","clause","incomplete","reused","reassigned","gone","unreadable","extra","stale-review","unchanged"}.Concat(shared))
            run("R294 receipt dual editor "+mode,()=>Cancel(mode));
    }
}
