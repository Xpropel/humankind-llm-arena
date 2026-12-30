using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This is an applicability census, not an accuracy score. Never infer
    // hidden contributors or sample a non-player channel to fill a null.
    static string FieldContext(string type,J parent)
    {
        switch(type){
            case "NextFactionChoiceDto":
                if(!IsReadyFlag(parent,"IsChosen"))return "ChoiceUnknown";
                if(!parent.B("IsChosen"))return "NoChoice";
                if(!IsReadyFlag(parent,"IsConfirmed"))return "ConfirmationUnknown";
                if(parent.B("IsConfirmed"))return "ChoiceConfirmed";
                return string.IsNullOrWhiteSpace(parent.S("NextFactionName"))?"ChoiceIdentityUnknown":"NamedChoicePending";
            case "QueuePresentationDto":
                if(!IsReadyFlag(parent,"InfluenceAllowed"))return "PaymentUnknown";
                return parent.B("InfluenceAllowed")?"InfluenceAllowed":"InfluenceNotAllowed";
            case "TechnologyNodeDto":
                var mask=parent.P("OtherEmpireContributingFlag");
                if(mask.ValueKind==JsonValueKind.Number && mask.TryGetInt32(out int value))
                    return value==0?"PublicMaskZero":"PublicMaskNonzero";
                return mask.ValueKind==JsonValueKind.Null?"NoPublicMask":"MaskNotReadable";
            case "NarrativeEffectDto":
                return parent.P("Amount").D()!=null?"LiteralAmount":"NoLiteral";
            case "BattleViewerTurnDto":
                if(parent.S("BattleState")=="")return "PhaseUnknown";
                if(parent.S("BattleState")!="Confirmation")return "OutsideConfirmation";
                if(parent.S("OwnGroupRole") is not ("Attacker" or "Defender"))return "NoVerifiedSide";
                return parent.P("ConfirmationTimeLimitSeconds").ValueKind==JsonValueKind.Number &&
                    parent.P("ConfirmationTimeLimitSeconds").TryGetInt32(out int max) && max>0?
                    "PositiveConfirmationLimit":"NoPositiveConfirmationLimit";
            default:return "ParentOnly";
        }
    }

    static string FieldDisposition(string type,string name,J row,int turn)
    {
        var data=row.P(name);
        if(data.ValueKind==JsonValueKind.Undefined)return "MissingKey";
        var context=FieldContext(type,row);
        if(data.ValueKind==JsonValueKind.Null)
            return context is "InfluenceAllowed" or "PositiveConfirmationLimit" or "NamedChoicePending"?
                "CheckNullWithPrerequisite":"Null";
        if(type=="NextFactionChoiceDto" && (context!="NamedChoicePending" || data.ValueKind!=JsonValueKind.Number ||
            !data.TryGetInt32(out int at) || at<0 || at>turn))return "ReviewContext";
        if(type=="QueuePresentationDto" && (context!="InfluenceAllowed" || data.D() is not >=0 ||
            data.ValueKind!=JsonValueKind.Number))return "ReviewContext";
        if(type=="BattleViewerTurnDto" && (context!="PositiveConfirmationLimit" ||
            data.ValueKind!=JsonValueKind.Number || !data.TryGetInt32(out int seconds) || seconds<0))return "ReviewContext";
        if(type=="TechnologyNodeDto" && (context!="NoPublicMask" || !data.B("HasUnidentifiedContributor") ||
            data.S("TechnologyDefinitionName")=="" || data.S("TechnologyDefinitionName")!=row.S("DefinitionName")))return "ReviewContext";
        if(type=="NarrativeEffectDto" && context=="LiteralAmount")return "ReviewContext";
        return HasData(data)?"Populated":"ZeroFalseOrEmpty";
    }
    readonly Dictionary<(string Lane,string Field,string Context,string Disposition),int> availability=[];
    void ContextRows(string lane,string type,string key,J[] rows,int turn)
    {
        void Add(string context,string code){
            var id=(lane,type+"."+key,context,code);
            availability[id]=checked(1+availability.GetValueOrDefault(id));
        }
        if(rows.Length==0){Add("NoParent","NoOpportunity");return;}
        foreach(var row in rows)Add(FieldContext(type,row),FieldDisposition(type,key,row,turn));
    }
    object OpportunityReport()=>new{
        Unit="Each observed parent per distinct player view digest per lane. NoParent counts views, not parent objects.",
        Scope="Only the archived player projection. Context never proves the value or an engine error. Does not affect any numerator.",
        Rows=availability.OrderBy(p=>p.Key.Lane,StringComparer.Ordinal).ThenBy(p=>p.Key.Field,StringComparer.Ordinal)
            .ThenBy(p=>p.Key.Context,StringComparer.Ordinal).ThenBy(p=>p.Key.Disposition,StringComparer.Ordinal)
            .Select(p=>new{p.Key.Lane,p.Key.Field,p.Key.Context,p.Key.Disposition,Count=p.Value})
    };
}