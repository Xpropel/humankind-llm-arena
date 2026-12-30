using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void BuyoutCityShiftControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int sequence=0;
        void Test(bool ok)=>check(ok,"175.buyout.shift."+(++sequence));
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Frame(bool prior){
            var meta=new{EmpireIndex=1,Turn=7,GameId="G",LoadId="L",SandboxFrame=prior?80:83};
            var jobs=new[]{"Food","Industry","Money","Science"}.Select((n,i)=>new{WorkplaceType=n,MaxSlots=9,AssignedPopulation=i==0?4:0});
            object City(int id,string name,int pop,decimal food,decimal ind,decimal target)=>new{
                SettlementGuid=id,Name=name,Status="City",OwnerEmpireIndex=1,Population=pop,
                LiveMeasures=new{Growth=new{Net=food},ExactYields=new{Population=pop,Industry=ind,StabilityTarget=target}},
                Workplaces=jobs,UiInputs=new{AssignedPopulation=4},ConstructionQueue=Array.Empty<object>(),ObservedConstructionQueueLength=0};
            return Data(new{Meta=meta,Settlements=new[]{
                City(746,"Aster",3,prior?8.299m:4.195m,10m,80m),
                City(1025,"Brook",prior?5:4,prior?7.571m:11.508m,15m,prior?79:84)}});
        }
        const string header="  - *Affected City Shifts vs previous observation `[L2.4]`*: ";
        const string one="Aster: FoodNet `+8.299->+4.195/t`";
        const string two="Brook: Pop `5->4`, FoodNet `+7.571->+11.508/t`, StabTarget `79%->84%`";
        const string shifts=header+one+"; "+two;
        const string jobs="Jobs assigned/slots Food 4/9, Industry 0/9, Money 0/9, Science 0/9 | Queue empty.";
        const string recruit="SUCCESS: Native completion confirmed for LandUnit_Trial in settlement 1025 using Money. "+
            "Native payment 10 Money, 0 Influence. Completion payment 1 Population. Later cityId=1025 F83 | "+jobs+"\n"+
            "Own cityId=1025 F80 -> F83 | Treasury 20 -> 10 Money. Other changes may be included.\n- **Updated this turn** Money=10\n";
        const string project="SUCCESS: Native project completion confirmed for Extension_Trial via Part in settlement 1025. "+
            "Native payment 1 Population. Later cityId=1025 F83 | "+jobs+"\n";
        var before=Frame(true);var after=Frame(false);
        var cash=new CashPurchase("1025","11","LandUnit_Trial",false,null,10,0,20,10,before.P("Settlements")[1],after.P("Settlements")[1]);
        var r=new CashRecruit(cash,default,1,5,4,1,"7","8",0,0,0,0,default);
        var p=new PopulationProject("1025","10","Part","Extension_Trial",0,"9",1,5,4,10,1,10,1,cash.First,cash.Last);
        var w=new ActionWitness(7,1,0,3,83,"buyout_available_construction","OrderTrial",default,default,before,after,"",null);
        void Both(bool accepted,string line,ActionWitness? witness=null){
            var v=witness??w;
            Test(RecruitFeedback(v with{Body=recruit+line},r)==accepted);
            Test(ProjectBody(v with{Kind="buyout_construction",Body=project+line},p)==accepted);
        }
        Both(true,shifts);
        Both(true,shifts+"\r\n");
        Both(false,shifts.Replace("Aster","Brook"));
        Both(false,header+two+"; "+one);
        Both(false,header+two);
        Both(false,header+one);
        Both(false,shifts+"; "+one);
        Both(false,shifts+"; "+two);
        Both(false,shifts+"\n"+shifts);
        Both(false,shifts+"\n"+header+two);
        Both(false,shifts+"\nPop `5->3`");
        Both(false,shifts+"\nFoodNet `+9.9->+2.0/t`");
        Both(false,shifts+"\nInd `10.0->11.0/t`");
        Both(false,shifts+"\nStabTarget `89%->79%`");
        Both(false,shifts+"; Other: Pop `5->4`");
        Both(false,shifts+", StabTarget `79%->84%`");
        Both(false,shifts+", Ind `15.0->15.0/t`");
        Both(false,shifts+" extra");
        Both(false,shifts.Replace(", FoodNet `+7.571->+11.508/t`",""));
        Both(false,shifts.Replace(", StabTarget `79%->84%`",""));
        Both(false,shifts.Replace("Aster: ","Aster: Pop `3->2`, "));
        Both(false,shifts.Replace("Brook: Pop `5->4`, ","Brook: "));
        Both(false,shifts.Replace("Pop `5->4`, FoodNet `+7.571->+11.508/t`","FoodNet `+7.571->+11.508/t`, Pop `5->4`"));
        foreach(string sep in new[]{";",";  "," | ",", ","； ","; \n",";\t","; \u200b","; ; ",";\u00a0","; \r",";\u2028","; \u2029"})
            Both(false,shifts.Replace("; ",sep));
        foreach((string from,string to) in new[]{
            ("8.299","8.298"),("4.195","4.194"),("7.571","7.572"),("11.508","11.506"),
            ("5->4","5->3"),("5->4","4->5"),("5->4","5.0->4.0"),("79%","79"),("84%","83%"),
            ("+8.299","8.299"),("+4.195","-4.195"),("+7.571","+7.5710"),("+11.508","+1.1508E1"),
            ("FoodNet","Food"),("/t",""),("Pop `","Pop  `"),("L2.4","L2.3"),("Shifts","Shift"),
            ("Brook","Aster"),("Brook","brook"),("Aster","Ghost"),("Aster: ","Aster : "),("->","→")})
            Both(false,shifts.Replace(from,to));
        JsonNode A(JsonNode x)=>x["Settlements"]![0]!;
        JsonNode B(JsonNode x)=>x["Settlements"]![1]!;
        ActionWitness Edit(Action<JsonNode> left,Action<JsonNode> right)=>w with{Before=edit(before,left),After=edit(after,right)};
        foreach(Action<JsonNode> tamper in new Action<JsonNode>[]{
            x=>x["Meta"]!["Turn"]=8,x=>x["Meta"]!["EmpireIndex"]=2,x=>x["Meta"]!["GameId"]="H",x=>x["Meta"]!["LoadId"]="M",
            x=>x["Meta"]!["SandboxFrame"]=-1,x=>A(x)["OwnerEmpireIndex"]=2,x=>B(x)["OwnerEmpireIndex"]=2,
            x=>A(x)["Status"]="Outpost",x=>B(x)["Status"]="Outpost",x=>A(x)["SettlementGuid"]=1025,
            x=>A(x)["SettlementGuid"]=0,x=>B(x)["SettlementGuid"]=0,x=>A(x)["SettlementGuid"]=-746,
            x=>A(x)["SettlementGuid"]=746.5m,x=>A(x)["SettlementGuid"]="746",x=>B(x)["SettlementGuid"]="1025",
            x=>A(x)["Name"]="Brook",x=>B(x)["Name"]="Aster",x=>A(x)["Name"]="brook",x=>A(x)["Name"]="",
            x=>A(x)["Name"]="Aster; Brook",x=>B(x)["Name"]="Brook: Pop `5->4`",x=>B(x)["Name"]="Brook\n",
            x=>x["Settlements"]!.AsArray().Add(B(x).DeepClone()),x=>x["Settlements"]!.AsArray().RemoveAt(1),
            x=>A(x)["LiveMeasures"]!["Growth"]!["Net"]=0,x=>B(x)["LiveMeasures"]!["Growth"]!["Net"]=0,
            x=>A(x)["LiveMeasures"]!["Growth"]!["Net"]=null,x=>B(x)["LiveMeasures"]!["Growth"]!["Net"]="+7.571",
            x=>B(x)["LiveMeasures"]!["ExactYields"]!["Population"]=6,x=>B(x)["LiveMeasures"]!["ExactYields"]!["Population"]=null,
            x=>B(x)["LiveMeasures"]!["ExactYields"]!["StabilityTarget"]=70,x=>A(x)["LiveMeasures"]!["ExactYields"]!["Industry"]=12,
            x=>B(x)["LiveMeasures"]!["ExactYields"]!["Industry"]=10,
            x=>{A(x)["SettlementGuid"]=1025;B(x)["SettlementGuid"]=746;},
            x=>{A(x)["Name"]="Brook";B(x)["Name"]="Aster";}}){
            Both(false,shifts,Edit(tamper,_=>{}));Both(false,shifts,Edit(_=>{},tamper));
        }
        Both(false,shifts,Edit(x=>A(x)["LiveMeasures"]!["Growth"]!["Net"]=8.2991m,_=>{}));
        Both(false,shifts,Edit(x=>A(x)["SettlementGuid"]=0,x=>A(x)["SettlementGuid"]=0));
        Both(false,shifts,Edit(x=>A(x)["Name"]="Brook",x=>A(x)["Name"]="Brook"));
        Both(false,shifts,Edit(x=>A(x)["SettlementGuid"]=1025,x=>A(x)["SettlementGuid"]=1025));
        Both(false,shifts,Edit(x=>x["Meta"]!["EmpireIndex"]=2,x=>x["Meta"]!["EmpireIndex"]=2));
        void Swap(JsonNode x){
            var towns=x["Settlements"]!.AsArray();
            var old=towns[0]!.DeepClone();towns.RemoveAt(0);towns.Add(old);
        }
        Both(true,shifts,Edit(Swap,_=>{}));
        Both(true,header+two+"; "+one,Edit(_=>{},Swap));
        Both(false,shifts,Edit(_=>{},Swap));
        var industry=Edit(_=>{},x=>A(x)["LiveMeasures"]!["ExactYields"]!["Industry"]=12.125m);
        string ind=shifts.Replace(one,one+", Ind `10.0->12.125/t`");
        Both(true,ind,industry);
        Both(false,ind.Replace("10.0->","10->"),industry);
        Both(false,ind.Replace("12.125/t","12.126/t"),industry);
        var loss=Edit(x=>A(x)["LiveMeasures"]!["Growth"]!["Net"]=-1m,x=>A(x)["LiveMeasures"]!["Growth"]!["Net"]=0m);
        Both(true,shifts.Replace("+8.299->+4.195","-1.0->0.0"),loss);
        Both(false,shifts.Replace("+8.299->+4.195","-1.0->+0.0"),loss);
        var pop=Edit(_=>{},x=>{A(x)["Population"]=2;A(x)["LiveMeasures"]!["ExactYields"]!["Population"]=2;});
        Both(true,shifts.Replace("Aster: ","Aster: Pop `3->2`, "),pop);
        Both(false,shifts,pop);
        var quote=Edit(x=>A(x)["Name"]="New Town",x=>A(x)["Name"]="New Town");
        Both(true,shifts.Replace("Aster","\"New Town\""),quote);
        Both(false,shifts.Replace("Aster","New Town"),quote);
        Both(false,shifts.Replace("Aster","\"New Town\" / English=\"Other\""),quote);
        Test(!RecruitFeedback(w with{Body=recruit.Replace("Money=10","Money=11")+shifts},r));
        Test(!ProjectBody(w with{Body=project.Replace("payment 1","payment 2")+shifts},p));
        Test(!ProjectBody(w with{Body=project+" | Queue 1 -> 0 next=empty\n"+shifts},p));
        Test(!ProjectBody(w with{Body=project+"Project district invalid\n"+shifts},p));
        Test(!RecruitFeedback(w with{Body=recruit+shifts},r with{After=3}));
        Test(!ProjectBody(w with{Body=project+shifts},p with{Before=6}));
        Test(!BuyoutCityShifts(w with{Body=shifts},"746",5,4));
        Test(!BuyoutCityShifts(w with{Body=shifts},"01025",5,4));
        Test(!BuyoutCityShifts(w with{Body=shifts},"1025",4,5));
        // Numeric JSON ids must be whole, positive and unambiguous even when duplicated values agree.
        J ChangeRaw(J v,string key,string replacement){
            string raw=v.GetRawText();
            if(!raw.Contains(key,StringComparison.Ordinal))throw new InvalidDataException();
            return Parse(raw.Replace(key,replacement));
        }
        foreach((string key,string forged) in new[]{
            ("\"SettlementGuid\":746","\"SettlementGuid\":746,\"SettlementGuid\":746"),
            ("\"SettlementGuid\":746","\"SettlementGuid\":1026,\"SettlementGuid\":746"),
            ("\"SettlementGuid\":746","\"SettlementGuid\":746.0"),
            ("\"SettlementGuid\":746","\"SettlementGuid\":746e0"),
            ("\"SettlementGuid\":746","\"SettlementGuid\":18446744073709551616"),
            ("\"Name\":\"Aster\"","\"Name\":\"Other\",\"Name\":\"Aster\""),
            ("\"Net\":8.299","\"Net\":4.195,\"Net\":8.299")})
            Both(false,shifts,w with{Before=ChangeRaw(before,key,forged)});
        Both(false,shifts,w with{After=ChangeRaw(after,"\"Population\":4","\"Population\":5,\"Population\":4")});
        Both(false,shifts,Edit(x=>A(x)["Name"]="Aster；Brook",x=>A(x)["Name"]="Aster；Brook"));
        Both(false,shifts,Edit(x=>A(x)["Name"]="Aster：Brook",x=>A(x)["Name"]="Aster：Brook"));
        Both(false,shifts,Edit(x=>A(x)["Name"]="Aster\u202e",x=>A(x)["Name"]="Aster\u202e"));
        Both(false,shifts,Edit(x=>A(x)["Name"]="Aster\t",x=>A(x)["Name"]="Aster\t"));
        var zh=Edit(x=>A(x)["Name"]="柳城",x=>A(x)["Name"]="柳城");
        Both(true,shifts.Replace("Aster","\"柳城\""),zh);
        Both(false,shifts.Replace("Aster","柳城"),zh);
        // A legacy scalar is not independently sufficient when an exact changed reading is absent.
        void Legacy(JsonNode x,decimal value){
            A(x)["GrowthNet"]=value;
            A(x)["LiveMeasures"]!["Growth"]!["Net"]=null;
        }
        Both(false,shifts,Edit(x=>Legacy(x,8.299m),x=>Legacy(x,4.195m)));
        var historical=Edit(x=>A(x)["GrowthNet"]=123m,x=>A(x)["GrowthNet"]=456m);
        Both(true,shifts,historical);
        Both(false,shifts.Replace("+8.299->+4.195","+123.0->+456.0"),historical);
        var original=System.Globalization.CultureInfo.CurrentCulture;
        try{
            System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            Both(true,shifts);
            Both(false,shifts.Replace("+8.299","+8,299"));
        }finally{System.Globalization.CultureInfo.CurrentCulture=original;}
    }
}
