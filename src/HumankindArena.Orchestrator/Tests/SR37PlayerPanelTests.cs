using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37PanelCoverage(Action<string,Action> run)
    {
        run("SR37-21 military receipts are limited to visible own headers in a single stamped panel",()=>
        {
            string args="""{"tab":"military","targetId":"range:821:1"}""";
            var view=FieldView(2);var meta=view.Meta;meta.SandboxFrame=361;meta.Turn=3;
            var army=view.Military.OwnArmies[0];
            army.Name="sensitive-name";army.ArmyGuid=821;army.Column=2;army.TileIndex=2;army.Row=0;army.TerritoryIndex=41;
            army.CombatStrengthExact=10;army.UpkeepExact=0;army.MovementSpeed=4;army.UnitsTotalCount=1;
            army.Units=[new(){UnitGuid=694,MovementRatio=0.75f}];army.OwnCondition=new(){OwnRosterVerified=true};
            view.Military.OwnArmies.Add(new(){ArmyGuid=822,OwnerEmpireIndex=2,Column=1,TileIndex=1});
            const string tag="[Panel input T3 E2 F361]\n";
            const string range="## Visible movement range · 1 turn(s) · armyId=821 at (2,0)";
            const string row="- **Own Army `armyId=821`** @ (2,0) Terr#41 | MP=`3.0/4.0` (`75%`), Str=`10`, Upkeep=`0/t`";
            ArmyPanelReading? Page(string body,string input)=>ToolDeliveryProof.Capture(body,2,3,view,view,"view_panel",input)?.ArmyPanel;
            var narrow=Page(tag+range,args);
            Assert(narrow is {Requested:1,Ambiguous:0} && narrow.Rows is [{Id:821,Column:2,Row:0,Strength:null,Speed:null,UnitRatios:null}] &&
                !JsonSerializer.Serialize(narrow).Contains("sensitive-name"),"Range receipt exposed additional state.");
            var full=Page(tag+row,"""{"tab":"military"}""");
            Assert(full is {Requested:1,Ambiguous:0} && full.Rows is [{Id:821,Territory:41,Strength:10,Upkeep:0,Speed:4}] &&
                full.Rows[0].UnitRatios is [0.75f],"Wrong roster or movement source.");
            Assert(Page(tag+row,"""{"tab":"notes"}""")==null && Page(tag+range,"{")==null &&
                Page(tag+row,"""{"tab":"military","tab":"notes"}""")==null && Page(tag+range+"\n"+tag,args)==null &&
                Page("private-talk\n"+tag+range,args)==null && Page(tag+range.Replace("821","500"),args) is {Ambiguous:1,Rows.Length:0},
                "Off-panel or foreign entry accepted.");
            meta.EmpireIndex=1;Assert(Page(tag+range,args)==null,"Foreign stamp accepted.");meta.EmpireIndex=2;
            view.Military.OwnArmies.Add(army);
            Assert(Page(tag+row,args) is {Ambiguous:1,Rows.Length:0},"Ambiguous identity selected.");
        });
        run("SR37-18 exact camp property lookups use a current public rule, never a tile quote",()=>
        {
            var v=FieldView(2);var m=v.Meta;
            m.SandboxFrame=537;m.Turn=4;m.BridgeVersion=ArenaRelease.Current;
            MatchRulesSnapshotDto Rules()=>new(){GameId=m.GameId,LoadId=m.LoadId,SandboxFrame=555,ExtractedTurn=4,
                StabilityAndRevolution=new(){ArmySettleCampInstantUnitCost=7}};
            var seen=Rules();
            string? Explain()=>InspectionAndMetaToolHandler.ExplainCampRule(v,2,4,seen);
            Assert(InspectionAndMetaToolHandler.IsCampUnitRule("empire","prop:ArmySettleCampInstantUnitCost") &&
                InspectionAndMetaToolHandler.IsCampUnitRule("rules","camp_unit_cost") &&
                !InspectionAndMetaToolHandler.IsCampUnitRule("military","prop:ArmySettleCampInstantUnitCost") &&
                !InspectionAndMetaToolHandler.IsCampUnitRule("empire","prop:ArmySettleCampInstantUnitCost:foreign") &&
                !InspectionAndMetaToolHandler.IsCampUnitRule("empire","ArmySettleCampInstantUnitCost"),"Alias boundaries.");
            string text=Explain()!;
            Assert(text.Contains("ArmySettleCampInstantUnitCost=7") && text.Contains("T4 E2 F555") &&
                text.Contains("nomadic formation after Era 0") && text.Contains("actual quote") && text.Contains("actions:army:"),
                "Rule amount, scope or quote boundaries absent.");
            foreach(Action<MatchRulesSnapshotDto> change in new Action<MatchRulesSnapshotDto>[]{
                x=>x.GameId="",x=>x.LoadId="other",x=>x.ExtractedTurn=3,x=>x.SandboxFrame=536,
                x=>x.StabilityAndRevolution.ArmySettleCampInstantUnitCost=null,
                x=>x.StabilityAndRevolution.ArmySettleCampInstantUnitCost=-1,
                x=>x.StabilityAndRevolution.ArmySettleCampInstantUnitCost=int.MaxValue}){
                seen=Rules();change(seen);Assert(Explain()==null,"Misbound or absent rule became a price.");
            }
            seen=Rules();seen.StabilityAndRevolution.ArmySettleCampInstantUnitCost=0;
            Assert(Explain()!.Contains("ArmySettleCampInstantUnitCost=0") &&
                InspectionAndMetaToolHandler.ExplainCampRule(v,1,4,seen)==null,"Zero or viewer handling.");
        });
        run("SR37-15 natural wonder copies resolve only against unique explored player IDs",()=>
        {
            const string code="NaturalWonder_Vinicunca";
            var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Map.ExploredHexTiles[0].NaturalWonderName=v.Map.ExploredHexTiles[1].NaturalWonderName=code;
            string? Read(string name,string kind="naturalWonder")=>DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string,string>{{"definitionType",kind},{"definitionName",name}},v).Request?.DefinitionName;
            Assert(Read("Vinicunca")==code && Read(code)==code && Read("Vinicunca","unit")=="Vinicunca" &&
                Read("Vinicun")=="Vinicun","A named wonder cell did not round trip or a different family was changed.");
            v.Map.ExploredHexTiles[1].NaturalWonderName="NaturalWonder_VINICUNCA";
            Assert(Read("Vinicunca")=="Vinicunca","Two distinct IDs were conflated.");
            v.Map.ExploredHexTiles[1].NaturalWonderName=null;
            v.Map.ExploredHexTiles[0].VisibilityState="Unexplored";
            Assert(Read("Vinicunca")=="Vinicunca","A hidden tile was used.");
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(Read("Vinicunca")==code,"Known terrain label was lost.");
            v.Map.ExploredTileCount++;Assert(Read("Vinicunca")=="Vinicunca","Incomplete map was used.");
            v.Map.ExploredTileCount--;v.Meta.LoadId="";Assert(Read("Vinicunca")=="Vinicunca","Unbound map was used.");
        });
        run("SR37-29 crossed queue fields are refused before posting with the correct selection and no submitted fallback",()=>
        {
            var v=FieldView(0);
            foreach(bool research in new[]{false,true})foreach(string op in new[]{"add","top"})
                foreach(string bad in research?new[]{"item","items"}:new[]{"tech","techs"})
                {
                    string selection=research?(op=="add"?"techs":"one tech"):(op=="add"?"items":"one item");
                    var args=new Dictionary<string,string>{{"op",op},{bad,"DO_NOT_ECHO"}};
                    try{EditableQueueToolHandler.MakeQueuePlan(v,"wrong",args,research);}
                    catch(EditableQueueToolHandler.QueueInputException ex)
                    {
                        Assert(ex.Code=="InvalidArguments" && ex.Message.StartsWith(research?"research_queue":"city_queue",StringComparison.Ordinal) &&
                            ex.Message.Contains(selection,StringComparison.Ordinal) && ex.Message.Contains("No order sent.",StringComparison.Ordinal) &&
                            !ex.Message.Contains("DO_NOT_ECHO",StringComparison.Ordinal),"Correct the selected queue only");
                        continue;
                    }
                    throw new InvalidOperationException("A cross-queue argument was accepted");
                }
        });
        run("SR37-12 a side handoff within a numbered combat round binds the actual counter and both viewer turns",()=>
        {
            EmpireCompleteHumanView View(int frame,int actor,int count)
            {
                var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.SandboxFrame=frame;
                var b=new BattleCompleteState{BattleGuid=5064,BattleState="ContenderRound",AttackerEmpireIndex=2,
                    DefenderEmpireIndex=0,EmpirePlayingIndex=actor,CurrentRound=3,
                    ViewerTurn=new(){EmpireIndex=2,OwnContenderVerified=true,PlayerControlEnabled=true,OwnGroupRole="Attacker",
                        BattleState="ContenderRound",CurrentTurn=1},
                    Report=new(){Available=true,OwnEndRoundCount=count,RoundCount=3,SimulationBattleState="ContenderRound",Units=[]}};
                v.Military.ActiveBattles=[b];return v;
            }
            var old=View(28,2,0);var next=View(34,0,1);
            var c=new GameActionCommandDto{ActionType="battle_tactical",Parameters=new(){
                {"battleGuid","5064"},{"operation","end_round"},{"battleTurn","1"},{"round","3"},{"phase","ContenderRound"},{"battleUnitGuid","0"}}};
            string Read()=>SimulationOrderToolHandler.ObservedTacticalChange(c,old,next);
            string text=Read();
            Assert(text.Contains("F28 -> F34") && text.Contains("Own end-round count 0 -> 1. Another side is acting in round 3") &&
                !text.Contains("E0"),"Missing or over-specific phase change");
            next=View(34,0,0);Assert(Read()=="","Unchanged counter");
            next=View(34,2,1);Assert(Read()=="","No actual handoff");
            next=View(34,0,2);Assert(Read()=="","Skipped events");
            next=View(34,-1,1);Assert(Read()=="","Unknown actor");
            next=View(34,0,1);next.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=false;Assert(Read()=="","Unconfirmed contender");
            next=View(34,0,1);next.Military.ActiveBattles[0].Report.RoundCount=2;Assert(Read()=="","Stale report");
            next=View(34,0,1);c.Parameters["round"]="2";Assert(Read()=="","Another selection");
        });
        run("SR37-19 opponent wait preserves the previous round and a proven pre-send limit is separate from transport failure",()=>
        {
            var tmp=Directory.CreateTempSubdirectory("sr37-handoff-");
            try
            {
                var v=FieldView(2);v.Meta.Turn=93;
                string folder=Path.Combine(tmp.FullName,"turns","turn_0093","empire_2");
                Directory.CreateDirectory(folder);
                JsonElement State()=>JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder,"seat_progress.json")));
                string Read()=>State().GetProperty("Stage").GetString()!;
                using var progress=new SeatTurnProgress(tmp.FullName,v.Meta,1,false);
                progress.Mark(SeatTurnProgress.State.Executing,9,1);
                progress.Mark(SeatTurnProgress.State.WaitingForOpponent,9,1);
                Assert(Read()=="WaitingForOpponent" && State().GetProperty("Round").GetInt32()==9 &&
                    State().GetProperty("Transport").ValueKind==JsonValueKind.Null,"Waiting issued a request");
                progress.Mark(SeatTurnProgress.State.Request,10,1);
                Assert(Read()=="Request" && State().GetProperty("Round").GetInt32()==10,"Wait did not end");
                var failed=new EmpireTurnSessionResult{EmpireIndex=2,TotalRounds=10,VerifiedSucceededActions=1,ProviderFailed=true,
                    ProviderFailureAttempts=0,ProviderFailureStage="BudgetPreflight",ProviderFailureHttpStatus=0};
                progress.Complete(failed,false);
                Assert(Read()=="InputLimit","Failed local input looks like a provider outage");
                using var second=new SeatTurnProgress(tmp.FullName,v.Meta,1,false);
                failed.ProviderFailureAttempts=1;second.Complete(failed,false);
                Assert(Read()=="ProviderFailed","A sent attempt was shown as unsent");
            }
            finally{tmp.Delete(true);}
        });
        run("SR37-20 settlement summary pairs each unrest band with its own stability measurement",()=>
        {
            var v=FieldView(0);v.Meta.BridgeVersion=ArenaRelease.Current;
            var c=new SettlementCompleteState{Status="Camp",SettlementGuid=746,StabilityCurrent=10,StabilityTarget=70,
                CurrentPublicOrderState="Unrest",TargetPublicOrderState="Contentment",
                LiveMeasures=new(){ExactYields=new(){StabilityCurrent=0,StabilityTarget=40}}};
            v.Settlements=[c];
            string Display()=>HumankindArena.CliHost.EnginePanelInspector.SettlementIndex(v);
            string actual=Display();
            Assert(actual.Contains("Stability=0% (Unrest) → target 40% (Contentment)") &&
                !actual.Contains("40% Unrest"),"Current state was shown beside the target");
            c.CurrentPublicOrderState=null!;c.TargetPublicOrderState="Unrest";
            Assert(Display().Contains("Stability=0% (Unknown) → target 40% (Unrest)"),"Target inferred from the current state");
            c.TargetPublicOrderState=null!;c.PublicOrderEffectDefinitionName="PublicOrderEffect_Rising";
            Assert(Display().Contains("Stability=0% (PublicOrderEffect_Rising) → target 40% (Unknown)"),"Missing target order fabricated");
        });
        run("SR37-20 city index distinguishes food after upkeep from the change in population stock",()=>
        {
            var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;
            var g=new CityGrowthDto{Stock=0,Limit=100,Net=12,Gain=76.4m,Loss=0,GainOrLoss=76.4m};
            var c=new SettlementCompleteState{Status="Camp",SettlementGuid=736,GrowthNet=42,
                LiveMeasures=new(){Growth=g,ExactYields=new(){Population=0,PopulationLimit=4,FoodProduced=12,Industry=2}}};
            v.Settlements=[c];
            string Display()=>HumankindArena.CliHost.EnginePanelInspector.SettlementIndex(v);
            Assert(Display().Contains("NetFood=12/t | GrowthBox=0/100 | StockDelta=+76.4/t"),"Net 12 replaced the actual gain");
            g.Net=-1;g.Loss=0;g.Gain=0;g.GainOrLoss=0;
            Assert(Display().Contains("NetFood=-1/t | GrowthBox=0/100 | StockDelta=0/t"),"Food shortfall fabricated an imminent loss");
            g.Net=0;g.Gain=null;g.GainOrLoss=-2.125m;
            Assert(Display().Contains("NetFood=0/t | GrowthBox=0/100 | StockDelta=-2.125/t"),"Lost negative fractional change");
            g.Stock=null;g.Net=null;g.GainOrLoss=null;
            Assert(Display().Contains("NetFood=?/t | GrowthBox=?/100 | StockDelta=?/t"),"Absent rate became food or zero");
        });
        run("SR37-15 natural site rows identify map-only labels on all pages and distinguish actual wonders",()=>
        {
            var v=FieldView(1); v.Meta.BridgeVersion=ArenaRelease.Current;
            var tile=v.Map.ExploredHexTiles[0];tile.PoiName="POI_NaturalModifier18";
            string Row()=>HumankindArena.CliHost.LiveMapDatabase.ExecuteMapHex(v,tile.Column,tile.Row,null,null,0);
            var text=Row();
            Assert(text.Contains("NaturalSite:") && text.Contains("POI_NaturalModifier18") && text.Contains("[map_hex only]"),
                "No in-row guidance for an observed site");
            tile.PoiName=null!;tile.LandmarkName="POI_NaturalModifier17";
            Assert(Row().Contains("[map_hex only]"),"Missing fallback label");
            tile.PoiName="POI_ResourceDeposit11";
            Assert(!Row().Contains("[map_hex only]") && !Row().Contains("NaturalSite:"),"Resource became a site");
            tile.PoiName="";tile.LandmarkName="";tile.NaturalWonderName="NaturalWonder_MountEverest";
            Assert(!Row().Contains("[map_hex only]") && Row().Contains("NaturalWonder:"),"Wonder hidden by a site hint");
        });
        run("SR37-15 an ambiguous label names at most four verified sites in tile order without selecting any",()=>
        {
            var v=FieldView(1);v.Meta.BridgeVersion=ArenaRelease.Current;
            string id="POI_NaturalModifier18";
            string? Read()=>PlayerLookupRecovery.NaturalSiteLabel(v,id);
            var cells=v.Map.ExploredHexTiles.OrderBy(x=>x.TileIndex).Take(2).ToArray();
            foreach(var x in cells)x.PoiName=id;
            cells[1].VisibilityState="ExploredFogged";
            string expected=$"({cells[0].Column},{cells[0].Row}) {cells[0].VisibilityState}, ({cells[1].Column},{cells[1].Row}) ExploredFogged";
            var text=Read();
            Assert(text is not null && text.Contains(expected) && text.Contains("2 matches") &&
                text.Contains($"T{v.Meta.Turn} E1 F{v.Meta.SandboxFrame}") && !text.Contains("map_hex("),"Multiple sites are unresolved");
            v.Map.ExploredHexTiles.Reverse();Assert(Read()==text,"List order changed the answer");
            cells[0].PoiName="POI_ResourceDeposit02";cells[0].LandmarkName=id;
            Assert(Read() is {} line && !line.Contains("2 matches") && line.Contains($"map_hex(x={cells[1].Column},y={cells[1].Row})"),
                "Deposit bypassed selection");
            v.Map.ExploredHexTiles.Add(cells[0]);v.Map.ExploredTileCount++;
            Assert(Read()==null,"Duplicate map tile accepted");
        });
        run("SR37-15 an explored POI is an exact map lookup and never a natural wonder alias",()=>
        {
            var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;
            const string code="POI_NaturalModifier17";
            var tile=v.Map.ExploredHexTiles[0];tile.PoiName=code;
            string? Read(string id)=>PlayerLookupRecovery.NaturalSiteLabel(v,id);
            var result=DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string,string>{{"definitionType","naturalWonder"},{"definitionName",code}},v);
            Assert(result.Request==null && result.ErrorCode=="DefinitionTypeMismatch" &&
                result.Error!.Contains($"map_hex(x={tile.Column},y={tile.Row})") && result.Error.Contains("NaturalSite"),"Wrong card or coordinates");
            Assert(Read("POI_ResourceDeposit17")==null && Read("POI_NaturalModifier1")==null &&
                Read(code+"x")==null && Read(code+"\n")==null,"Guessed a prefix or a deposit");
            v.Map.ExploredHexTiles[1].PoiName=code;
            Assert(Read(code) is {} text && !text.Contains("map_hex("),"Duplicate site auto-selected");
            tile.VisibilityState="Unexplored";Assert(Read(code)==null,"Unexplored site");
            tile.VisibilityState="ExploredFogged";v.Meta.LoadId="";Assert(Read(code)==null,"Unbound map");
        });
        run("SR37-15 a withheld approach gives a neutral recovery step without revealing endpoint policy or a path",()=>
        {
            var q=new BattlePreviewRequestDto{ArmyGuid=2768,TargetArmyGuid=2707,ExpectedTurn=93,
                ExpectedGameId="arena",ExpectedLoadId="trial",Approach=new(){MaxTurns=1}};
            var p=new BattlePreviewDto{UnavailableReason="ApproachUnavailable",Succeeded=false,IsValid=false};
            string Read()=>BattleApproachFeedback.Unconfirmed(q,p);
            string neutral=Read();
            Assert(neutral.Contains("direct preview") && !neutral.Contains("2707") && !neutral.Contains("acceptHostileAtDestination") &&
                !neutral.Contains("map_route") && !neutral.Contains("PathResultStatus") && !neutral.Contains("forcedPenultimateTile"),
                "A withheld preview disclosed route data");
            q.Approach.AcceptHostileAtDestination=true;Assert(Read()==neutral,"Withheld path varied with an option");
            q.Approach.AcceptHostileAtDestination=false;Assert(Read()==neutral,"Withheld path varied with an omitted option");
            p.PathResultStatus="Fail";Assert(Read()=="","A path verdict was discarded");
            p.PathResultStatus=null;p.IsValid=true;Assert(Read()=="","Contradictory preview annotated");
        });
        run("SR37-18 game Include and Exclude are honored for all three types of interval and unknown boundaries stay unknown",()=>
        {
            string I(string a,string b)=>HumankindArena.CliHost.PlayerRuleRanges.Integer(30,a,90,b);
            Assert(I("Exclude","Include")=="(30..90]" && I("Include","Exclude")=="[30..90)" &&
                I("Exclude","Exclude")=="(30..90)" && I("Include","Include")=="[30..90]" &&
                I("exclusive","Inclusive")=="(30..90]" && I("include","exclusive")=="[30..90)" &&
                I("Unknown","Include").Contains("boundary unknown"),"An interval endpoint changed meaning.");
            string F(float min)=>HumankindArena.CliHost.PlayerRuleRanges.Fraction(min,"Include",.7f,"Exclude");
            Assert(F(.3f)=="[0.3..0.7)" && F(.30001f)=="[0.30001..0.7)" && F(float.NaN).Contains("min=unknown") &&
                HumankindArena.CliHost.PlayerRuleRanges.Integer(30,"Exclude",null,"Include").Contains("max=unknown"),
                "Fractional endpoint rounded away, included or invented.");
        });
        run("SR37-18 exact status aliases resolve a single scoped public band without claiming an active timer or a crisis at another city",()=>
        {
            const string id="PublicOrderEffect_Neutral";
            var v=FieldView(0);var m=v.Meta;m.SandboxFrame=34;m.Turn=93;m.BridgeVersion=ArenaRelease.Current;
            DefinitionInspectionRequestDto Ask()=>new(){DefinitionType=DefinitionInspectionCodes.DefinitionTypeStatus,DefinitionName=id};
            MatchRulesSnapshotDto Rules()=>new(){GameId=m.GameId,LoadId=m.LoadId,SandboxFrame=37,ExtractedTurn=93,
                StabilityAndRevolution=new(){SettlementPublicOrderBrackets=[new(){DefinitionName=id,RangeMin=30,RangeMax=90,
                    RangeMinType="Exclude",RangeMaxType="Include",GenerateSettlementCrisis=false,DescriptorLines=["+1 Influence per Population"]}],
                    EmpireStabilityBrackets=[new(){DefinitionName="EmpireStability_Stable",RangeMin=30,RangeMax=90,RangeMinType="Exclude",RangeMaxType="Exclude"}]}};
            var q=Ask();var rules=Rules();
            string? Read()=>InspectionAndMetaToolHandler.ExplainStabilityBand(v,0,93,q,rules);
            string first=Read()!;
            Assert(first.Contains("T93 E0 F37") && first.Contains(id+" (30..90] | Crisis=no") && first.Contains("+1 Influence per Population") &&
                first.Contains("no status timer") && first.Contains("No order sent"),"Public rule target or endpoints changed.");
            q.DefinitionName="EmpireStability_Stable";
            Assert(Read()!.Contains("(30..90)") && !Read()!.Contains("Crisis="),"Empire and city bands were confused.");
            q=Ask();Assert(InspectionAndMetaToolHandler.ExplainStabilityBand(v,2,93,q,rules)==null &&
                InspectionAndMetaToolHandler.ExplainStabilityBand(v,0,92,q,rules)==null,"Foreign player accepted.");
            foreach(Action<DefinitionInspectionRequestDto> bad in new Action<DefinitionInspectionRequestDto>[]{
                o=>o.DefinitionName="PublicOrderEffect_unknown",o=>o.DefinitionName="PublicOrderEffect_Neutral\n",
                o=>o.ContextCityId="1",o=>o.ContextUnitId="2",o=>o.ContextArmyId="3",o=>o.DurationTurns=1,
                o=>o.ChoiceName="X",o=>o.ContextTileIndex=0,o=>o.DefinitionType="resource"}){
                q=Ask();bad(q);Assert(Read()==null,"Ambiguous or unrelated request redirected.");
            }
            q=Ask();
            foreach(Action<MatchRulesSnapshotDto> bad in new Action<MatchRulesSnapshotDto>[]{
                r=>r.GameId="other",r=>r.LoadId="other",r=>r.ExtractedTurn=94,r=>r.SandboxFrame=33,
                r=>r.StabilityAndRevolution.SettlementPublicOrderBrackets[0].RangeMax=null,
                r=>r.StabilityAndRevolution.SettlementPublicOrderBrackets[0].RangeMinType="Other",
                r=>r.StabilityAndRevolution.SettlementPublicOrderBrackets[0].GenerateSettlementCrisis=null,
                r=>r.StabilityAndRevolution.SettlementPublicOrderBrackets[0].DescriptorLines.Add("unsafe\nheader"),
                r=>r.StabilityAndRevolution.SettlementPublicOrderBrackets.Add(new(){DefinitionName=id})}){
                rules=Rules();bad(rules);Assert(Read()==null,"Invalid identity, event, range or modifier.");
            }
        });
        run("SR37-12 concordant current checks prevent a known invalid direct join without inferring movement or hidden blockers",()=>
        {
            var v=FieldView(3);var m=v.Meta;m.Turn=93;m.SandboxFrame=158;m.BridgeVersion=ArenaRelease.Current;
            var actor=v.Military.OwnArmies[0];actor.ArmyGuid=5008;actor.OwnerEmpireIndex=3;actor.TileIndex=1;
            var row=new BattleReinforcementDto{ArmyGuid=5008,EmpireIndex=3,OwnCandidate=true,IsVisibleToViewer=true,TileIndex=1,
                CanJoinHere=false,OrderCheckFrame=158,PositionJoinAllowed=false,PositionJoinCheckFrame=158,
                PositionJoinFailure=new(){EnumType="BattleReinforcementFailureFlags",MaskHex="0x1000",Names=["CannotJoinInnerAreaOfBattle"]}};
            var battle=new BattleCompleteState{BattleGuid=5275,BattleState="Siege",AttackerEmpireIndex=3,DefenderEmpireIndex=1,
                ViewerTurn=new(){EmpireIndex=3,OwnContenderVerified=true,BattleState="Siege"},Reinforcements=[row]};
            v.Military.ActiveBattles=[battle];
            string? Read()=>SimulationOrderToolHandler.DirectJoinRefusal(v,battle,row);
            string text=Read()!;
            Assert(text.Contains("T93 E3 F158") && text.Contains("OrderCheck=False") && text.Contains("No order sent") &&
                text.Contains("CannotJoinInnerAreaOfBattle"),"Missing scoped refusal or public failure.");
            row.PositionJoinFailure.Names=["OccupiedPosition"];row.PositionJoinFailure.MaskHex="0x10";
            Assert(!Read()!.Contains("Occupied") && !Read()!.Contains("0x"),"Nonpublic positional detail leaked.");
            row.PositionJoinCheckFrame=159;Assert(Read()==null,"A later position check was reused.");row.PositionJoinCheckFrame=158;
            row.OrderCheckFrame=157;Assert(Read()==null,"An older order check was reused.");row.OrderCheckFrame=158;
            row.PositionJoinAllowed=true;Assert(Read()==null,"Contradictory position used.");row.PositionJoinAllowed=false;
            row.CanJoinHere=null;Assert(Read()==null,"No order check changed to false.");
            row.CanJoinHere=true;Assert(Read()==null,"Positive order check changed to false.");row.CanJoinHere=false;
            row.IsVisibleToViewer=false;Assert(Read()==null,"Remote candidate disclosed.");row.IsVisibleToViewer=true;
            actor.OwnerEmpireIndex=1;Assert(Read()==null,"Foreign army used.");actor.OwnerEmpireIndex=3;
            battle.Reinforcements.Add(row);Assert(Read()==null,"Ambiguous army selected.");
        });
        run("SR37-21 combat army receipts accept the real player-view header only for the matching input and exact viewer",()=>
        {
            var v=FieldView(1);var m=v.Meta;m.Turn=93;m.SandboxFrame=198;m.BridgeVersion=ArenaRelease.Current;
            var army=v.Military.OwnArmies[0];army.ArmyGuid=2380;army.OwnerEmpireIndex=1;army.Column=2;army.Row=0;army.TileIndex=2;
            v.Military.ActiveBattles=[new(){BattleGuid=5275,BattleState="Siege"}];
            var call=new LlmToolCall{Name="view_panel",ArgumentsJson="""{"tab":"military","targetId":"range:2380:1"}"""};
            const string line="[Panel page 1/1]\n## Visible movement range · 1 turn(s) · armyId=2380 at (2,0)\r\n";
            string body=EmpireTurnToolSession.FramePlayerPanel(call,v,line);
            ArmyPanelReading? Receipt(string response)=>ToolDeliveryProof.Capture(response,1,93,v,v,call.Name,call.ArgumentsJson)?.ArmyPanel;
            Assert(body.StartsWith("[Player view T93 E1 F198]\n") && Receipt(body) is {Requested:1,Ambiguous:0} card &&
                card.Rows is [{Id:2380,Column:2,Row:0,Strength:null,UnitRatios:null,Speed:null}],
                "Real battle tag did not bind the single visible army.");
            string mixed=body+"\n[Panel input T93 E1 F198]\n";
            Assert(Receipt(mixed)==null && Receipt(body+body)==null && Receipt(body.Replace("E1","E0"))==null &&
                Receipt(body.Replace("F198","F197"))==null && Receipt(body.Replace("T93","T92"))==null &&
                Receipt(body.Replace("Player view","Panel input"))==null && Receipt(line)==null,"Ambiguous player stamp accepted.");
            v.Military.ActiveBattles.Clear();
            Assert(Receipt(body)==null && Receipt(EmpireTurnToolSession.FramePlayerPanel(call,v,line))?.Rows.Length==1,
                "Battle stamp accepted outside combat or regular view lost.");
        });
        run("SR37-12 closed battle panel captures only the matching displayed result, including a zero-round retreat",()=>
        {
            var v=FieldView(2);var m=v.Meta;m.Turn=93;m.SandboxFrame=140;m.BridgeVersion=ArenaRelease.Current;
            v.Military.ActiveBattles=[new(){BattleGuid=5064}];
            var note=new TurnNotificationDto{Category="BattleAftermath",DataType="BattleAftermathNotificationData",
                NotificationId=556,ViewerEmpireIndex=2,ObservedAtTurn=93,FirstSeenTurn=93,IsNewThisTurn=true,
                Payload=new(){{"BattleGUID",5225UL},{"WasSiege",false},{"WasAmbush",false},{"NumberOfRounds",0},
                    {"AttackerEmpireIndex",0},{"DefenderEmpireIndex",2},{"DefenderResult","Defeat"},
                    {"DefenderUnits",1},{"DefenderDeadUnits",0},{"VictoryType","Retreat"}}};
            foreach(var kv in note.Payload)note.Fields[kv.Key]=Convert.ToString(kv.Value,System.Globalization.CultureInfo.InvariantCulture)!;
            v.EventsAndNotifications.RecentNotifications=[note];
            v.EventsAndNotifications.NotificationCount=1;
            string line=HumankindArena.CliHost.EnginePanelInspector.RenderBattleTurnPanelForPolicy(v,"5225",null);
            const string input="""{"tab":"military","targetId":"battle:5225"}""";
            const string header="[Player view T93 E2 F140]\n[Panel page 1/1]\n";
            string page=header+line;
            ClosedBattleReading? Read(string text,string arguments=input)=>ToolDeliveryProof.Capture(text,2,93,v,v,"view_panel",arguments)?.ClosedBattle;
            var seen=Read(page);
            Assert(seen is {Viewer:2,Turn:93,Frame:140,Id:5225,Result:"Defeat",Resolution:"Retreat",Rounds:0,SideLosses:0,SideUnits:1} &&
                !JsonSerializer.Serialize(seen).Contains("556"),"Closed panel not bound to own observed facts.");
            Assert(Read(page.Replace("0/1","1/1"))==null && Read(page.Replace("F140","F141"))==null &&
                Read(page,input.Replace("5225","5224"))==null && Read(page,input.Replace("military","notes"))==null &&
                Read(page+"\n"+line)==null && Read(page,"{}")==null && Read(page,header)==null,"Altered or ambiguous card accepted.");
            note.ViewerEmpireIndex=0;Assert(Read(page)==null,"Foreign verdict accepted.");note.ViewerEmpireIndex=2;
            v.Military.ActiveBattles.Add(new(){BattleGuid=5225});Assert(Read(page)==null,"Active event relabelled as completed.");
        });
        run("SR37-12 a finished unit in the player's active round gets a unit reason without querying the engine",()=>
        {
            var v=FieldView(2);v.Meta.Turn=93;v.Meta.SandboxFrame=153;v.Meta.BridgeVersion=ArenaRelease.Current;
            var u=new BattleReportUnitDto{BattleUnitGuid=5193,EmpireIndex=2,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true,
                IsUndeployed=false,IsDead=false,BattleUnitState="Deployed",CanAttack=false,ViewerTurn=new(){IsTurnFinished=true}};
            var combat=new BattleCompleteState{BattleGuid=5064,BattleState="ContenderRound",AttackerEmpireIndex=2,
                DefenderEmpireIndex=0,CurrentRound=4,EmpirePlayingIndex=2,
                ViewerTurn=new(){EmpireIndex=2,PlayerControlEnabled=true,ForceAIControl=false,OwnContenderVerified=true,
                    OwnGroupRole="Attacker",CurrentTurn=1,BattleState="ContenderRound",VisibleArenaTiles=[1]},
                Report=new(){Available=true,SimulationBattleState="ContenderRound",RoundCount=4,Units=[u]}};
            v.Military.ActiveBattles=[combat];
            var cursor=0;
            ToolProcessOutcome Read()=>LiveBattleChoices.ReadAsync(v,2,93,["battle","5064","unit","5193","targets"],"1",
                (_,_)=>{cursor++;return Task.FromResult<BattleCellResult?>(null);},default).GetAwaiter().GetResult();
            var r=Read();
            Assert(!r.Succeeded && r.Feedback.Contains("reason=unit_finished") && r.Feedback.Contains("battle:5064:roster") &&
                !r.Feedback.Contains("wrong_phase") && cursor==0 && r.AuditedActions.Count==0,"Wrong action or phase guidance.");
            combat.EmpirePlayingIndex=0;Assert(!Read().Feedback.Contains("unit_finished"),"Peer active.");
            combat.EmpirePlayingIndex=2;u.EmpireIndex=0;Assert(!Read().Feedback.Contains("unit_finished"),"Peer unit.");
            u.EmpireIndex=2;u.IsVisibleToViewer=false;Assert(!Read().Feedback.Contains("unit_finished"),"Hidden unit.");
            u.IsVisibleToViewer=true;combat.Report.Units.Add(u);
            Assert(!Read().Feedback.Contains("unit_finished") && cursor==0,"Ambiguous actor.");
        });
        run("SR37-19 empire decisions and catalog pages stay interactive while a different empire plays a tactical turn",()=>
        {
            LlmToolCall View(string input)=>new(){Name="view_panel",ArgumentsJson=input};
            bool Passive(params LlmToolCall[] calls)=>EmpireTurnToolSession.RoundWasPassiveWait(new(){ToolCalls=calls.ToList()},null,null,false,false);
            var status=View("""{"tab":"military","targetId":"battle:5064"}""");
            var city=View("""{"page":2,"tab":"cities","targetId":"903:catalog"}""");
            Assert(Passive(status) && Passive() && !Passive(city) && !Passive(status,city) &&
                !Passive(View("""{"tab":"diplomacy","targetId":"3"}""")) &&
                !Passive(View("""{"tab":"military","targetId":"battle:5064:targets"}""")) &&
                !Passive(View("""{"tab":"military","targetId":"battle:5064","page":2}""")) &&
                !Passive(View("""{"tab":"military","targetId":"battle:0"}""")) &&
                !Passive(View("""{"tab":"military","tab":"cities","targetId":"battle:5064"}""")) &&
                !Passive(new LlmToolCall{Name="map_route"}) && !Passive(new LlmToolCall{Name="battle_preview"}),
                "A productive read was incorrectly classified as a battle status poll.");
            var v=FieldView(2);var b=new BattleCompleteState{BattleGuid=5064,BattleState="ContenderRound",CurrentRound=4,
                AttackerEmpireIndex=2,DefenderEmpireIndex=0,EmpirePlayingIndex=0,
                ViewerTurn=new(){EmpireIndex=2,BattleState="ContenderRound",OwnContenderVerified=true,CurrentTurn=1,
                    RequireManualBattles=true,PlayerControlEnabled=true,ForceAIControl=false,OwnGroupRole="Attacker"}};
            v.Military.ActiveBattles=[b];
            bool Wait()=>EmpireTurnToolSession.OnlyWaitingBattles(new(){ToolCalls=[status]},v,2);
            Assert(Wait(),"A genuine opponent wait should still avoid repeated requests.");
            b.EmpirePlayingIndex=2;Assert(!Wait(),"Player's turn cannot wait.");b.EmpirePlayingIndex=0;
            b.BattleGuid=5225;Assert(!Wait(),"A different battle was used to wait.");b.BattleGuid=5064;
            v.Military.ActiveBattles.Add(b);Assert(!Wait(),"Ambiguous battle waited.");
        });
        run("SR37-14 native trade targets keep a nullable verdict and failure flags consistent before display",()=>
        {
            var row=new LeechTargetPreviewDto{TileIndex=1,Column=1,Row=0,CanLeech=true,FailureFlags="None"};
            var answer=new NativeCombatQueryResponse{Selection=new(){Kind=CombatPreviewChecks.LeechTargetsKind,ArmyGuid=4500,TerritoryIndex=40},
                Succeeded=true,RequestStatus="Completed",LeechTargets=new(){ArmyGuid=4500,TerritoryIndex=40,Targets=[row]}};
            bool Ok(bool? value,string? status)
            {
                row.CanLeech=value;row.FailureFlags=status;
                return HumankindArena.CliHost.NativeCombatPreviewPanels.ConsistentLeechFlags(answer);
            }
            Assert(Ok(null,null) && Ok(true,"None") && Ok(false,"InvalidPosition") &&
                Ok(false,"InvalidPosition|OutOfRange") && Ok(false,"0x200000"),"Valid status or withheld evidence changed.");
            Assert(!Ok(true,null) && !Ok(false,null) && !Ok(null,"None") && !Ok(false,"None") &&
                !Ok(true,"InvalidPosition") && !Ok(false,"") && !Ok(false,"0x0") && !Ok(false,"none") &&
                !Ok(false,"None|InvalidPosition") && !Ok(false,"OutOfRange||Other") && !Ok(false,"HiddenArmy") &&
                !Ok(false,"InvalidPosition\nprivate text"),"Contradictory or private flags would reach a player.");
            string shown=HumankindArena.CliHost.NativeCombatPreviewPanels.Format(FieldView(2),answer);
            Assert(shown.Contains("unavailable") && !shown.Contains("private text") && !shown.Contains("CanLeech="),
                "An invalid target row leaked.");
            answer.LeechTargets.Targets.Clear();
            Assert(HumankindArena.CliHost.NativeCombatPreviewPanels.ConsistentLeechFlags(answer),
                "A legitimate empty list was lost.");
        });
    }
}