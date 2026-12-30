using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Confirm only the terms actually proposed. Subsequent acceptance is
    // separate and has its own action, receipt and next eligible recipient.
    static string ProposedTerms(J start,J finish,string op,int me,int peer,int turn)
    {
        string[] tracks=["Military","Economical","Cultural","Information"];
        var track=tracks.SingleOrDefault(k=>"Propose"+k+"Agreement"==op);
        if(track==null || me<0 || peer<0 || me==peer || turn<1 || start.I("OtherEmpireIndex")!=peer ||
            finish.I("OtherEmpireIndex")!=peer || start.S("DiplomaticState")=="" ||
            start.S("DiplomaticState")!=finish.S("DiplomaticState") ||
            !start.B("IsFullyKnown") || !finish.B("IsFullyKnown") || !start.B("OtherIsAlive") || !finish.B("OtherIsAlive") ||
            start.P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null ||
            !SentProposal(finish.P("PendingAgreementProposition"),true,track,me,peer,turn) ||
            !SentProposal(finish.At("Conflict.Agreement"),true,track,me,peer,turn) ||
            start.List("AvailableActions").Where(x=>x.S("Action")==op).Take(2).ToArray() is not [var native] ||
            !native.B("IsAvailable") || !native.B("CanAfford") || native.S("FailureFlags") is not ("None" or "") ||
            native.S("DestinationState")!=start.S("DiplomaticState"))return "";
        string current=start.P("CurrentLevels").S(track),next=start.P("NextLevels").S(track);
        if(!MemoryName(current) || !MemoryName(next) || current==next || next!=finish.P("NextLevels").S(track) ||
            start.P("MaximumLevels").S(track)!=finish.P("MaximumLevels").S(track) ||
            tracks.Any(k=>!MemoryName(start.P("CurrentLevels").S(k)) ||
                start.P("CurrentLevels").S(k)!=finish.P("CurrentLevels").S(k)))return "";
        bool Exactly(string text,bool sent){
            if(text.Length>640 || text.Any(char.IsControl))return false;
            if(text.Length>=2 && text[0]==39 && text[^1]==39)text=text[1..^1];
            var items=text.Split(',',StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal).ToArray();
            return items.Length==4 && items.Distinct().Count()==4 &&
                items.SequenceEqual(tracks.Select(k=>sent && k==track?next:start.P("CurrentLevels").S(k)).Order(StringComparer.Ordinal));
        }
        return Exactly(start.S("ActiveAgreements"),false) && Exactly(finish.S("ActiveAgreements"),false) &&
            Exactly(native.S("DestinationAgreements"),true)?
            $" Active {track} level {current}. Proposed level {next} awaits acceptance.":"";
    }

    static void OfferTextChecks(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string op="ProposeEconomicalAgreement";
        const string text=" Active Economical level ForbidNewTrade. Proposed level LuxuryTrade awaits acceptance.";
        var terms=new{Status="Proposed",Category="Economical",InitiatorEmpireIndex=2,SignerEmpireIndex=3,TurnProposed=7};
        J Peer(bool after)=>JsonSerializer.SerializeToElement(new{OtherEmpireIndex=3,IsFullyKnown=true,OtherIsAlive=true,DiplomaticState="Peace",
            PendingAgreementProposition=after?terms:null,Conflict=new{Agreement=after?terms:null},
            CurrentLevels=new{Military="NonAggression",Economical="ForbidNewTrade",Cultural="ClosedBorder",Information="ShareCapitalPosition"},
            NextLevels=new{Economical="LuxuryTrade"},MaximumLevels=new{Economical="AllResourceTrade"},
            ActiveAgreements="'NonAggression, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'",
            AvailableActions=new[]{new{Action=op,IsAvailable=!after,CanAfford=!after,FailureFlags=after?"WrongTreatyStatus":"None",
                DestinationState="Peace",DestinationAgreements="'NonAggression, LuxuryTrade, ClosedBorder, ShareCapitalPosition'"}}});
        var a=Peer(false);var b=Peer(true);
        check(ProposedTerms(a,b,op,2,3,7)==text && ProposedTerms(a,b,op,3,2,7)=="" && ProposedTerms(a,b,op,2,3,8)=="",
            "36.offer-and-parties");
        foreach(var (name,action) in new (string,Action<JsonNode>)[]{
            ("known",v=>v["IsFullyKnown"]=false),("sender",v=>v["Conflict"]!["Agreement"]!["InitiatorEmpireIndex"]=0),
            ("status",v=>v["PendingAgreementProposition"]!["Status"]="Countered"),
            ("next",v=>v["NextLevels"]!["Economical"]="AllResourceTrade"),("current",v=>v["CurrentLevels"]!["Military"]="Skirmish"),
            ("active",v=>v["ActiveAgreements"]="'LuxuryTrade'"),("dead",v=>v["OtherIsAlive"]=false)})
            check(ProposedTerms(a,edit(b,action),op,2,3,7)=="","36.offer-"+name);
        foreach(var (name,action) in new (string,Action<JsonNode>)[]{
            ("unavailable",n=>n["IsAvailable"]=false),("flags",n=>n["FailureFlags"]="WrongTreatyStatus"),
            ("destination",n=>n["DestinationAgreements"]="'NonAggression, AllResourceTrade, ClosedBorder, ShareCapitalPosition'"),
            ("duplicate",n=>n["DestinationAgreements"]="'NonAggression, LuxuryTrade, LuxuryTrade, ShareCapitalPosition'"),
            ("blocked",n=>n["CanAfford"]=false),("changed",n=>n["DestinationState"]="Alliance")})
            check(ProposedTerms(edit(a,n=>action(n["AvailableActions"]![0]!)),b,op,2,3,7)=="","36.offer-preview-"+name);
    }
}
