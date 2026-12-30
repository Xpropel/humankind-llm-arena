using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Read both the choice card and the top-level fields. A reservation never
    // counts as a new faction taking effect in the user's game.
    void CheckCulture(ActionWitness w)
    {
        var (t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        void Effect(string key,string x,string y)=>CheckValue("GameEffect",t,e,r,frame,kind+"."+key,x,y);
        void Feedback(string key,string x,string y)=>CheckValue("FeedbackFacts",t,e,r,frame,kind+"."+key,x,y,delivery);
        var old=b.P("EraAndCulture");var now=f.P("EraAndCulture");
        var cancel=kind=="cancel_culture_change";var confirm=kind=="confirm_culture_change";
        var edit=cancel || confirm;
        var faction=edit?p.S("expectedCulture"):p.S("factionName");
        var target=edit?arg.S("target"):arg.S("culture");
        bool recognized=bool.TryParse(p.P("confirm").Value(),out var choice);
        bool committed=edit?confirm:choice;
        bool defer=arg.B("defer");
        bool intent=faction!="" && target==faction && (edit?
            arg.S("op")==(cancel?"cancel":"confirm") && order==(cancel?"OrderCancelChangeFaction":"OrderConfirmChangeFaction"):
            order=="OrderChangeFaction" && recognized && choice!=defer && (kind!="adopt_culture" || !choice));
        Effect("Intent","bound",intent?"bound":"different");
        Effect("CurrentUnchanged",old.S("CurrentFactionName"),now.S("CurrentFactionName"));
        Effect("EraUnchanged",old.P("CurrentEraIndex").Value(),now.P("CurrentEraIndex").Value());
        void CheckChoice(J state,bool selected,bool confirmed,string stage){
            string Mark(J j)=>j.ValueKind!=System.Text.Json.JsonValueKind.String?"":j.Value()==""?"cleared":j.Value();
            string expected=selected?faction:"cleared";
            Effect(stage+"Selected",expected,Mark(state.P("NextFactionName")));
            Effect(stage+"Chosen",selected.ToString(),state.P("HasChosenNextFaction").Value());
            Effect(stage+"Confirmed",confirmed.ToString(),state.P("IsNextFactionConfirmed").Value());
            var card=state.P("NextFactionChoice");
            if(!card.Known())return;
            Effect(stage+"Option",expected,Mark(card.P("NextFactionName")));
            Effect(stage+"CardChosen",selected.ToString(),card.P("IsChosen").Value());
            Effect(stage+"CardConfirmed",confirmed.ToString(),card.P("IsConfirmed").Value());
        }
        CheckChoice(old,edit,false,"Before");
        CheckChoice(now,!cancel,committed,"After");
        if(cancel){
            Feedback("Cleared",faction,Match(body,@"Your reservation of ([A-Za-z0-9_]+) was cleared\."));
            return;
        }
        if(!committed){
            Feedback("ReservedOnly",faction,Match(body,@"Reserved ([A-Za-z0-9_]+) \(unconfirmed\)"));
            Feedback("Current",now.S("CurrentFactionName"),Match(body,@"Your current culture remains ([A-Za-z0-9_]+)\."));
            Feedback("Followup",faction,Match(body,@"culture_transition with target=([A-Za-z0-9_]+) and op=confirm or op=cancel\."));
            return;
        }
        Feedback("Selected",now.S("NextFactionName"),Match(body,@"SelectedCulture=([A-Za-z0-9_]+)"));
        Feedback("Confirmed",now.P("IsNextFactionConfirmed").Value(),Match(body,@"IsConfirmed=(True|False)"));
        Feedback("Current",now.S("CurrentFactionName"),Match(body,@"CurrentCulture=([A-Za-z0-9_]+)"));
        Feedback("CurrentEra",now.P("CurrentEraIndex").Value(),Match(body,@"CurrentEra=(\d+)"));
    }
}