using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void AdditionalNativeControls(Action<bool,string> verify)
    {
        SourceTypesControls(verify);
        BattleRoleContextControls(verify);
        J Change(J source,Action<JsonNode> change){
            var n=JsonNode.Parse(source.GetRawText())!;change(n);return JsonSerializer.SerializeToElement(n);
        }
        var proof=orders.First(x=>x.S("Outcome")=="Applied" && x.S("ActionType")=="evolve_outpost_to_city");
        var index=views.Single(x=>x.S("ActionId")==proof.S("ActionId") && x.S("Stage")=="post_settle");
        int t=index.I("Turn"),e=index.I("Seat"),frame=index.I("SandboxFrame");
        var v=ReadView(index.S("RelativePath"),t,e,frame,index.S("Sha256"),false);
        var era=v.P("EraAndCulture");
        var ledger=JsonSerializer.SerializeToElement(new{
            TotalCitiesPopulation=v.At("Economy.TotalCitiesPopulation"),TotalArmiesPopulation=v.At("Economy.TotalArmiesPopulation"),
            NumberOfEraStars=era.P("EraStarsEarned"),NumberOfEraStarsRequired=era.P("EraStarsRequired"),
            NumberOfLockedEraStars=era.P("LockedEraStarsCount"),HasChosenNextFaction=era.P("HasChosenNextFaction"),
            Choices=era.B("HasNextFactionCatalog")?era.List("NextEraCultureOptions").Select(c=>new{
                Name=c.S("FactionName"),Status=c.S("Status"),EraIndex=c.I("EraIndex"),Orientation=c.S("Orientation")}).ToArray():null});
        checks.Clear();
        CompareNativeChoices(v,ledger,t,e,frame,true);
        verify(checks.Count>6 && checks.All(c=>c.Status=="Match"),"06.current-options");
        checks.Clear();
        CompareNativeChoices(Change(v,x=>x["EraAndCulture"]!["EraStarsEarned"]=9999),ledger,t,e,frame,true);
        verify(checks.Any(c=>c.Key=="EraStarsEarned" && c.Status=="Mismatch"),"06.altered-stars");
        const int scale=10000;
        int Raw(J n)=>n.D() is decimal d?(int)(d*scale):int.MinValue;
        var native=JsonSerializer.SerializeToElement(new{OwnSites=v.List("Settlements").Select(s=>{
            var data=s.At("LiveMeasures.ExactYields").EnumerateObject().ToDictionary(k=>k.Name,k=>Raw(k.Value));
            foreach(var key in new[]{"Net","GainOrLoss","Stock","Limit"})data[key]=Raw(s.At("LiveMeasures.Growth."+key));
            return new {Id=s.P("SettlementGuid"),PopulationRaw=Raw(s.P("Population")),Measures=data};
        })});
        checks.Clear();
        CompareDetails(v,native,t,e,frame,scale,true);
        var measured=checks.Where(c=>c.Stage=="NativeProduction").ToArray();
        verify(measured.Count(c=>c.Status=="Match")>=20 && !measured.Any(c=>c.Status is "Missing" or "Mismatch"),"20.city-measures");
        checks.Clear();
        var corrupted=Change(v,x=>{
            x["Settlements"]![0]!["Yields"]!["Food"]=999;
            x["Settlements"]![0]!["LiveMeasures"]!["ExactYields"]!["Industry"]=123;
            x["Settlements"]![0]!["LiveMeasures"]!["Growth"]!["Net"]=-123;
        });
        CompareDetails(corrupted,native,t,e,frame,scale,true);
        verify(checks.Count(c=>c.Stage=="NativeProduction" && c.Status=="Mismatch")==3,"20.city-yield-and-growth");
        var applied=orders.First(x=>x.S("Outcome")=="Applied" && x.S("ActionType")=="enqueue_technology");
        var accepted=views.Single(x=>x.S("ActionId")==applied.S("ActionId") && x.S("Stage")=="post_accept");
        t=accepted.I("Turn");e=accepted.I("Seat");frame=accepted.I("SandboxFrame");
        var player=ReadView(accepted.S("RelativePath"),t,e,frame,accepted.S("Sha256"),false);
        var tech=player.P("Technology");
        var direct=JsonSerializer.SerializeToElement(new{Simulation=new{Seat=e,Frame=frame+1,
            Science=new{Rate=Raw(tech.P("ResearchNetExact")),Stock=Raw(tech.P("ResearchStockExact")),
                Rows=tech.List("Queue").Select((x,i)=>new{Index=i,Definition=x.S("DefinitionName"),EraIndex=x.I("EraIndex"),
                    Cost=Raw(x.P("CostExact")),Invested=Raw(x.P("InvestedScienceExact"))})},
            Armies=player.P("Military").List("OwnArmies").Select(a=>new{Id=a.P("ArmyGuid"),Column=a.I("Column"),
                Row=a.I("Row"),State=a.S("State"),Units=a.List("Units").Select(x=>x.P("UnitGuid"))})}});
        void Compare(J raw){checks.Clear();CompareDirect(player,raw,t,e,frame,scale,true);}
        Compare(direct);
        verify(checks.Count(c=>c.Stage=="SimulationQueue")>=7 && checks.All(c=>c.Status=="Match"),"29.separate-simulation");
        Compare(Change(direct,x=>x["Simulation"]!["Frame"]=frame));
        verify(checks.All(c=>c.Stage=="SimulationClock") && checks.Any(c=>c.Status=="OffClock"),"29.equal-number-wrong-clock");
        Compare(Change(direct,x=>x["Simulation"]!["Frame"]=frame+2));
        verify(checks.All(c=>c.Stage=="SimulationClock") && checks.Any(c=>c.Status=="OffClock"),"29.future-frame");
        Compare(Change(direct,x=>x["Simulation"]!["Frame"]=frame-1));
        verify(checks.All(c=>c.Stage=="SimulationClock") && checks.Any(c=>c.Status=="OffClock"),"29.older-department-clock");
        Compare(Change(direct,x=>x["Simulation"]!["Seat"]=e+1));
        verify(checks.Count==1 && checks[0].Status=="Mismatch","29.wrong-department");
        Compare(Change(direct,x=>x["Simulation"]!["Science"]!["Rows"]![0]!["Invested"]=777000));
        verify(checks.Single(c=>c.Status=="Mismatch").Key.EndsWith("Invested"),"29.missing-investment");
        Compare(Change(direct,x=>x["Simulation"]!["Science"]!["Rows"]=new JsonArray()));
        verify(checks.Any(c=>c.Stage=="SimulationQueue" && c.Key=="Count" && c.Status=="Mismatch"),"29.stale-empty");
        var menu=JsonSerializer.SerializeToElement(new{type="object",required=new[]{"x","values"},properties=new {
            x=new{type="integer",minimum=0},values=new{type="array",minItems=1,items=new{type="string",@enum=new[]{"on","off"}}}}});
        string Schema(string json)=>ContractStatus(menu,Parse(json));
        verify(Schema("""{"x":1,"values":["on"]}""")=="Match","03.schema-good");
        verify(Schema("""{"x":1,"values":["y"]}""")=="OutsideEnum","03.live-enum");
        verify(Schema("""{"x":1,"values":[]}""")=="ArrayCount","03.empty-batch");
        verify(Schema("""{"x":"1","values":["on"]}""")=="WrongType","03.strict-type");
        verify(Schema("""{"x":-1,"values":["on"]}""")=="Range","03.range");
        verify(Schema("""{"values":["on"]}""")=="MissingRequired","03.incomplete-arguments");
        var card=JsonSerializer.SerializeToElement(new{
            ToolName="view_panel",Turn=3,Round=4,EmpireIndex=2,Succeeded=true,
            ArgumentsJson="""{"tab":"military"}""",
            Delivery=new {InputFrame=361,ReturnedFrame=361,ArmyPanel=new{Viewer=2,Turn=3,Frame=361,Requested=1,Ambiguous=0,
                Rows=new[]{new{Id=821,Column=48,Row=24,Territory=41,Strength=10,Upkeep=0,Speed=4,UnitRatios=new[]{0.75f},
                    AutoExplore=false,Locked=false,CanWater=false}}}}});
        const string summary="[Panel input T3 E2 F361]\n- **Own Army `armyId=821`** @ (48,24) Terr#41 | "+
            "MP=`3.0/4.0` (`75%`), Str=`10`, Upkeep=`0/t`, CanWater=`False`, AutoExplore=`False`, Locked=`False`";
        checks.Clear();CheckPlayerArmyPage(card,summary,null);
        verify(checks.Count>=11 && checks.All(c=>c.Status=="Match"),"21.bound-army-page");
        var focused=Change(card,n=>n["ArgumentsJson"]=JsonSerializer.Serialize(new{tab="military",targetId="army:821"}));
        checks.Clear();CheckPlayerArmyPage(focused,summary,null);
        verify(checks.Count>=11 && checks.All(c=>c.Status=="Match"),"R289.own-army-card");
        checks.Clear();CheckPlayerArmyPage(Change(focused,n=>n["Delivery"]!["ArmyPanel"]!["Rows"]![0]!["Id"]=822),summary,null);
        verify(checks.Single().Status=="Mismatch","R289.issued-army-mismatch");
        foreach(var invalid in new[]{"822","army:822","army:0821","army:821:1","army:0","army:"}){
            var wrong=Change(card,n=>n["ArgumentsJson"]=JsonSerializer.Serialize(new{tab="military",targetId=invalid}));
            checks.Clear();CheckPlayerArmyPage(wrong,summary,null);
            verify(checks.Single().Status=="Mismatch","R289.invalid-army-card-"+invalid);
        }
        checks.Clear();CheckPlayerArmyPage(Change(card,n=>n["Delivery"]!["ArmyPanel"]!["Viewer"]=3),summary,null);
        verify(checks.Single().Status=="Mismatch","21.foreign-panel");
        checks.Clear();CheckPlayerArmyPage(card,summary.Replace("3.0/4.0","4.0/4.0").Replace("75%","100%"),null);
        verify(checks.Count(c=>c.Status=="Mismatch")==2,"21.stale-movement");
        checks.Clear();CheckPlayerArmyPage(card,summary.Replace("821","822"),null);
        verify(checks.Count(c=>c.Status=="Mismatch")==1,"21.wrong-army");
        var issued=orders.First(a=>a.S("OrderType")=="OrderBattleEndRound" && a.S("Outcome")=="Applied");
        var battleIndex=views.Single(a=>a.S("ActionId")==issued.S("ActionId") && a.S("Stage")=="pre_action");
        int bt=battleIndex.I("Turn"),be=battleIndex.I("Seat"),bf=battleIndex.I("SandboxFrame");
        var war=ReadView(battleIndex.S("RelativePath"),bt,be,bf,battleIndex.S("Sha256"),false);
        var witness=JsonSerializer.SerializeToElement(new{
            Battles=war.P("Military").List("ActiveBattles").Select(b=>new{
                Id=b.P("BattleGuid"),Role=b.At("ViewerTurn.OwnGroupRole"),State=b.P("BattleState"),Round=b.P("CurrentRound"),
                MaxRound=b.P("MaximumRoundCount"),Units=b.List("BattleUnits").Where(x=>x.I("EmpireIndex")==be)
                    .Select(x=>new{Id=x.P("OwnBattleUnitGuid"),x=x.P("TileIndex"),State=x.P("State"),
                        Column=x.P("Column"),Row=x.P("Row"),UnitHealth=Raw(x.P("CombatHealthRatio"))})})});
        void CheckBattleSource(J direct){checks.Clear();CompareBattleSeat(war,direct,bt,be,bf,scale,true);}
        CheckBattleSource(witness);
        verify(checks.Count>=12 && checks.All(c=>c.Status=="Match"),"12.own-battle-scope");
        CheckBattleSource(Change(witness,x=>{var u=x["Battles"]![0]!["Units"]![0]!.AsObject();u.Remove("UnitHealth");u["CombatHealth"]=0;}));
        verify(checks.Any(c=>c.Key.EndsWith(".Health") && c.Status=="Unavailable"),"12.temporary-health-unusable");
        CheckBattleSource(Change(witness,x=>x["Battles"]![0]!["Round"]=99));
        verify(checks.Any(c=>c.Status=="Mismatch" && c.Key.EndsWith(".Round")),"12.wrong-battle-round");
        CheckBattleSource(Change(witness,x=>x["Battles"]![0]!["Units"]![0]!["UnitHealth"]=2222));
        verify(checks.Any(c=>c.Status=="Mismatch" && c.Key.EndsWith(".Health")),"12.mismatched-battle-hp");
        CheckBattleSource(Change(witness,x=>x["Battles"]![0]!["Units"]![0]!["Id"]=0));
        verify(checks.Any(c=>c.Status=="Mismatch" && c.Key.EndsWith(".Identity")),"12.foreign-unit-binding");
        void CorruptReport(string field,int amount,string key){
            int chosen=war.At("Military.ActiveBattles").EnumerateArray().First().At("Report.Units").EnumerateArray()
                .Select((unit,i)=>(unit,i)).First(x=>x.unit.I("EmpireIndex")==be && !x.unit.B("IsDead") &&
                    x.unit.B("IsVisibleToViewer") && x.unit.I("TileIndex")>=0).i;
            var altered=Change(war,n=>n["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]![chosen]![field]=amount);
            checks.Clear();CompareBattleSeat(altered,witness,bt,be,bf,scale,true);
            verify(checks.Any(c=>c.Stage=="SimulationReport" && c.Status=="Mismatch" && c.Key.EndsWith("."+key)),"12.report-"+field);
        }
        CorruptReport("Column",12345,"Column");
        CorruptReport("TileIndex",12345,"Tile");
        CorruptReport("HealthRatio",99,"Health");
        CorruptReport("BattleUnitGuid",0,"Identity");
        var reference=Parse("""{"Id":5064,"Role":"Attacker","State":"ContenderRound","Round":3,"MaxRound":12,"Units":[{"Id":5193,"State":"Deployed","Column":24,"Row":20,"UnitHealth":777}]}""");
        string[] content={"## Battle 5064 @ (24,20) | State=ContenderRound | Round=\u00603/12\u0060","Current tactical OwnRole=Attacker",
            "- Own Prowlers battleUnitId=5193 strategicUnitId=4499 armyId=5063 @ (24,20) State=Deployed HP=77.7% MaxHP=100"};
        void Tactical(string[] data){checks.Clear();MatchOwnTacticalOutput(reference,data,93,2,1,21,1000);}
        Tactical(content);verify(checks.Count==10 && checks.All(x=>x.Status=="Match"),"12.direct-own-panel");
        foreach(var (from,to,label) in new[]{("5064","5000","id"),("Attacker","Defender","role"),("3/12","2/12","round"),
            ("5193","999","unit"),("24,20","24,19","xy"),("77.7%","88%","hp"),("Deployed","Dead","state")}){
            Tactical(content.Select(s=>s.Replace(from,to)).ToArray());
            verify(checks.Any(x=>x.Status=="Mismatch"),"12.wrong-display-"+label);
        }
        Tactical(content.Append(content[2]).ToArray());
        verify(checks.Any(x=>x.Status=="Mismatch"),"12.repeated-unit");
        var theftSource=Parse("""{"TradeOperations":[{"Army":4500,"Owner":2,"Column":23,"Row":25,"Tile":1923,"Active":false,"Remaining":1,"AllocationVerified":true}]}""");
        var theftPage=Parse("""{"Meta":{"WorldWidth":76,"WorldHeight":43},"Military":{"OwnArmies":[{"ArmyGuid":4500,"OwnerEmpireIndex":2,"Column":23,"Row":25,"State":"StealingTrade","TileIndex":1923}],"ActiveTradeThefts":[{"ArmyGuid":4500,"StealerEmpireIndex":2,"Column":23,"Row":25,"TileIndex":1923,"IsStealing":false,"SetupRemainingTurns":1,"AllocationVerified":true}]}}""");
        void Theft(J view,J direct){checks.Clear();CompareActiveTrade(view,direct,147,2,83,true);}
        Theft(theftPage,theftSource);verify(checks.Count==9 && checks.All(x=>x.Status=="Match"),"21.trade-source");
        foreach(string key in new[]{"ArmyGuid","StealerEmpireIndex","Column","Row","TileIndex","SetupRemainingTurns","PoolAllocationIndex"}){
            Theft(Change(theftPage,n=>n["Military"]!["ActiveTradeThefts"]![0]![key]=18),theftSource);
            verify(checks.Any(c=>c.Status=="Mismatch"),"21.trade-"+key);
        }
        Theft(Change(theftPage,n=>n["Military"]!["ActiveTradeThefts"]![0]!["IsStealing"]=true),theftSource);
        verify(checks.Any(c=>c.Status=="Mismatch"),"21.trade-not-started");
        Theft(theftPage,Change(theftSource,n=>n["TradeOperations"]![0]!["AllocationVerified"]=false));
        verify(checks.Any(c=>c.Status=="Mismatch"),"21.trade-slot");
        var controlled=Parse("""{"Turn":93,"Frame":24,"Empires":[{"EmpireIndex":2,"CityCount":3}]}""");
        var cities=Parse("""{"Economy":{"CityCountingTowardCap":2,"CityCap":4,"CityCounts":{"ViewerEmpireIndex":2,"Turn":93,"SandboxFrame":24,"SettlementCount":4,"CityCount":2,"OccupiedCityCount":0,"CapturedCityCount":1,"CityInConstructionCount":0}},"Settlements":[{"SettlementGuid":903,"Status":"City"},{"SettlementGuid":939,"Status":"City"},{"SettlementGuid":1550,"Status":"City"},{"SettlementGuid":4510,"Status":"Camp"}]}""");
        void CityEvidence(J page){checks.Clear();CompareCityScope(controlled,page,93,2,24);}
        CityEvidence(cities);
        verify(checks.Any(c=>c.Status=="IncludesCaptured") && checks.Count(c=>c.Status=="Match")==1,"20.captured-visible");
        CityEvidence(Change(cities,n=>n["Economy"]!["CityCounts"]!["CapturedCityCount"]=0));
        verify(checks.Any(c=>c.Status=="Mismatch"),"20.missing-capture");
        CityEvidence(Change(cities,n=>n["Settlements"]![0]!["Status"]="Camp"));
        verify(checks.Any(c=>c.Status=="Mismatch"),"20.camp-in-city-list");
        CityEvidence(Change(cities,n=>n["Settlements"]![1]!["SettlementGuid"]=903));
        verify(!checks.Any(c=>c.Status=="Match"),"20.city-repeat");
        CityEvidence(Change(cities,n=>n["Economy"]!["CityCounts"]!["SandboxFrame"]=25));
        verify(checks.All(c=>c.Status=="Unbound"),"20.wrong-city-clock");
        const string sheet="- **Cities & City Cap Parameters** \u0060CityCountingTowardCap = 2 / 4\u0060 | UI controlled cities=2, settlements=4, in construction=0, occupied home=0, captured foreign=1.";
        checks.Clear();CityDisplay(cities,[sheet],93,2,24);
        verify(checks.Count==7 && checks.All(c=>c.Status=="Match"),"20.own-counts-display");
        checks.Clear();CityDisplay(cities,[sheet.Replace("foreign=1","foreign=0")],93,2,24);
        verify(checks.Count(c=>c.Status=="Mismatch" && c.Key=="Captured")==1,"20.wrong-capture-display");
        checks.Clear();
    }
}
