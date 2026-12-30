using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void CivicControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Frame(bool post){
            var list=new[]{new{ChoiceIndex=7,Name="Choice",ShiftAxis="Social",ShiftDelta=-3},
                new{ChoiceIndex=0,Name="Other",ShiftAxis="Social",ShiftDelta=3}};
            var law=new{DefinitionName="Gov",Status=post?"Enacted":"Available",ActiveChoiceName=post?"Choice":"",
                LocalizedActiveChoiceName=post?"Sample":"",CanEnactNow=!post,ActivateFailureFlags=post?"MustBeAvailable":"None",Choices=list};
            var axis=new{AxisName="Social",LocalizedAxisName="Social",OrientationName=post?"Conservative":"Moderate",
                Value=post?-3:0,IsActive=true};
            return Data(new{Meta=new{EmpireIndex=2,GameId="g",LoadId="l",BridgeVersion="0.6.20",Turn=9,IsAlive=true,
                    SandboxFrame=post?78:75,SeatObservationSequence=post?40:39},UnavailableSections=Array.Empty<string>(),
                CultureAndCivics=new{CanAffordEnactCivic=true,EnactCivicInfluenceCostExact=post?5:4,
                    Civics=new[]{law},IdeologicalAxes=new[]{axis}},Economy=new{InfluenceStockExact=post?24:28,InfluenceNetExact=post?28:23,
                    MoneyNetExact=6.25m,ResearchNetExact=12}});
        }
        J t=Data(new{ActionType="activate_civic",ActionId="a",OrderType="OrderActivateCivic",Succeeded=true,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(9,2,1,6,78,"activate_civic","OrderActivateCivic",Data(new{civicName="Gov",choiceIndex="7"}),
            Data(new{civic="Gov",choice=7}),Frame(false),Frame(true),"",null){Primary=t};
        string text="SUCCESS: Enacted `Gov` => **Sample (`Choice`)**! | Net Influence change=`-4`, Remaining Influence=`24`, NextCivicEnactCost=`5` Inf (CanAffordAnother=`True`) | IdeologyShift=[Previous value=0 -> Social value=-3, orientation=Conservative [-6..-3]]";
        string terms=" | Selected choiceIndex=7, pre-order quote 4 Influence, balance 28 -> 24. Quote agrees with the net decrease.";
        CivicClockControls(check,edit);
        var actual=ChosenLaw(w);
        check(actual is {Id:"Gov",Index:7,Choice:"Choice",End:24,Next:5,Later:-3} &&
            LawDelivery(text,actual) && LawDelivery(text+terms,actual),"53.bound");
        if(actual==null)throw new InvalidDataException("missing law");
        // A second line must be the exact, independently reconstructed score delta.
        J Progress(bool post)=>Data(new{EraAndCulture=new{CurrentEraIndex=3,EraStarsEarned=9,EraStarsRequired=7,
            EraStars=new[]{new{DefinitionName="Fame_EraStar_Builder",LocalizedName="Builder Stars",
                Orientation="Builder",UnlockedLevel=2,MaxLevel=3,CurrentScoreExact=post?77m:76m,NextThresholdExact=86m}}}});
        var scorePair=w with{Before=Progress(false),After=Progress(true),ExactReceiver=12};
        var transfer=Data(new{ProviderCallSequence=11,Delivery=new{OrderText=new{Schema=1}}});
        string notice="\n- **[ERA STAR PROGRESS]**: Builder Stars `76 -> 77/86` (need `+9` L2/3) | EraStars=`9/7` (live anytime via `view_panel(tab=\"cultures\")`).";
        string main=text+terms,packet=main+notice;
        check(ReadCivicMain(scorePair,transfer,packet)==main && ReadCivicMain(scorePair,transfer,main)==main,
            "268.civic-star-bound");
        int testNo=0;
        foreach(var other in new[]{packet.Replace("76 ->","77 ->"),packet.Replace("/86","/85"),packet.Replace("+9","+8"),
                 packet.Replace("L2/3","L3/3"),packet.Replace("9/7","8/7"),packet.Replace("Builder Stars","Builder"),
                 packet.Replace("cultures","civics"),packet+" ",packet+notice,packet.Replace("\n","\r\n"),
                 packet+main,packet[..^1],main+"\nSUCCESS: "+main,main+"\nERROR",main+"\n",main+"\n "+notice,
                 main+" [ERA STAR PROGRESS]"+notice,main+"\u2028"+notice})
            check(ReadCivicMain(scorePair,transfer,other)==null,"268.civic-star-text-"+testNo++);
        foreach(var peer in new[]{scorePair with{Delivery="LastBatch"},scorePair with{ExactReceiver=11},
                scorePair with{Before=scorePair.After},scorePair with{After=scorePair.Before},
                scorePair with{After=edit(scorePair.After,n=>n["EraAndCulture"]!["EraStarsEarned"]=10)},
                scorePair with{After=edit(scorePair.After,n=>n["EraAndCulture"]!["EraStars"]![0]!["UnlockedLevel"]=3)},
                scorePair with{Before=edit(scorePair.Before,n=>n["EraAndCulture"]!["EraStars"]![0]!["CurrentScoreExact"]=null)}})
            check(ReadCivicMain(peer,transfer,packet)==null,"268.civic-star-state-"+testNo++);
        check(ReadCivicMain(scorePair,Data(new{ProviderCallSequence=11}),packet)==null &&
            ReadCivicMain(scorePair,Data(new{Delivery=new{OrderText=new{Schema=1}}}),packet)==null,
            "268.civic-star-framing");

        static JsonNode Law(JsonNode n)=>n["CultureAndCivics"]!["Civics"]![0]!;
        static JsonNode Axis(JsonNode n)=>n["CultureAndCivics"]!["IdeologicalAxes"]![0]!;
        foreach(var (id,mut) in new (string,Action<JsonNode>)[]{
            ("load",n=>n["Meta"]!["LoadId"]="other"),("clock",n=>n["Meta"]!["SeatObservationSequence"]=39),
            ("seat",n=>n["Meta"]!["EmpireIndex"]=1),("changed",n=>Law(n)["ActiveChoiceName"]="Other"),
            ("status",n=>Law(n)["Status"]="Available"),("dupid",n=>Law(n)["Choices"]![1]!["ChoiceIndex"]=7),
            ("name",n=>Law(n)["Choices"]![1]!["Name"]="choice"),("axis",n=>Axis(n)["AxisName"]="Other"),
            ("prior",n=>Axis(n)["Value"]=0),("value",n=>Axis(n).AsObject().Remove("Value")),
            ("balance",n=>n["Economy"]!["InfluenceStockExact"]=25),
            ("price",n=>n["CultureAndCivics"]!.AsObject().Remove("EnactCivicInfluenceCostExact"))})
            check(ChosenLaw(w with{After=edit(w.After,mut)})==null,"53.post-"+id);
        foreach(var (id,mut) in new (string,Action<JsonNode>)[]{
            ("id",n=>Law(n)["Choices"]![1]!["ChoiceIndex"]=7),("active",n=>Law(n)["ActiveChoiceName"]="Choice"),
            ("delta",n=>Law(n)["Choices"]![0]!["ShiftDelta"]=3),("missing",n=>Law(n).AsObject().Remove("Choices")),
            ("forbidden",n=>Law(n)["CanEnactNow"]=false),("preview",n=>n["CultureAndCivics"]!["EnactCivicInfluenceCostExact"]=3)})
            check(ChosenLaw(w with{Before=edit(w.Before,mut)})==null,"53.pre-"+id);
        check(ChosenLaw(w with{Parameters=edit(w.Parameters,n=>n.AsObject().Remove("choiceIndex"))})==null &&
            ChosenLaw(w with{Args=edit(w.Args,n=>n["choice"]=0)})==null &&
            ChosenLaw(w with{Primary=edit(t,n=>n["Succeeded"]=false)})==null,"53.command");
        check(ChosenLaw(w with{After=edit(w.After,n=>Law(n)["Choices"]=new JsonArray())})!=null,"53.closed-menu");
        foreach(string part in new[]{"`Choice`","`-4`","`24`","`5`","value=-3","Conservative","Selected choiceIndex=7","balance 28","quote 4"})
            check(!LawDelivery((text+terms).Replace(part,"?"),actual),"53.body-"+part);
        SimulationWitness Physical(bool post){
            int f=post?78:75;
            return new(9,2,f,76,43,1000,Data(new{Frame=f+1,Seat=2,LawReadback=1,
                OwnLaws=new{Owner=2,Laws=new[]{new{Id="Gov",Status=post?"Enacted":"Available",Choice=post?"Choice":""}},
                    Axes=new[]{new{Axis="Social",Orientation=post?"Conservative":"Moderate",Value=post?-3:0}}},
                Balances=new{Influence=post?24000:28000,InfluenceRate=post?28000:23000,ResearchRate=12000,EconomyRate=6250}}),"test");
        }
        var l=Physical(false);var r=Physical(true);
        check(LawTarget(w,l,r).State=="Match" &&
            LawTarget(w,l,r with{Actual=edit(r.Actual,n=>n.AsObject().Remove("LawReadback"))}).State=="ContextOnly","53.proof");
        foreach(var (k,change) in new (string,Action<JsonNode>)[]{
            ("choice",n=>n["OwnLaws"]!["Laws"]![0]!["Choice"]="Other"),("axis",n=>n["OwnLaws"]!["Axes"]![0]!["Value"]=3),
            ("rate",n=>n["Balances"]!["InfluenceRate"]=23000),("cost",n=>n["Balances"]!["Influence"]=14000)})
            check(LawTarget(w,l,r with{Actual=edit(r.Actual,change)}).State=="Mismatch","53.physical-"+k);
        // The order can enact and charge the law even when the selected axis
        // has reached its limit. Do not give a missing explanation delivery credit.
        J Fixed(J value,bool enacted,int sign)=>edit(value,n=>{
            var meta=n["Meta"]!;
            meta["CapturedAtUtc"]=enacted?"2026-01-01T00:00:02Z":"2026-01-01T00:00:01Z";
            var a=Axis(n);
            a["Value"]=10*sign;a["SectionIndex"]=0;
            a["OrientationName"]=sign<0?"Low":"High";
            a["Sections"]=JsonSerializer.SerializeToNode(new[]{
                new{Minimum=-10,Maximum=-1,Orientation="Low",SectionIndex=0},
                new{Minimum=0,Maximum=0,Orientation="Center",SectionIndex=0},
                new{Minimum=1,Maximum=10,Orientation="High",SectionIndex=0}});
            Law(n)["Choices"]![0]!["ShiftDelta"]=3*sign;
            n["Economy"]!["FixedPointScale"]=1000;
            n["Economy"]!["InfluenceStockRaw"]=enacted?24000:28000;
        });
        foreach(int sign in new[]{-1,1}){
            string tag=sign<0?"low":"high";
            var x=w with{Before=Fixed(w.Before,false,sign),After=Fixed(w.After,true,sign),
                Primary=edit(w.Primary,n=>n["OutcomeKind"]=1)};
            var same=ReadCivicExecution(x,out bool limit);
            if(same==null)throw new InvalidDataException("missing stationary limit "+tag);
            check(limit && ChosenLaw(x)==null && same.LimitNotice!="" &&
                same.LimitNotice.Contains(sign<0?"lower limit -10":"upper limit 10") &&
                same.LimitNotice.Contains(sign<0?"shift -3":"shift +3"),"267.law-"+tag);
            var receipt=text.Split(" | IdeologyShift=")[0]+same.LimitNotice+terms;
            check(LawDelivery(receipt,same) && !LawDelivery(text.Split(" | IdeologyShift=")[0]+terms,same),
                "267.law-notice-"+tag);
            string[] parts={"observed change 0","Selected shift","stayed at","limit ","choiceIndex=7","balance 28","quote 4"};
            for(int i=0;i<parts.Length;i++)
                check(!LawDelivery(receipt.Replace(parts[i],"?"),same),"267.law-text-"+tag+"-"+i);
            check(!LawDelivery(receipt+same.LimitNotice,same) && !LawDelivery(receipt+terms,same) &&
                !LawDelivery(receipt.Replace(same.LimitNotice," | IdeologyShift=conflict"+same.LimitNotice),same),
                "267.law-extra-"+tag);
            SimulationWitness AtLimit(SimulationWitness sample)=>sample with {Actual=edit(sample.Actual,n=>{
                var a=n["OwnLaws"]!["Axes"]![0]!;a["Value"]=10*sign;a["Orientation"]=sign<0?"Low":"High";})};
            var pre=AtLimit(l);var post=AtLimit(r);
            var verdict=LawTarget(x,pre,post);
            check(verdict.State=="Match" && verdict.Evidence=="CivicAndBalancesAtUnchangedLimit","267.law-native-"+tag);
            foreach(var (what,mutate) in new (string,Action<JsonNode>)[]{
                ("shift",n=>Law(n)["Choices"]![0]!["ShiftDelta"]=sign*-3),
                ("alt",n=>Law(n)["Choices"]![1]!["ShiftAxis"]="Other"),
                ("axis-gap",n=>Axis(n)["Sections"]![1]!["Minimum"]=1),
                ("price",n=>n["Economy"]!["InfluenceStockRaw"]=0),
                ("orientation",n=>Axis(n)["OrientationName"]="Center"),
                ("clock",n=>n["Meta"]!["CapturedAtUtc"]="2026-01-01T00:00:01Z"),
                ("missing",n=>Axis(n).AsObject().Remove("Sections")),
                ("repeated",n=>Axis(n)["Sections"]![1]!["Orientation"]="Low")})
                check(ReadCivicExecution(x with{After=edit(x.After,mutate)},out _)==null,"267.law-reject-"+tag+what);
            foreach(var (at,difference) in new[]{(9,3),(10,-1),(10,0),(10,21)}){
                J Change(J original)=>edit(original,n=>{
                    Axis(n)["Value"]=at*sign;Law(n)["Choices"]![0]!["ShiftDelta"]=difference*sign;
                });
                check(ReadCivicExecution(x with{Before=Change(x.Before),After=Change(x.After)},out _)==null,
                    "267.law-nonlimit-"+tag+difference);
            }
            foreach(var (what,mutation) in new (string,Action<JsonNode>)[]{
                ("funds",n=>n["Balances"]!["Influence"]=24001),
                ("axis",n=>n["OwnLaws"]!["Axes"]![0]!["Value"]=sign*9),
                ("choice",n=>n["OwnLaws"]!["Laws"]![0]!["Choice"]="Other"),
                ("book",n=>n.AsObject().Remove("LawReadback"))})
                check(LawTarget(x,pre,post with{Actual=edit(post.Actual,mutation)}).State!="Match",
                    "267.law-counterexample-"+tag+what);
        }
    }
}
