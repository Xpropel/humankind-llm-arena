using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DefinitionReceiptControls(Action<bool,string> check)
    {
        int n=0;
        void Q(bool ok)=>check(ok,"definition receipt "+(++n));
        ChoiceEffectControls(check);
        const string desc="## Definition Inspection (READ-ONLY, no order dispatched)";
        const string view="- Viewer=E2 | Turn=19 | Source=`Engine` | Lines=3";
        const string mark="[Definition page 1/1]";
        const string scope="- Own settlement contextCityId=736 | E2 T19 | Input F72 | Definition F73. Context only. Availability, placement and yield changes are not confirmed.";
        const string key="District_Test";
        const string standard="constructible:"+key;
        const string obj="- Type=`constructible` | Definition=`District_Test` | Localized=`Workshop`";
        const string plain=mark+"\n"+desc+"\n"+obj+"\n"+view+"\n### Effect\nValue";
        const string rich=mark+"\n"+scope+"\n"+desc+"\n"+obj+"\n"+view+"\n### Effect\nValue";
        const string args="""{"definitionType":"constructible","definitionName":"District_Test","contextCityId":"736"}""";
        const string bare="""{"definitionType":"constructible","definitionName":"District_Test"}""";
        var date=DateTimeOffset.UnixEpoch.AddDays(4);
        J Receipt(string text=rich,string a=args,string target=standard,int f=72,int after=72,int o=54,int obs=54,int delta=0,
             string name="inspect_definition",string err="",bool ok=true,int sent=0,int verified=0,int r=3,int seat=2,int turn=19,
             int schema=1,int add=0,string? supplied=null)=>
           JsonSerializer.SerializeToElement(new{ToolName=name,ArgumentsJson=a,TargetKey=target,ErrorCode=err,Succeeded=ok,
             EmpireIndex=seat,Turn=turn,Round=r,OrderRows=sent,VerifiedActions=verified,ProviderCallSequence=6,
             Delivery=new{Schema=schema,InputFrame=f,ReturnedFrame=after,InputObservation=o,ReturnedObservation=obs,
               InputCapturedAtUtc=date,ReturnedCapturedAtUtc=date.AddSeconds(delta),BodyChars=text.Length+add,
               BodySha256=Digest(supplied??text)}});
        DefinitionResult Read(string s=rich,string a=args,string target=standard)=>IdentifyDefinition(Receipt(s,a,target),s);
        Q(Read()==new DefinitionResult("constructible","ExactHeader","ReportedCity"));
        Q(Read(plain)==new DefinitionResult("constructible","ExactHeader","CityNotReported"));
        Q(Read(plain,bare)==new DefinitionResult("constructible","ExactHeader","NotRequested"));
        Q(Read(rich.Replace("\n","\r\n"))==Read());
        Q(Read(rich.Replace(mark,"[Definition page 1/2 | next page=2]")).MorePages);
        Q(Read(rich.Replace("F73.","F72."))==Read());
        Q(Read(rich.Replace("F73.","F71.")).Scope=="CityConflict");
        Q(Read(rich.Replace("736","735")).Scope=="CityConflict");
        Q(Read(rich.Replace("F72","F71")).Scope=="CityConflict");
        Q(Read(rich.Replace("E2 T","E3 T")).Scope=="CityConflict");
        Q(Read(rich.Replace("T19 |","T18 |")).Scope=="CityConflict");
        foreach(var j in new[]{Receipt(after:73),Receipt(o:0),Receipt(obs:53),Receipt(o:0,obs:0),Receipt(f:-1,after:-1),
            Receipt(delta:-1),Receipt(name:"view_panel"),Receipt(err:"DefinitionNotFound"),Receipt(ok:false),Receipt(sent:1),
            Receipt(verified:1),Receipt(r:0),Receipt(seat:-1),Receipt(turn:-1),Receipt(schema:2),Receipt(add:1),
            Receipt(add:-1),Receipt(supplied:plain)})Q(IdentifyDefinition(j,rich).Object=="Unbound");
        foreach(var alt in new[]{"",plain,rich+" extra",rich+"\n",scope,rich[..^1]})Q(IdentifyDefinition(Receipt(),alt).Object=="Unbound");
        foreach(var wrong in new[]{"",bare,"{}","{","null","[]",args.Replace("736","0"),args.Replace("736","0736"),
            args.Replace("736","-1"),args.Replace("736","7 36"),args.Replace("736","7360"),args.Replace("736","7.36"),
            args.Replace("736","9223372036854775809"),args.Replace("736",""),args.Replace("736"," 736"),args.Replace("District_Test","Other"),
            args.Replace("constructible","unit"),args.Replace("736","７３６"),args.Replace("\"736\"","null"),
            args.Replace("}",",\"contextCityId\":\"736\"}"),args.Replace("}",",\"page\":2}"),
            args.Replace("}",",\"choiceName\":\"A\"}"),args.Replace("}",",\"extra\":true}"),
            args.Replace("}",",\"contextUnitId\":123}"),args.Replace("}",",\"page\":null}")})Q(Read(rich,wrong).Object!="ExactHeader");
        foreach(var alt in new[]{"",rich.Replace("F73.","F070."),rich+"\r\n"+obj,rich+"\n"+view,rich+"\n"+scope,
            rich+"\n"+desc,rich+"\n"+mark,rich+"\nEra Star rule X",rich+"\nPublic objective formula X",
            rich.Replace("E2 |","E3 |"),rich.Replace("Turn=19","Turn=9"),rich.Replace("Engine","Humanizer"),rich.Replace("District_Test","DISTRICT_TEST"),
            rich.Replace("Lines=3","Lines=3 | Source=`Cache`"),rich.Replace("Localized=","Choice="),rich.Replace("Localized=","Type="),
            rich.Replace("Localized=","Definition="),rich.Replace("constructible","era"),rich.Replace("1/1","1/2"),
            rich.Replace("1/1","1/1 | next page=2"),rich.Replace("1/1","2/2"),rich.Replace("F73.","F2147483648."),
            rich.Replace("confirmed.","confirmed!"),rich.Replace("F73.","F-73."),rich+"\0",rich+"\r"})Q(Read(alt).Object!="ExactHeader");
        Q(Read(rich,args,standard+"1").Object=="Conflict");

        const string civic="""{"definitionType":"civic","definitionName":"Law","choiceName":"Law_A"}""";
        string law=plain.Replace(obj,"- Type=`civic` | Definition=`Law` | Choice=`Law_A`");
        Q(Read(law,civic,"civic:Law").Object=="ExactChoice");
        foreach(var fake in new[]{law.Replace("Law_A","Law_B"),law.Replace(" | Choice=`Law_A`",""),law+"\n"+obj,
           law.Replace("Law_A`","Law_A` | Choice=`Law_A`")})Q(Read(fake,civic,"civic:Law").Object!="ExactChoice");
        const string option=" | Civic title=`Council` | Option=`Free cities` | `choice=0` (identifier only)";
        string number=law.Replace("Choice=`Law_A`","Choice=`Law_A`"+option);
        Q(Read(number,civic,"civic:Law").Object=="ExactChoice");
        Q(Read(number.Replace("choice=0","choice=1"),civic,"civic:Law").Object=="ExactChoice");
        foreach(string err in new[]{"Choice=0","choice=01","choice=-1","choice=1` | `choice=0","choice=1` | Choice=`Law_B","choice=1 ", "choice=Ⅲ"})
            Q(Read(number.Replace("choice=0",err),civic,"civic:Law").Object=="Conflict");
        Q(Read(law.Replace("Choice=`Law_A`","Choice=`Law_A` | Arbitrary=1"),civic,"civic:Law").Object=="Conflict");
        Q(Read(plain.Replace("Localized=`Workshop`","Localized=`Workshop`"+option),bare).Object=="Conflict");
        const string resource="""{"definitionType":"resource","definitionName":"Resource12"}""";
        string res=plain.Replace(obj,"- Type=`resource` | Definition=`Luxury12`");
        Q(Read(res,resource,"resource:Luxury12").Object=="CanonicalHeaderOnly");
        Q(Read(res,resource,"resource:Resource12").Object=="Conflict");
        Q(Read(res,resource,"resource:Luxury11").Object=="Conflict");
        Q(Read(res,resource.Replace("Resource12","Foo"),"resource:Luxury12").Object=="OtherName");
        Q(Read(res,resource.Replace("Resource12","Luxury12"),"resource:Luxury12").Object=="ExactHeader");

        DefinitionEraReceiptControls(Read,Q);
        J Call(int seq=8,int r=4,int i=4,int e=2,int t=19,int ph=1,string sub="Interactive",long? code=null)=>JsonSerializer.SerializeToElement(new{
            CallSequence=seq,Round=r,CallIndexWithinTurn=i,EmpireIndex=e,Turn=t,SubPhaseIndex=ph,SubPhase=code??ph,PhaseKind=sub});
        var c=Call(6,3,3);
        Q(DefNext(c,Call(),Receipt(),true,true,true));
        foreach(var wrong in new[]{Call(6),Call(5),Call(i:3),Call(i:5),Call(r:3),Call(r:5),Call(e:1),Call(t:18),Call(ph:2),Call(sub:"Battle")})
            Q(!DefNext(c,wrong,Receipt(),true,true,true));
        foreach(var wrong in new[]{Receipt(r:2),Receipt(seat:3),Receipt(turn:20)})Q(!DefNext(c,Call(),wrong,true,true,true));
        for(int i=0;i<7;i++)Q(!DefNext(c,Call(),Receipt(),(i&1)!=0,(i&2)!=0,(i&4)!=0));
        Q(!DefNext(c,Call(code:2),Receipt(),true,true,true));
        Q(!DefNext(c,Call(sub:"WakeUp"),Receipt(),true,true,true));
        Q(!DefNext(Call(6,3,3,code:2),Call(code:2),Receipt(),true,true,true));
        Q(DefNext(Call(6,3,3,ph:2,sub:"WakeUp"),Call(ph:2,sub:"WakeUp"),Receipt(),true,true,true));
        Q(Read(rich.Replace("Source=`Engine`","Source=`Other`")).Scope=="CityConflict");
        Q(Read(rich.Replace(key,"Other"),args,"constructible:Other").Scope=="CityConflict");
        Q(Read(rich,args.Replace("}",",\"page\":1e0}")).Object!="ExactHeader");
        Q(Read(rich+"\n "+obj).Object!="ExactHeader");
        string cap=args.Replace("}",",\"maxLines\":1}");
        string small="[Definition page 1/6 | next page=2] "+scope+"\n"+desc;
        Q(Read(small,cap)==new DefinitionResult("constructible","HeaderFragment","CityLabelOnly",true));
        string second="[Definition page 2/6 | next page=3] "+scope+"\n"+obj;
        Q(Read(second,cap.Replace("}",",\"page\":2}"))==new DefinitionResult("constructible","TypeFragment","CityLabelOnly",true));
        Q(Read(second,cap).Scope!="CityLabelOnly");
        string panel=small.Replace("Definition F73","Source=own panel").Replace(desc,"National project family "+key+" | E2 T19 frame 72");
        Q(Read(panel,cap)==new DefinitionResult("constructible","PanelFamilyHeader","ReportedPanelCity",true));
        Q(Read(panel.Replace("frame 72","frame 73"),cap).Object=="Conflict");
        Q(Read(panel.Replace("Source=own panel","Definition F73"),cap).Object=="Conflict");
        Q(Read(rich.Replace("Definition F73","Source=own panel")).Object=="Conflict");
        // Two displayed options, each with its own native line count. A condition heading
        // and the notes/requirements groups do not spend that count.
        const string civicArg="""{"definitionType":"civic","definitionName":"Civic_Test"}""";
        const string civicTarget="civic:Civic_Test";
        const string group="Definition — Effects (civic choice, viewer-scoped)";
        const string head=mark+"\n## Civic `Civic_Test` | E2 | T19 | READ-ONLY";
        static string ChoiceBlock(int n)=>$"\n\n### choice={n} `Civic_Test_Choice{n}` Option {n} | Axis +5\nSource=`Engine` | Lines=3\n\n### [1] "+group+
            "\nEffects (simple):\n- Value\n\n### [2] "+group+
            "\n- Condition: State (index=0)\nEffects (conditional/structured):\n- Value\nCost modifiers:\n- Discount\nRequirements:\n- Requirement\nNotes:\n- Note";
        string choices=head+ChoiceBlock(0)+ChoiceBlock(1);
        bool Compared(string s,string a=civicArg,string t=civicTarget)=>Read(s,a,t)==new DefinitionResult("civic","ComparisonHeaders","NotRequested");
        Q(Compared(choices));
        Q(Compared(choices.Replace("\n","\r\n")));
        Q(Compared(choices.Replace("Lines=3","Lines=4")));
        Q(Compared(choices.Replace("Lines=3","Lines=4").Replace("- Value\nCost","- Value\n- Value\nCost")));
        foreach(var invalid in new[]{head+ChoiceBlock(0),head+ChoiceBlock(1)+ChoiceBlock(0),choices+ChoiceBlock(1),choices.Replace("choice=1","choice=0"),
            choices.Replace("Choice1","Choice0"),choices.Replace("Civic_Test_Choice1","Civic_Other_Choice1"),choices.Replace("T19","T20"),
            choices.Replace(" E2"," E1"),choices.Replace("Lines=3","Lines=2"),choices.Replace("Lines=3","Lines=0"),
            choices.Replace("- Discount","- Discount\n- Discount"),choices.Replace("Engine","Other"),choices.Replace("Axis","Source=Engine"),
            choices.Replace("index=0","index=-1"),choices.Replace("- Value","- TRUNCATED"),choices+"\n### extra",
            choices.Replace("[2]","[4]"),choices.Replace("Option 1","Option\u200B 1"),choices.Replace("Option","Option [ACTIVE]"),
            head+ChoiceBlock(0)+ChoiceBlock(1).Replace("Lines=3","Lines=2"),head+ChoiceBlock(0).Replace("Lines=3","Lines=2")+ChoiceBlock(1)})
            Q(!Compared(invalid));
        Q(!Compared(choices,civicArg,"civic:Civic_Other"));
        Q(!Compared(choices,civicArg.Replace("}",",\"choiceName\":\"Civic_Test_Choice0\"}")));
        string Alias(string name,string selected,string requested,string bodyView=view){
            string args2=JsonSerializer.Serialize(new{definitionType="status",definitionName=name});
            string text=mark+"\n"+desc+"\n- Type=`status` | Definition=`"+selected+"`\n"+bodyView+"\n### Effect\nValue";
            return Read(text,args2,"status:"+requested).Object;
        }
        const string lost="Status_LostAtSea",sea="Status_Unit_LostAtSea",alias="StatusAliasHeaderOnly";
        Q(Alias(lost,sea,lost)==alias);
        Q(Alias("Procession","Status_Settlement_Procession","Status_Settlement_Procession")==alias);
        Q(Alias("Status_Settlement_Defiant","Status_City_Defiant","Status_City_Defiant")==alias);
        Q(Alias(sea,sea,sea)=="ExactHeader");
        Q(Alias(lost,sea,lost,view.Replace("E2","E1"))!=alias);
        Q(Alias(lost,sea,lost,view.Replace("Engine","Other"))!=alias);
        Q(Alias(lost,sea,"Status_Wrong")!=alias);
        Q(Alias(lost,"Status_Hidden_LostAtSea",lost)!=alias);
        Q(Alias("Status_City_LostAtSea",sea,sea)!=alias);
        Q(Alias("Process","Status_Settlement_Procession","Status_Settlement_Procession")!=alias);
        Q(Alias("Status_Settlement_Defiant","Status_Unit_Defiant","Status_Unit_Defiant")!=alias);
    }
}
