using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void TermControls(Action<bool,string> verify)
    {
        J Data(object row)=>JsonSerializer.SerializeToElement(row);
        var first=new{InitiatorEmpireIndex=1,TargetEmpireIndex=2,TurnCreated=67,GrievanceType="UnprovokedAttack",
            GrievanceCount=1,TargetGainType="Money",TargetTerritoryIndex=-1,MoneyValue=600,MoneyValueExact=600,Status="Valid"};
        var sent=new{Viewer=1,Target=2,Created=67,Kind="UnprovokedAttack",Count=1,Gain="Money",Money=600,Valid=true,Active=true};
        string State(J[] x,J[] y)=>VerifyRetainedTerms(x,y,1,2,94);
        var a=Data(first);var b=Data(sent);
        verify(State([a],[b])=="Match" && State([a],[])=="Mismatch","21.terms.missing");
        verify(State([a],[Data(sent with{Money=601})])=="Mismatch" && State([a],[Data(sent with{Target=3})])=="Mismatch",
            "21.terms.money-participant");
        verify(State([a],[Data(sent with{Active=false})])=="Mismatch" && State([a],[Data(sent with{Created=95})])=="Mismatch",
            "21.terms.inactive-or-future");
        verify(State([a,a],[b,b])=="ContextOnly" && State([a],[b,b])=="Mismatch","21.terms.duplicates");
        verify(State([Data(first with{TargetGainType="Territory"})],[b])=="ContextOnly" &&
            State([Data(first with{MoneyValue=100})],[b])=="ContextOnly","21.terms.scope");
        var a2=Data(first with{GrievanceType="Trespassing",MoneyValue=400,MoneyValueExact=400});
        var b2=Data(sent with{Kind="Trespassing",Money=400});
        verify(State([a,a2],[b2,b])=="Match" && State([a,a2],[b,b])=="Mismatch","21.terms.exact-set");
        var stored=new{Viewer=1,Target=2,Created=67,Kind="UnprovokedAttack",Count=1,Gain="Money",Money=600,
            Active=true,Valid=false,Slot=0,StoredValidity=false,EffectiveMoneyValidity=true};
        var publicTerm=PublishedRetainedMoney(Data(stored),1,2,94);
        verify(publicTerm is {Slot:0,Stored:false} && publicTerm.Facts==PricedTerm(a,1,2,94,false),"220.retained-derived");
        verify(State([a],[Data(stored)])=="Mismatch" && PublishedRetainedMoney(Data(sent),1,2,94)==null,"220.legacy-unchanged");
        verify(PublishedRetainedMoney(Data(stored with{Valid=true,StoredValidity=true}),1,2,94) is {Stored:true},"220.retained-true");
        bool Fails(object input)=>PublishedRetainedMoney(Data(input),1,2,94)==null;
        verify(Fails(stored with{Valid=true}) && Fails(stored with{StoredValidity=true}),"220.raw-consistency");
        verify(Fails(stored with{EffectiveMoneyValidity=false}) && Fails(stored with{Active=false}),"220.must-be-active");
        verify(Fails(stored with{Money=0}) && Fails(stored with{Money=-1}),"220.positive");
        verify(Fails(stored with{Slot=-1}) && Fails(stored with{Count=0}) && Fails(stored with{Created=96}),"220.claim-time");
        verify(Fails(stored with{Viewer=0}) && Fails(stored with{Target=1}) && Fails(stored with{Kind=""}),"220.claim-owners");
        verify(Fails(stored with{Gain="Territory"}) && Fails(stored with{Gain="ForceReligion"}),"220.cash-only");
        verify(PublishedRetainedMoney(Data(stored with{Slot=1}),1,2,94)!=publicTerm &&
               PublishedRetainedMoney(Data(stored with{Money=601}),1,2,94)!=publicTerm,"220.retained-same-slot");
        foreach(var field in new[]{"Slot","Viewer","Target","Created","Kind","Count","Gain","Money","Active",
                    "Valid","StoredValidity","EffectiveMoneyValidity"}){
            var values=Data(stored).EnumerateObject().Where(x=>x.Name!=field).ToDictionary(x=>x.Name,x=>x.Value);
            verify(Fails(values),"220.missing-"+field);
        }
        var sample=new{PersonalReadback=1,NaturalSiteReadback=1,DetailSchema=3,Phase="Update",Seats=new[]{new{
            NaturalSiteReadback=1,NaturalSites=Array.Empty<object>(),Seat=3,Simulation=new{
                Seat=3,PersonalReadback=1,Aftermath=Array.Empty<object>(),OutgoingDemands=Array.Empty<object>()}}}};
        verify(PersonalVersion(Data(sample))==1 && PersonalVersion(Data(new{DetailSchema=3}))==0,"21.terms.schema");
        verify(PersonalVersion(Data(sample with{Phase="unknown"}))<0 && PersonalVersion(Data(sample with{PersonalReadback=2}))<0,
            "21.terms.future-schema");
    }
}
