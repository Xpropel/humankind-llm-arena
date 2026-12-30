using System.Text.Json;
using J=System.Text.Json.JsonElement;
internal sealed partial class Trial
{
    static void OpportunityControls(Action<bool,string> check)
    {
        int n=0;void Verify(bool ok)=>check(ok,"137.availability."+(++n));
        J Json(object v)=>JsonSerializer.SerializeToElement(v);
        const string choice="NextFactionChoiceDto",price="QueuePresentationDto",research="TechnologyNodeDto",
            effect="NarrativeEffectDto",battle="BattleViewerTurnDto";
        foreach(var name in new[]{choice,price,research,effect,battle,"ActiveTradeTheftDto"}){
            Verify(FieldDisposition(name,"Value",Json(new{}),3)=="MissingKey");
            Verify(FieldDisposition(name,"Value",Json(new{Value=(int?)null}),3)=="Null");
        }
        string Status(string name,object data)=>FieldDisposition(name,"Value",Json(data),3);
        Verify(Status(choice,new{IsChosen=true,NextFactionName="C",IsConfirmed=false,Value=2})=="Populated");
        Verify(Status(choice,new{IsChosen=true,NextFactionName="C",IsConfirmed=false,Value=0})=="ZeroFalseOrEmpty");
        Verify(Status(choice,new{IsChosen=true,NextFactionName="C",IsConfirmed=false,Value=(int?)null})=="CheckNullWithPrerequisite");
        foreach(object data in new object[]{
            new{IsChosen=true,NextFactionName="C",IsConfirmed=false,Value=4},
            new{IsChosen=true,NextFactionName="C",IsConfirmed=false,Value=-1},
            new{IsChosen=true,NextFactionName="C",IsConfirmed=true,Value=2},
            new{IsChosen=true,NextFactionName="",IsConfirmed=false,Value=2},
            new{IsChosen=true,NextFactionName="C",Value=2},
            new{IsChosen=false,NextFactionName="C",IsConfirmed=false,Value=2}})
            Verify(Status(choice,data)=="ReviewContext");
        Verify(Status(price,new{InfluenceAllowed=true,Value=0})=="ZeroFalseOrEmpty");
        Verify(Status(price,new{InfluenceAllowed=true,Value=1.25m})=="Populated");
        Verify(Status(price,new{InfluenceAllowed=true,Value=(int?)null})=="CheckNullWithPrerequisite");
        Verify(Status(price,new{InfluenceAllowed=false,Value=(int?)null})=="Null");
        foreach(object data in new object[]{new{InfluenceAllowed=false,Value=0},new{InfluenceAllowed=true,Value=-1},
            new{InfluenceAllowed=true,Value="1"},new{Value=1}})
            Verify(Status(price,data)=="ReviewContext");
        var anonymous=new{TechnologyDefinitionName="X",HasUnidentifiedContributor=true};
        Verify(Status(research,new{DefinitionName="X",OtherEmpireContributingFlag=(int?)null,Value=anonymous})=="Populated");
        Verify(Status(research,new{DefinitionName="X",OtherEmpireContributingFlag=0,Value=anonymous})=="ReviewContext");
        Verify(Status(research,new{DefinitionName="Y",OtherEmpireContributingFlag=(int?)null,Value=anonymous})=="ReviewContext");
        Verify(FieldContext(research,Json(new{OtherEmpireContributingFlag=0}))=="PublicMaskZero");
        Verify(FieldContext(research,Json(new{OtherEmpireContributingFlag=2}))=="PublicMaskNonzero");
        Verify(FieldContext(research,Json(new{OtherEmpireContributingFlag="4"}))=="MaskNotReadable");
        Verify(Status(effect,new{Amount=0,Value="formula"})=="ReviewContext");
        Verify(Status(effect,new{Amount=(int?)null,Value="formula"})=="Populated");
        object Clock(string side,string phase,int limit,int? value)=>new{OwnGroupRole=side,BattleState=phase,
            ConfirmationTimeLimitSeconds=limit,Value=value};
        Verify(Status(battle,Clock("Attacker","Confirmation",60,0))=="ZeroFalseOrEmpty");
        Verify(Status(battle,Clock("Defender","Confirmation",60,18))=="Populated");
        Verify(Status(battle,Clock("Defender","Confirmation",60,null))=="CheckNullWithPrerequisite");
        Verify(Status(battle,Clock("Defender","Confirmation",0,null))=="Null");
        foreach(object data in new[]{Clock("Attacker","Confirmation",60,-1),Clock("Other","Confirmation",60,0),
            Clock("Defender","ContenderRound",60,1),Clock("Defender","Confirmation",0,1)})
            Verify(Status(battle,data)=="ReviewContext");
        Verify(Status("ActiveTradeTheftDto",new{Value=false})=="ZeroFalseOrEmpty");
        Verify(Status("MinorCompetitorTreatyDto",new{Value=Array.Empty<int>()})=="ZeroFalseOrEmpty");
        Verify(Status("MinorCompetitorTreatyDto",new{Value=new[]{2}})=="Populated");
    }
}