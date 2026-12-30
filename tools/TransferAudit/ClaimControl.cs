using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ClaimControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        ReleaseClaimChecks(check,edit);
        int seq=0;void Test(bool ok)=>check(ok,"129.wonder."+(++seq));
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        const string name="Extension_ArtificialWonder_Test",part="Extension_Participation_Test",kind="claim_wonder",order="OrderClaimArtificialWonder";
        J Frame(bool pre){
            var m=new{GameId="G",LoadId="L",Turn=6,IsAlive=true,EmpireIndex=2,OwnFameExact=1300,
                CapturedAtUtc=pre?"2026-12-01T12:00:02Z":"2026-12-01T12:00:05Z",
                SandboxFrame=pre?13:16,SeatObservationSequence=pre?9:10};
            int? owner=pre?null:2;
            var w=new{DefinitionName=name,LocalizedName="Example",ParticipationDefinitionName=part,ClaimCheckKnown=true,
                IsClaimedByViewer=!pre,CanClaimNow=pre,Status=pre?"Unclaimed":"Claimed",ClaimedByEmpireIndex=owner,
                ClaimerEmpireIndex=owner,CurrentEmpireIndex=owner,EraAtWhichItWasClaimed=pre?-1:1,
                Column=-1,Row=-1,BuiltTileIndex=-1,ClaimFailureFlags=pre?"None":"ArtificialWonderAlreadyClaimed",
                FameReward=75,EffectLines=new[]{"+3 Industry per adjacent Industry Makers Quarter","+20 Stability"}};
            var panel=new{ArtificialWonders=new[]{w},EmpireWideConstructions=Array.Empty<object>(),
                ClaimInfluenceExact=pre?200:300,WonderClaimInfluenceThreshold=pre?200:300,ClaimableWondersTotalCount=pre?1:0};
            var e=new{FixedPointScale=1000,MoneyStockRaw=91320,MoneyStockExact=91.32m,
                InfluenceStockRaw=pre?222321:22321,InfluenceStockExact=pre?222.321m:22.321m};
            return Data(new{Meta=m,Economy=e,WondersAndProjects=panel,UnavailableSections=Array.Empty<string>(),
                EraAndCulture=new{CurrentEraIndex=1}});
        }
        SimulationWitness Sim(bool pre){
            int frame=pre?13:16,amount=pre?222321:22321;
            var record=new{Viewer=2,Owner=2,Definition=name,Status="Claimed",Era=1};
            var scope=new{Viewer=2,Claims=pre?Array.Empty<object>():new object[]{record}};
            var sim=new{Seat=2,Frame=frame+1,WonderReadback=1,PendingWonders=scope,Balances=new{Influence=amount,Money=91320}};
            var snapshot=Data(new{Game="G",Load="L",DetailSchema=3,Turn=6,Frame=frame,One=1000,
                Utc=pre?"2026-12-01T12:00:01Z":"2026-12-01T12:00:04Z",PopulationReadback=1,WonderReadback=1,
                Seats=new[]{new{Seat=2,Fame=1300000,InfluenceStock=amount,Simulation=sim}}});
            var actual=snapshot.P("Seats")[0].P("Simulation");
            return new(6,2,frame,6,6,1000,actual,Digest(actual.GetRawText()),snapshot);
        }
        string line="SUCCESS: Claimed Cultural Wonder **Example (`"+name+"`)** (**`+75` Fame** on completion "+
            "| Net Influence change=`-200` (`222.321 -> 22.321`), NextWonderClaimThreshold=`300` Inf "+
            "| Effects: +3 Industry per adjacent Makers Quarter, +20 Stability)! Inspect valid hexes via `map_city(cityId, previewItem=\""+name+"\")` "+
            "and place it via `city_queue(cityId, op=\"start_shared\", item=\""+name+"\", x, y)`. "+
            "Refresh the project and city queue before joining via `shared` with the exact ParticipationDefinitionName.\n"+
            "- **Updated this turn** Influence=22.321";
        var ticket=Data(new{ActionType=kind,OrderType=order,ActionId="x",Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,EngineFailureFlags=Array.Empty<string>(),FailureCode=""});
        var w=new ActionWitness(6,2,1,5,16,kind,order,Data(new{wonderName=name}),Data(new{wonder=name}),Frame(true),Frame(false),line,null){Primary=ticket};
        var r=ReadReservation(w);Test(r!=null);
        if(r==null)return;
        Test(ClaimDetails(w,r));Test(ClaimDetails(w with{Body="notice\n\n"+line},r));
        var a=Sim(true);var b=Sim(false);
        var ok=new Check("GameEffect",6,2,5,16,"claim_wonder.OwnUnplacedWonder","Match","bound","bound");
        bool Bound(SimulationWitness sentinel,SimulationWitness last)=>ReservationTarget(w,sentinel,last,[ok]).State=="Match";
        Test(Bound(a,b));Test(ReservationTarget(w,a,b,[]).State!="Match");
        Test(ReservationTarget(w,a,b,[ok,ok]).State!="Match");
        foreach(string token in new[]{name,"Example","+75","on completion","-200","222.321","22.321","300","Makers Quarter",
            "+3 Industry","+20 Stability","Influence=22.321","op=\"start_shared\"","ParticipationDefinitionName"})
            Test(!ClaimDetails(w with{Body=line.Replace(token,"other")},r));
        Test(!ClaimDetails(w with{Body=line+"\n"+line},r));
        Test(!ClaimDetails(w with{Body=line.Replace("+3 Industry per adjacent Makers Quarter","+3 per adjacent Makers Quarter")},r));
        foreach(var (resource,subject) in new[]{("Food","Farmers"),("Money","Market"),("Science","Research"),
            ("Industry","Makers"),("Stability","Commons")}){
            string clean="+5 "+resource+" on "+subject+" Quarter";
            Test(ReservationEffect("+5 "+resource+" on "+resource+" "+subject+" Quarter")==clean);
            Test(ReservationEffect(clean)==clean);
        }
        Test(ReservationEffect("Food Market Quarter")=="Food Market Quarter");
        Test(ReservationEffect("Food Farmers QuarterSystem")=="Food Farmers QuarterSystem");
        // Artificial six-clause card with the same two 15-character echoes.
        string[] raw=["+20 Stability","+2 Movement Speed Naval Movement Speed on sea routes",
            "+1 Money for each owned district","+3 Movement Speed Naval Movement Speed on friendly fleets",
            "+15 Food for each worked coastal tile","+1 Food on land"];
        string source=string.Join(", ",raw);
        string shown=source.Replace("Movement Speed Naval Movement Speed","Naval Movement Speed");
        var naval=r with{Effects=raw};
        string cleanLine=line.Replace("+3 Industry per adjacent Makers Quarter, +20 Stability",shown);
        bool Naval(string text)=>ClaimDetails(w with{Body=text},naval);
        Test(raw.Select(x=>x.Length).SequenceEqual([13,52,32,57,37,15]) && source.Length==216 && shown.Length==186);
        Test(Naval(cleanLine));Test(!Naval(cleanLine.Replace(shown,source)));
        Test(!Naval(cleanLine.Replace("+2 Naval","+3 Naval")));
        Test(!Naval(cleanLine.Replace("Naval Movement Speed","Movement Speed")));
        Test(!Naval(cleanLine.Replace("friendly fleets","all fleets")));
        Test(!Naval(cleanLine.Replace(shown,string.Join(", ",raw.Reverse().Select(ReservationEffect)))));
        Test(!Naval(cleanLine.Replace(shown,shown[..160])));
        Test(!Naval(cleanLine.Replace("Influence=22.321","Influence=22.32")));
        Test(!Naval(cleanLine.Replace("+75","+175")));Test(!Naval(cleanLine+"\n"+cleanLine));
        foreach(var (prefix,stat) in new[]{("Fortification","District Fortification"),("Combat Strength","Anti-Air Combat Strength"),
            ("Combat Strength","Naval Combat Strength"),("Combat Strength","Land Combat Strength"),
            ("Workplace slot","Farmers Slot"),("Workplace slot","Researchers Slots")})
            Test(ReservationEffect("+5 "+prefix+" "+stat+" here")=="+5 "+stat+" here");
        foreach(var text in new[]{"Movement Speed","Movement Speed Land Movement Speed","Movement Speed Naval Movement Speedup",
            "PreMovement Speed Naval Movement Speed","Combat Strength Naval Movement Speed",
            "Workplace slot Artisan Slots","Naval Movement Speed","Movement Speed +1 Naval Movement Speed"})
            Test(ReservationEffect(text)==text);
        J Quoted(J state,decimal? estimate)=>edit(state,n=>{
            var card=n["WondersAndProjects"]!["ArtificialWonders"]![0]!;
            card["IsBuilt"]=false;card["IsInConstruction"]=false;card["FirstOwnerFameBaseAmount"]=75;
            card["FameOnFirstCompletion"]=75;card["FameSource"]="FirstOwnerAddFame";
            card["ViewerFameAtCurrentBonusExact"]=estimate;
        });
        const string oldLabel="**`+75` Fame** on completion",baseLabel="Claim only. Base first-owner Fame=`75`";
        string Label(decimal? amount)=>amount.HasValue
            ?baseLabel+", your current-bonus estimate=`"+Number(amount.Value)+"` (may change before completion)":baseLabel;
        ActionWitness Display(decimal? quote,string text){
            var primary=edit(ticket,n=>n["VerificationMessage"]=text.Split('\n')[0][9..]);
            return w with{Before=Quoted(w.Before,90),After=Quoted(w.After,quote),Primary=primary,Body=text};
        }
        bool Accept(ActionWitness seen)=>ReadReservation(seen) is {} hold && ClaimDetails(seen,hold);
        Test(Accept(Display(75,line))); // Already-released historical wording.
        foreach(decimal? quote in new decimal?[]{null,0,75,92.125m}){
            string body=line.Replace(oldLabel,Label(quote));
            var valid=Display(quote,body);
            Test(Accept(valid));Test(Accept(valid with{Body="notice\n\n"+body}));
            Test(!Accept(valid with{Body=line}));Test(!Accept(valid with{Primary=ticket}));
            Test(!Accept(Display(quote,body.Replace(baseLabel,"Claim only. Base first-owner Fame=`76`"))));
            Test(!Accept(Display(quote,line.Replace(oldLabel,Label(90)))));
            Test(!Accept(Display(quote,body+"\n"+oldLabel)));
            Test(!Accept(Display(quote,body+"\n"+Label(quote))));
            Test(!Accept(Display(quote,body.Replace("-200","-199"))));
            if(quote!=null){
                Test(!Accept(Display(quote,line.Replace(oldLabel,baseLabel))));
                Test(!Accept(Display(quote,body.Replace("may change before completion","guaranteed on completion"))));
            }
        }
        var now=Display(92.125m,line.Replace(oldLabel,Label(92.125m)));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            c=>c["IsBuilt"]=true,c=>c["IsInConstruction"]=true,c=>c["FirstOwnerFameBaseAmount"]=90,
            c=>c["FameOnFirstCompletion"]=76,c=>c["FameSource"]="Other",c=>c["CurrentEmpireIndex"]=3,
            c=>c["ViewerFameAtCurrentBonusExact"]=-1,c=>c.AsObject().Remove("ViewerFameAtCurrentBonusExact")})
            Test(!Accept(now with{After=edit(now.After,n=>change(n["WondersAndProjects"]!["ArtificialWonders"]![0]!))}));
        Test(!Accept(now with{Body=cleanLine}));
        JsonNode Panel(JsonNode x)=>x["WondersAndProjects"]!;
        JsonNode Card(JsonNode x)=>Panel(x)["ArtificialWonders"]![0]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["LoadId"]="other",x=>x["Meta"]!["WorldSeed"]=0,x=>x["Meta"]!["IsAlive"]=false,
            x=>x["Meta"]!["EmpireIndex"]=1,x=>x["Meta"]!["SeatObservationSequence"]=0,x=>x["Meta"]!["OwnFameExact"]=1375,
            x=>x["Meta"]!["CapturedAtUtc"]=null,x=>x["EraAndCulture"]!["CurrentEraIndex"]=2,x=>x["Economy"]!["InfluenceStockRaw"]=1,
            x=>x["Economy"]!["MoneyStockRaw"]=0,x=>x["UnavailableSections"]!.AsArray().Add("WondersAndProjects"),
            x=>Card(x)["ClaimCheckKnown"]=false,x=>Card(x)["IsClaimedByViewer"]=null,x=>Card(x)["CurrentEmpireIndex"]=3,
            x=>Card(x)["EraAtWhichItWasClaimed"]=4,x=>Card(x)["ClaimedByEmpireIndex"]=3,x=>Card(x)["ClaimerEmpireIndex"]=3,
            x=>Card(x)["Status"]="Built",x=>Card(x)["BuiltTileIndex"]=12,x=>Card(x)["DefinitionName"]="Other",x=>Card(x)["FameReward"]=5,
            x=>Card(x)["ParticipationDefinitionName"]="Different",x=>Panel(x)["ClaimableWondersTotalCount"]=3,
            x=>Panel(x)["ClaimInfluenceExact"]=11,x=>Panel(x)["ArtificialWonders"]!.AsArray().Add(Card(x).DeepClone())}){
            Test(ReadReservation(w with{Before=edit(w.Before,change)})==null);
            Test(ReadReservation(w with{After=edit(w.After,change)})==null);
        }
        JsonNode Slot(JsonNode x)=>x["Seats"]![0]!;
        JsonNode Channel(JsonNode x)=>Slot(x)["Simulation"]!;
        JsonNode Proof(JsonNode x)=>Channel(x)["PendingWonders"]!;
        JsonNode Record(JsonNode x)=>Proof(x)["Claims"]![0]!;
        SimulationWitness Change(SimulationWitness s,Action<JsonNode> op){
            var copy=edit(s.Snapshot,op);var v=copy.P("Seats")[0].P("Simulation");return s with{Snapshot=copy,Actual=v};
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["WonderReadback"]=2,x=>x["PopulationReadback"]=0,x=>Channel(x)["WonderReadback"]=0,
            x=>Channel(x)["Seat"]=0,x=>Proof(x)["Viewer"]=0,x=>Record(x)["Owner"]=3,x=>Record(x)["Viewer"]=1,
            x=>Record(x)["Era"]=-1,x=>Record(x)["Status"]="InConstruction",x=>Record(x)["Tile"]=12,
            x=>Proof(x)["Claims"]!.AsArray().Add(Record(x).DeepClone())}){
            var bad=Change(b,change);Test(WonderVersion(bad.Snapshot)==-1);Test(!Bound(a,bad));
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Slot(x)["Fame"]=1310000,x=>Slot(x)["InfluenceStock"]=11,x=>Channel(x)["Balances"]!["Money"]=0,
            x=>Channel(x)["Balances"]!["Influence"]=0,x=>x["Utc"]="2026-12-01T13:00:00Z",x=>x["Load"]="l",
            x=>Record(x)["Era"]=0,x=>Record(x)["Definition"]="Extension_ArtificialWonder_Other",
            x=>Proof(x)["Claims"]=new JsonArray(),x=>Channel(x)["PendingWonders"]=null})
            Test(!Bound(a,Change(b,change)));
        var legacy=Change(b,x=>{x.AsObject().Remove("WonderReadback");Channel(x).AsObject().Remove("WonderReadback");
            Channel(x).AsObject().Remove("PendingWonders");});
        Test(WonderVersion(legacy.Snapshot)==0);
        Test(ReservationTarget(w,a,legacy,[ok]).State=="ContextOnly");
    }
}