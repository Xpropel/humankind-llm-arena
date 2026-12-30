using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void NegotiationRef19Tests(Action<string,Action> run)
    {
        run("Private settlement terms bind only this player, load, turn, negotiating pair and current offer",()=>{
            string Key(string secret="first",int me=0,int turn=71,int w=0,int l=2,int slot=6)=>
                SurrenderBinding.OfferKey(secret,me,turn,w,l,slot);
            var k=Key();
            Assert(k?.Length==64 && k==Key() && new[]{Key("again"),Key(me:2),Key(turn:72),Key(l:1),Key(slot:7)}
                .All(x=>x.Length==64 && x!=k),"Cross-seat or reused offer key.");
            Assert(Key("")==null && Key(me:1)==null && Key(l:0)==null && Key(slot:-1)==null,"Unbound negotiation key issued.");
            var v=LateMapExample();
            SurrenderPropositionDto Offer(string? code)=>new(){WinnerEmpireIndex=0,LoserEmpireIndex=2,
                EmpireToFill=0,EditorSlot="ForcedOtherToSurrenderProposition",ReceivesEdits=true,Status="None",
                OfferReference=code!};
            var a=Offer(k);var b=Offer(k);
            v.Diplomacy.SurrenderPropositions=[a];
            Assert(PlayerViewBoundary.OwnNegotiations(v) && SurrenderBinding.SameOffer(a,b) &&
                SurrenderBinding.Review(a)==SurrenderBinding.Review(b),"A valid proposal was lost.");
            b.SubmissionIncluded=!a.SubmissionIncluded;
            Assert(SurrenderBinding.SameOffer(a,b) && SurrenderBinding.Review(a)!=SurrenderBinding.Review(b),
                "Edit lost identity or reused a stale review.");
            b=Offer(Key(slot:1));
            Assert(!SurrenderBinding.SameOffer(a,b) && SurrenderBinding.Review(a)!=SurrenderBinding.Review(b),
                "Another offer used the same conditions.");
            v.Diplomacy.SurrenderPropositions.Add(Offer(k));
            Assert(!PlayerViewBoundary.OwnNegotiations(v),"Duplicate offer accepted.");
            a.PoolAllocationIndex=6;
            v.Diplomacy.SurrenderPropositions=[a];
            Assert(!PlayerViewBoundary.OwnNegotiations(v) && !JsonSerializer.Serialize(a,PlayerArchiveJson.Write)
                .Contains("PoolAllocationIndex"),"Allocator number was exposed.");
            a.PoolAllocationIndex=null;
            a.EmpireToFill=2;
            Assert(!PlayerViewBoundary.OwnNegotiations(v),"Private editor available to a counterparty.");
            v.Diplomacy.SurrenderPropositions=[Offer(null)];
            Assert(!PlayerViewBoundary.OwnNegotiations(v),"Offer without a scope key accepted.");
        });
    }
}
