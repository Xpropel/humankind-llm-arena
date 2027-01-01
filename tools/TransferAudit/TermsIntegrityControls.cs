using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void TermsIntegrityControls(Action<bool,string> check)
    {
        ZeroReparationControls(check);
        static J Direct(string stage,int source,int signer,int turn=147,string kind="Military")=>
            JsonSerializer.SerializeToElement(new{Category=kind,Status=stage,Initiator=source,Signer=signer,Turn=turn});
        static J Shown(string stage,int source,int signer,int turn=147,string kind="Military",decimal price=30)=>
            JsonSerializer.SerializeToElement(new{Category=kind,TreatyType=kind,Status=stage,PropositionStatus=stage,
                InitiatorEmpireIndex=source,SignerEmpireIndex=signer,TurnProposed=turn,Bribe=(float)price,BribeExact=price});
        const int actor=3,peer=2,t=149;
        int checks=0,cross=0,returned=0,incoming=0;
        foreach(var stage in new[]{"Proposed","Countered"})
        foreach(var from in new[]{-1,0,1,2,3,4})
        foreach(var sign in new[]{-1,0,1,2,3,4}){
            var shown=Shown(stage,from,sign);
            bool direct=ActiveTerms(Direct(stage,from,sign),shown,actor,peer,t);
            bool before=from==actor&&sign==peer || from==peer&&sign==actor;
            bool counter=stage=="Countered" && from==sign && (sign==actor||sign==peer);
            bool receiver=sign==actor && (from==peer || stage=="Countered"&&from==actor);
            Require(direct==(before||counter),"invalid counter party binding");
            Require((TermReview(shown,true,actor,peer).Length==64)==receiver,"invalid incoming agreement");
            Require((TermReview(shown,false,actor,peer).Length==64)==receiver,"invalid incoming treaty");
            checks++;if(before)cross++;if(counter)returned++;if(receiver)incoming++;
        }
        check(checks==72 && cross==4 && returned==2 && incoming==3,"Countered.participants");
        var row=Direct("Countered",peer,peer);
        var terms=Shown("Countered",peer,peer);
        check(ActiveTerms(row,terms,actor,peer,t),"Countered.return-to-proposer");
        check(!ActiveTerms(row,terms,actor,actor,t),"Countered.same-empire");
        check(!ActiveTerms(row,terms,actor,0,t),"Countered.third-party");
        check(!ActiveTerms(row,terms,actor,peer,146),"Countered.future");
        check(!ActiveTerms(row,Shown("Countered",peer,peer,146),actor,peer,t),"Countered.changed-date");
        check(!ActiveTerms(row,Shown("Proposed",peer,peer),actor,peer,t),"Countered.changed-state");
        check(!ActiveTerms(row,Shown("Countered",peer,peer,147,"Cultural"),actor,peer,t),"Countered.changed-category");
        check(!ActiveTerms(row,Shown("Countered",actor,peer),actor,peer,t),"Countered.changed-from");
        check(!ActiveTerms(row,Shown("Countered",peer,actor),actor,peer,t),"Countered.changed-target");
        check(!ActiveTerms(Direct("Countered",peer,peer,-1),Shown("Countered",peer,peer,-1),actor,peer,t),
            "Countered.unknown-turn");
        var binding=TermReview(terms,true,peer,actor);
        check(binding.Length==64 && TermReview(terms,true,actor,peer)=="","Countered.signature-direction");
        check(TermReview(Shown("Countered",peer,peer,price:31),true,peer,actor)!=binding,"Countered.changed-price");
        check(TermReview(terms,true,peer,peer)=="","Countered.self");
        check(TermReview(terms,true,peer,-1)=="","Countered.invalid-receiver");
        check(TermReview(Shown("Countered",peer,peer,kind:"None"),true,peer,actor)=="","Countered.unknown");
        check(TermReview(Shown("Proposed",peer,peer),true,peer,actor)=="","Countered.proposed-not-returned");
    }
}
