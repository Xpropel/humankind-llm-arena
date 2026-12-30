using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SigningChecks(Action<bool,string> check)
    {
        const string id="00112233445566778899aabbccddeeff";
        const string other="11112233445566778899aabbccddeeff";
        const string label="[Earlier agreement result T5 E2 F918] SignAgreement with E3 confirmed. Military level Skirmish -> NonAggression. "+
            "Historical only. Check the current agreement before acting.";
        J Item(object obj)=>JsonSerializer.SerializeToElement(obj);
        var tool=Item(new{EmpireIndex=2,Turn=5,ProviderCallSequence=326,ReceiptId=id});
        J At(int seat=2,int turn=6,int seq=328,string[]? ids=null)=>
            Item(new{EmpireIndex=seat,Turn=turn,CallSequence=seq,PreviousAgreementReceiptIds=ids??[id]});
        bool Good(J v,string text=label)=>VerifySignedLevel(tool,v,label,text)=="Match";
        check(Good(At()),"30.receive");
        check(Good(At(turn:5),"view\n"+label+"\n"),"30.same-turn");
        check(!Good(At(seat:3)),"30.peer");
        check(!Good(At(turn:4)) && !Good(At(turn:7)),"30.expires");
        check(!Good(At(seq:326)) && !Good(At(seq:230)),"30.sequence");
        check(!Good(At(ids:[other])) && !Good(At(ids:[id,id])) && !Good(At(ids:[])),"30.bound-id");
        check(!Good(At(),label.Replace("918","915")) && !Good(At(),label+"!"),"30.frame");
        check(!Good(At(),label+"\n"+label) && !Good(At(),label+"\nother") && !Good(At(),id+"\n"+label),"30.unique");
        check(VerifySignedLevel(tool,At(ids:[]),label,"NonAggression")=="NotReported","30.level-only");
        string earlier=label.Replace("918","912");
        check(Good(At(ids:[other,id]),earlier+"\n"+label) && !Good(At(ids:[id,other]),earlier+"\n"+label),"30.ordered");
        check(Good(At(),label+"\n\n[Earlier battle result T5 E2 F919] battle"),"30.both-kinds");
        var offer=new{Status="Proposed",InitiatorEmpireIndex=3,SignerEmpireIndex=2,TurnProposed=5,Category="Military"};
        string hash=TermReview(Item(offer),true,2,3);
        string Active(string level)=>$"'{level}, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'";
        J Params(string review)=>Item(new{otherEmpireIndex="3",action="SignAgreement",review});
        J View(bool before,string level,bool shown=true,bool present=false,string? active=null,bool blocked=false,bool replay=false)=>
            Item(new{Meta=new{EmpireIndex=2},Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=3,
                IsFullyKnown=shown,OtherIsAlive=true,ActiveAgreements=active??Active(level),DiplomaticState="Peace",
                PendingAgreementProposition=before||present?offer:null,
                Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=3,EffectiveState="Peace",Agreement=before||replay?offer:null},
                CurrentLevels=new{Military=level,Economical="ForbidNewTrade",Cultural="ClosedBorder",Information="ShareCapitalPosition"},
                NextLevels=new{Military="NonAggression"},AvailableActions=new[]{new{Action="SignAgreement",IsAvailable=true,
                    CanAfford=!blocked,FailureFlags="None",DestinationState="Peace",DestinationAgreements=Active("NonAggression")}}}}}});
        var left=View(true,"Skirmish");var right=View(false,"NonAggression");
        string? Line(J a,J b,string? key=null)=>SignedLevelText(a,b,Params(key??hash),5,2,3,918);
        check(Line(left,right)==label,"30.before-after");
        check(Line(left,right,"wrong")==null,"30.foreign-offer");
        check(Line(View(true,"Skirmish",shown:false),right)==null,"30.not-known");
        check(Line(View(true,"Skirmish",blocked:true),right)==null,"30.not-payable");
        check(Line(left,View(false,"NonAggression",present:true))==null,"30.still-pending");
        check(Line(left,View(false,"NonAggression",replay:true))==null,"30.still-offered");
        check(Line(left,View(false,"Skirmish"))==null && Line(left,View(false,"OpenBorder"))==null,"30.changed-level");
        check(Line(left,View(false,"NonAggression",active:Active("Skirmish")))==null,"30.wrong-set");
        check(Line(View(true,"Skirmish",active:"Skirmish"),right)==null,"30.only-one-level");
    }
}
