using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using GiftStep=HumankindArena.Orchestrator.PreparationOrder.GiftStep;
using PreparedGifts=HumankindArena.Orchestrator.PreparationOrder.PreparedGifts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHandoffGifts19Tests(Action<string,Action> run)
    {
        static PreparationOrder Step(string action,int seat=0,int peer=2,string? amount=null,string currency="Money")
        {
            var row=new PreparationOrder {Seat=seat,Tool="diplomacy",Args=new() {
                {"action",action},{"empireId",peer.ToString(CultureInfo.InvariantCulture)}}};
            if (amount!=null){row.Args["currency"]=currency;row.Args["amount"]=amount;}
            return row;
        }
        static void Reject(Action a)
        {
            try {a();}catch (InvalidDataException){return;}
            throw new Exception("Unsafe scenario action accepted.");
        }
        run("Audit19 Gift plans require a held turn, explicit edits, matched parties and an intentional resolution",()=>
        {
            static void Test(params PreparationOrder[] steps)=>
                new ScenarioPlan {SourceTitle="Sample",SourceTurn=50,TargetTurn=50,SeatCount=4,AtHandoff=steps.ToList()}.Validate();
            var open=Step("OpenGift");var edit=Step("SetGiftAmount",amount:"1.25");
            var submit=Step("ProposeGift");var cancel=Step("CancelGift");
            var decline=Step("RefuseGift",2,0);var accept=Step("AcceptGift",2,0);
            Test(open,edit,submit,decline);
            Test(open,edit,Step("SetGiftAmount",amount:"2",currency:"Influence"),submit,accept);
            Test(open,edit,submit);
            Test(open,cancel);
            Test(open,edit,cancel);
            open.Turn=50;
            Assert(!open.IsValid(4) && open.IsValid(4,50),"Gift permitted before handoff.");
            Reject(()=>Test(open));Reject(()=>Test(accept));Reject(()=>Test(decline));Reject(()=>Test(cancel));
            Reject(()=>Test(edit,submit));Reject(()=>Test(open,submit));Reject(()=>Test(open,edit,cancel,accept));
            Reject(()=>Test(open,edit,submit,decline,accept));Reject(()=>Test(open,edit,submit,Step("AcceptGift",0,2)));
            Reject(()=>Test(open,edit,submit,Step("AcceptGift",1,0)));Reject(()=>Test(open,edit,Step("ProposeGift",1,2)));
            Reject(()=>Test(open,Step("SetGiftAmount",amount:"1",currency:"Population"),submit));
            Reject(()=>Test(open,Step("SetGiftEntity"),submit));
            foreach (var n in new[]{"0","-2","1e3","1.2.3","NaN","0.000000000000000000000000000000001","1,000"})
                Reject(()=>Test(open,Step("SetGiftAmount",amount:n),submit));
            edit.Args["review"]="injected";Reject(()=>Test(open,edit,submit));
            edit.Args.Remove("review");edit.Args["giftEntityId"]="22";Reject(()=>Test(open,edit,submit));
        });

        run("Audit19 Published gifts use one bilateral relation and a different seal for each seat",()=>{
            Assert(GiftBinding.PublishedSlot(2,0,0,0,0,2,"Proposed",49,50) &&
                GiftBinding.PublishedSlot(0,2,0,0,0,2,"Proposed",49,50) &&
                !GiftBinding.PublishedSlot(2,0,0,1,0,2,"Proposed",49,50) &&
                !GiftBinding.PublishedSlot(2,1,0,0,0,2,"Proposed",49,50) &&
                !GiftBinding.PublishedSlot(1,0,0,0,0,2,"Proposed",49,50) &&
                !GiftBinding.PublishedSlot(0,2,0,0,0,2,"None",49,50) &&
                !GiftBinding.PublishedSlot(0,2,0,0,0,2,"Proposed",51,50) &&
                !GiftBinding.PublishedSlot(0,2,-1,-1,0,2,"Proposed",49,50),
                "Unallocated, wrong, future, private or unrelated proposition accepted.");
            var path=V065Code("src/HumankindLLMBridge/Extractors/GiftCandidates.cs");
            var slot=V065Source("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            var dispatch=V065Code("src/HumankindLLMBridge/Orders/BilateralOrders.cs");
            Assert(path.Contains("new HMACSHA256(GiftNonce)") && path.Contains("GiftSeal(scope,viewer,gift,true,ids)") &&
                slot.Contains("ProposedGiftPoolIndex") && path.Contains("SubmittedGiftSlot?.GetValue(relation)") &&
                dispatch.Contains("ReadPostedGift(relation,me,peer,turn,scope") && dispatch.Contains("GiftBinding.Receipt(me,peer,offer)") &&
                !dispatch.Contains("AISnapshots.Gifts") && !path.Contains("GiftPropositionIndex="),
                "Unrelated global slots or stale records can influence the selected reply.");
            var v=BuildBaseEra1View();
            v.Meta.BridgeVersion="0.6.19";v.Meta.EmpireIndex=0;v.Meta.Turn=50;v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=1},new(){EmpireIndex=2},new(){EmpireIndex=3}];
            v.Diplomacy.MajorRelations=Enumerable.Range(1,3).Select(i=>new MajorDiplomaticRelationDto{
                OtherEmpireIndex=i,OtherIsAlive=true,DiplomaticState="Peace",
                AvailableActions=[new(){Action="RefuseGift",CanAfford=true,IsAvailable=true,FailureFlags="None"}]}).ToList();
            v.Diplomacy.PendingGifts=Enumerable.Range(1,3).Select(i=>new GiftPropositionDto{
                InitiatorEmpireIndex=i,OtherEmpireIndex=0,IsInitiator=false,ProposedAtTurn=50,Status="Proposed",
                MoneyCurrent=32768,MoneyExact=32768,InfluenceCurrent=0,InfluenceExact=0,Review=new string((char)('A'+i),64)
            }).ToList();
            var all=V065FollowupRenderFacts.BuildPendingGiftPromptLines(v.Diplomacy,v);
            var gift=v.Diplomacy.PendingGifts[0];
            string Code()=>GiftBinding.Receipt(0,1,gift);
            string sent=Code();
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy","1");
            Assert(sent.Length==64 && GiftBinding.Posted(v.Meta,gift) && all.Count==3 && all.All(line=>
                !line.Contains("Gift#") && !line.Contains(gift.Review)) && !panel.Contains(gift.Review) &&
                !panel.Contains(sent) && panel.Contains("Gift at T50") && !panel.Contains("Gift#"),
                "Global slot disclosed, a seat signature printed, or a third current gift dropped.");
            gift.MoneyExact=32768.001m;
            Assert(Code()!=sent,"Exact minor value lost to a float collision.");gift.MoneyExact=32768;
            gift.AvailableEntities.Add(new(){EntityGuid=990,IsIncluded=true});
            Assert(Code()!=sent,"Altered asset set preserved an answer.");
            gift.AvailableEntities.Add(new(){EntityGuid=990,IsIncluded=true});
            Assert(Code()=="" && !GiftBinding.Posted(v.Meta,gift),"Duplicate entity admitted.");gift.AvailableEntities.Clear();
            gift.Review=new string('A',64);
            Assert(Code()!=sent && GiftBinding.Receipt(1,0,gift)=="","A different seal or opposite player reused the response.");
            gift.GiftPropositionIndex=0;
            Assert(!GiftBinding.Posted(v.Meta,gift) && Code()=="" && BilateralOrderRules.Incoming(v,1)==null,
                "Global pool number crossed a modern view.");
            gift.GiftPropositionIndex=null;gift.Review=null;
            Assert(Code()=="" && !GiftBinding.Posted(v.Meta,gift),"Unsigned response admitted.");
            gift.IsInitiator=true;gift.InitiatorEmpireIndex=0;gift.OtherEmpireIndex=1;gift.Review=new string('B',64);
            Assert(GiftBinding.Posted(v.Meta,gift),"Valid sender-side record missing.");
            gift.MoneyMaxExact=1;
            Assert(!GiftBinding.Posted(v.Meta,gift),"A submitted gift retained an editable limit.");
        });

        run("Audit19 Gift receipts bind one new editor, both views, exact amount and private recipient review",()=>
        {
            var game=new GameOverviewDto {GameId="game",LoadId="load",Turn=50};
            var steps=new[]{Step("OpenGift"),Step("SetGiftAmount",amount:"1.25"),Step("ProposeGift"),Step("AcceptGift",2,0)};
            EmpireCompleteHumanView Player(int me,int peer)
            {
                var v=BuildBaseEra1View();
                v.Meta.EmpireIndex=me;v.Meta.IsAlive=true;v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=50;
                v.Meta.GameId=game.GameId;v.Meta.LoadId=game.LoadId;v.Meta.SandboxFrame=19;
                v.Meta.NumberOfMajorEmpires=4;v.Meta.KnownFameStandings=[new(){EmpireIndex=peer,IsAlive=true}];
                v.Economy.FixedPointScale=1000;v.Economy.MoneyStockExact=100;v.Economy.InfluenceStockExact=40;
                v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=peer,OtherIsAlive=true,IsFullyKnown=true,
                    DiplomaticState="Peace",AvailableActions=new[]{"StartToFillGiftProposition","ProposeGift","AcceptGift","RefuseGift"}
                        .Select(name=>new DiplomaticActionOptionDto{Action=name,FailureFlags="None",CanAfford=true,IsAvailable=true}).ToList()}];
                return v;
            }
            GameActionCommandDto Translate(PreparationOrder order,EmpireCompleteHumanView v)
            {
                var (err,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("operator",order.Tool,new(order.Args),v);
                return cmd ?? throw new Exception(err);
            }
            var a=Player(0,2);var b=Player(2,0);
            var x=a.Diplomacy.MajorRelations[0];var y=b.Diplomacy.MajorRelations[0];
            var ledger=new PreparedGifts(game,steps,4);
            GiftStep open=new(0,2,"open"),edit=new(0,2,"amount","Money",1.25m),send=new(0,2,"propose"),accept=new(0,2,"accept");
            var ok=new GameActionResultDto {Succeeded=true,OrderType="OrderDiplomaticAction",OutcomeKind=OrderOutcomeKind.Applied};
            var cmd=Translate(steps[0],a);
            var check=ledger.Review(open,a,b,"operator",cmd);
            x.GiftDraft=new(){Sender=0,Recipient=2,Review="a",Money=0,Influence=0,Entities=[]};
            Reject(()=>ledger.Confirm(check,a,b,cmd,ok));
            a.Meta.SandboxFrame++;ledger.Confirm(check,a,b,cmd,ok);
            cmd=Translate(steps[1],a);
            var loaded=new PreparedGifts(game,steps,4);
            Reject(()=>loaded.Review(edit,a,b,"operator",cmd));
            Reject(()=>ledger.Review(edit,b,a,"operator",cmd));
            b.Meta.LoadId="reloaded";Reject(()=>ledger.Review(edit,a,b,"operator",cmd));b.Meta.LoadId="load";
            x.GiftDraft.Entities.Add(7);Reject(()=>ledger.Review(edit,a,b,"operator",cmd));x.GiftDraft.Entities.Clear();
            cmd.Parameters["review"]="wrong";Reject(()=>ledger.Review(edit,a,b,"operator",cmd));cmd.Parameters["review"]="a";
            check=ledger.Review(edit,a,b,"operator",cmd);a.Meta.SandboxFrame++;ok.OrderType="OrderUpdateGiftFimsInfo";
            x.GiftDraft.Money=1.25m;Reject(()=>ledger.Confirm(check,a,b,cmd,ok));
            x.GiftDraft.Review="b";ledger.Confirm(check,a,b,cmd,ok);
            cmd=Translate(steps[2],a);check=ledger.Review(send,a,b,"operator",cmd);
            a.Meta.SandboxFrame++;ok.OrderType="OrderDiplomaticAction";x.GiftDraft=null;
            GiftPropositionDto Posted(bool mine)=>new(){IsInitiator=mine,InitiatorEmpireIndex=0,OtherEmpireIndex=2,
                Review=new string(mine?'A':'B',64),ProposedAtTurn=50,Status="Proposed",MoneyCurrent=1.25f,MoneyExact=1.25m,
                InfluenceCurrent=0,InfluenceExact=0,AvailableEntities=[]};
            a.Diplomacy.PendingGifts=[Posted(true)];
            Reject(()=>ledger.Confirm(check,a,b,cmd,ok));
            var inbox=Posted(false);b.Diplomacy.PendingGifts=[inbox];
            ledger.Confirm(check,a,b,cmd,ok);
            cmd=Translate(steps[3],b);
            Reject(()=>loaded.Review(accept,b,a,"operator",cmd));
            inbox.GiftPropositionIndex=1;Reject(()=>ledger.Review(accept,b,a,"operator",cmd));inbox.GiftPropositionIndex=null;
            inbox.Review=new string('C',64);Reject(()=>ledger.Review(accept,b,a,"operator",cmd));inbox.Review=new string('B',64);
            inbox.MoneyExact=2;Reject(()=>ledger.Review(accept,b,a,"operator",cmd));inbox.MoneyExact=1.25m;
            inbox.AvailableEntities.Add(new(){EntityGuid=7,IsIncluded=true});
            Reject(()=>ledger.Review(accept,b,a,"operator",cmd));inbox.AvailableEntities.Clear();
            inbox.MoneyMaxExact=100;Reject(()=>ledger.Review(accept,b,a,"operator",cmd));inbox.MoneyMaxExact=null;
            y.GiftDraft=new(){Sender=2,Recipient=0,Review="foreign",Money=0,Influence=0,Entities=[]};
            Reject(()=>ledger.Review(accept,b,a,"operator",cmd));y.GiftDraft=null;
            check=ledger.Review(accept,b,a,"operator",cmd);
            a.Diplomacy.PendingGifts.Clear();b.Diplomacy.PendingGifts.Clear();
            b.Meta.SandboxFrame++;b.Economy.MoneyStockExact+=1.25m;
            Reject(()=>ledger.Confirm(check,b,a,cmd,ok));
            a.Economy.MoneyStockExact-=1.25m;ledger.Confirm(check,b,a,cmd,ok);
            Reject(()=>ledger.Confirm(check,b,a,cmd,ok));
        });
    }
}
