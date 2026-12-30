using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
internal sealed partial class Trial
{
    static void RepealControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        J Frame(bool old){
            var choice=new{ChoiceIndex=0,Name="Gov_Choice01",ShiftAxis="LawAxis",ShiftDelta=-5};
            var row=new{DefinitionName="Gov",Status=old?"Enacted":"Available",ActiveChoiceName=old?"Gov_Choice01":"",
               CanEnactNow=!old,IsReversible=true,ActivateFailureFlags=old?"MustBeAvailable":"None",
               CancelFailureFlags=old?"None":"",Choices=new[]{choice}};
            var axe=new{AxisName="LawAxis",Value=old?-9:-4,OrientationName="National",IsActive=true};
            return D(new{Meta=new{Turn=148,EmpireIndex=1,SandboxFrame=old?67:70,SeatObservationSequence=old?30:31,IsAlive=true,
               GameId="g",LoadId="l",BridgeVersion="0.6.20"},UnavailableSections=Array.Empty<string>(),
               Economy=new{InfluenceStockExact=old?11583.256m:11029.256m,MoneyStockExact=2.5m,InfluenceNetExact=30,ResearchNetExact=8,MoneyNetExact=5},
               CultureAndCivics=new{CancelCivicInfluenceCostExact=554,CanAffordCancelCivic=true,CanAffordEnactCivic=true,
                  EnactCivicInfluenceCostExact=old?2376:2004,Civics=new[]{row},IdeologicalAxes=new[]{axe}}});
        }
        var receipt=D(new{ActionType="cancel_civic",OrderType="OrderCancelCivic",ActionId="a",Succeeded=true,IsTimeout=false,
           OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(148,1,16,39,70,"cancel_civic","OrderCancelCivic",D(new{civicName="Gov"}),D(new{civic="Gov"}),
             Frame(true),Frame(false),"",null){Primary=receipt};
        var p=RepealEvidence(w)??throw new InvalidDataException("No civic repeal");
        check(p.Prior==-9 && p.Later==-4 && p.Price==554 && p.Next==2004 && p.End==11029.256m,"142.repeal");
        const string first="SUCCESS: Repealed civic `Gov`. Status=`Available`, CanEnact=True, flags=None, affordable=True. ";
        const string quote="2004 Influence, stock 11029.256. Inspect `view_panel(tab=\"civics\")` for this law's current choices.";
        const string terms="Repeal quote 554 Influence, balance 11583.256 -> 11029.256, net decrease 554. Removed choice `Gov_Choice01`. LawAxis value -9 -> -4. ";
        var body=first+terms+"Re-enact price "+quote;
        check(RepealDisclosure(body,p)=="Match" && RepealDisclosure(first+"Current price "+quote,p)=="StatusAndNextQuoteOnly","142.head");
        foreach(var s in new[]{"`Gov`","Available","True","554","11583.256","11029.256","net decrease","Gov_Choice01","LawAxis","-9","-4","2004","Re-enact price"})
            check(RepealDisclosure(body.Replace(s,"bad"),p)=="Mismatch","142.receipt-"+s);
        check(RepealDisclosure(body+"\n"+body,p)=="Mismatch" && RepealDisclosure(body+"\n"+terms,p)=="Mismatch","142.dual");
        static JsonNode Book(JsonNode n)=>n["CultureAndCivics"]!;
        static JsonNode L(JsonNode n)=>Book(n)["Civics"]![0]!;
        static JsonNode A(JsonNode n)=>Book(n)["IdeologicalAxes"]![0]!;
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("repeat",n=>n["Meta"]!["SeatObservationSequence"]=30),("load",n=>n["Meta"]!["LoadId"]="k"),
            ("frame",n=>n["Meta"]!["SandboxFrame"]=71),("game",n=>n["Meta"]!["GameId"]="h"),
            ("unknown",n=>n["UnavailableSections"]!.AsArray().Add("Civics")),("seat",n=>n["Meta"]!["EmpireIndex"]=3),
            ("law",n=>L(n)["DefinitionName"]="Gov2"),("stale",n=>L(n)["ActiveChoiceName"]="Choice"),
            ("choice-missing",n=>L(n).AsObject().Remove("ActiveChoiceName")),("duplicate",n=>Book(n)["Civics"]!.AsArray().Add(L(n).DeepClone())),
            ("eligible",n=>L(n)["CanEnactNow"]=false),("flags",n=>L(n)["ActivateFailureFlags"]="Unknown"),("status",n=>L(n)["Status"]="Enacted"),
            ("quote",n=>Book(n)["EnactCivicInfluenceCostExact"]=-1),("flag",n=>Book(n)["CanAffordEnactCivic"]=false),
            ("cash",n=>n["Economy"]!["InfluenceStockExact"]=11029.257m),("axis",n=>A(n)["AxisName"]="x"),("axis-tick",n=>A(n)["Value"]=-3),
            ("choice-shift",n=>L(n)["Choices"]![0]!["ShiftDelta"]=5),("choice-copy",n=>L(n)["Choices"]!.AsArray().Add(L(n)["Choices"]![0]!.DeepClone()))})
            check(RepealEvidence(w with{After=edit(w.After,change)})==null,"142."+key);
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
           ("status",n=>L(n)["Status"]="Available"),("reversible",n=>L(n)["IsReversible"]=false),("blocked",n=>L(n)["CancelFailureFlags"]="Cost"),
           ("quote",n=>Book(n)["CancelCivicInfluenceCostExact"]=555),("funds",n=>Book(n)["CanAffordCancelCivic"]=false),
           ("choice",n=>L(n)["ActiveChoiceName"]="x"),("shift",n=>L(n)["Choices"]![0]!["ShiftDelta"]=0)})
            check(RepealEvidence(w with{Before=edit(w.Before,change)})==null,"142.before-"+key);
        check(RepealEvidence(w with{Primary=edit(receipt,n=>n["Succeeded"]=false)})==null &&
           RepealEvidence(w with{Primary=edit(receipt,n=>n["ActionType"]="other")})==null &&
           RepealEvidence(w with{Args=D(new{civic="other"})})==null && RepealEvidence(w with{Args=D(new{civic="Gov",extra=2})})==null,"142.primary");
        ActionWitness Limit(bool upper){
            int sign=upper?1:-1;
            J LimitView(bool before)=>edit(before?w.Before:w.After,n=>{
                n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(before?100:101);
                n["Meta"]!["EmpireGuid"]=53;
                var ax=A(n);ax["Value"]=sign*(before?6:10);
                ax["SectionIndex"]=before?1:0;ax["OrientationName"]=upper?"Right":"Left";
                ax["Sections"]=JsonSerializer.SerializeToNode(new[]{
                   new{Orientation="Left",SectionIndex=0,Minimum=-10,Maximum=-7},
                   new{Orientation="Left",SectionIndex=1,Minimum=-6,Maximum=-3},
                   new{Orientation="Middle",SectionIndex=0,Minimum=-2,Maximum=2},
                   new{Orientation="Right",SectionIndex=1,Minimum=3,Maximum=6},
                   new{Orientation="Right",SectionIndex=0,Minimum=7,Maximum=10}});
                L(n)["Choices"]![0]!["ShiftDelta"]=-5*sign;
            });
            return w with{Before=LimitView(true),After=LimitView(false)};
        }
        foreach(bool upper in new[]{false,true}){
            var j=Limit(upper);var found=RepealEvidence(j)??throw new InvalidDataException("Bounded civic");
            int sign=upper?1:-1;
            const string paid="Repeal quote 554 Influence, balance 11583.256 -> 11029.256, net decrease 554. ";
            string notice=$"Removed choice `Gov_Choice01`. LawAxis value {6*sign} -> {10*sign}. The observed value reached the displayed {(upper?"upper":"lower")} limit of {10*sign}. ";
            var expected=first+paid+notice+"Re-enact price "+quote;
            string name=upper?"upper":"lower";
            check(found.AtLimit && found.Removed==-5*sign && found.Later==10*sign && RepealDisclosure(expected,found)=="Match","203.axis."+name);
            check(RepealDisclosure(first+paid+"Re-enact price "+quote,found)=="BalanceOnlyWithoutAxis","203.axis-partial."+name);
            check(RepealDisclosure(expected.Replace(name,"incorrect"),found)=="Mismatch","203.axis-wrong."+name);
            foreach(var (key,change) in new (string,Action<JsonNode>)[]{
                ("different-limit",n=>A(n)["Sections"]![0]!["Minimum"]=-11),
                ("gap",n=>A(n)["Sections"]![1]!["Minimum"]=-5),
                ("swapped",n=>A(n)["SectionIndex"]=1),
                ("orientation",n=>A(n)["OrientationName"]="Middle"),
                ("same-time",n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(100)),
                ("different-empire",n=>n["Meta"]!["EmpireGuid"]=54),
                ("unknown-seed",n=>n["Meta"]!["WorldSeed"]=42),
                ("absent-section",n=>A(n).AsObject().Remove("Sections")),
                ("not-limit",n=>A(n)["Value"]=9*sign),
                ("duplicate",n=>A(n)["Sections"]!.AsArray().Add(A(n)["Sections"]![2]!.DeepClone()))})
                check(RepealEvidence(j with{After=edit(j.After,change)})==null,"203.axis-"+key+"."+name);
        }
        SimulationWitness Real(bool old){
            int frame=old?67:70;
            return new(148,1,frame,76,43,1000,D(new{Frame=frame+1,Seat=1,LawReadback=1,
                OwnLaws=new{Owner=1,Laws=new[]{new{Id="Gov",Status=old?"Enacted":"Available",Choice=old?"Gov_Choice01":""}},
                  Axes=new[]{new{Axis="LawAxis",Orientation="National",Value=old?-9:-4}}},
                Balances=new{Money=2500,Influence=old?11583256:11029256,InfluenceRate=30000,EconomyRate=5000,ResearchRate=8000}}),"test");
        }
        var a=Real(true);var b=Real(false);
        check(RepealTarget(w,a,b).State=="Match","142.readback");
        foreach(var (k,f) in new (string,Action<JsonNode>)[]{
            ("choice",n=>n["OwnLaws"]!["Laws"]![0]!["Choice"]="Choice"),("axis",n=>n["OwnLaws"]!["Axes"]![0]!["Value"]=-3),
            ("owner",n=>n["OwnLaws"]!["Owner"]=0),("law",n=>n["OwnLaws"]!["Laws"]![0]!["Status"]="Enacted"),("wrong-frame",n=>n["Frame"]=82),
            ("missing",n=>n.AsObject().Remove("LawReadback")),("cost",n=>n["Balances"]!["Influence"]=11029255),
            ("rate",n=>n["Balances"]!["EconomyRate"]=4999),("wrong-money",n=>n["Balances"]!["Money"]=2501)})
            check(RepealTarget(w,a,b with{Actual=edit(b.Actual,f)}).State!="Match","142.native-"+k);
    }
}
