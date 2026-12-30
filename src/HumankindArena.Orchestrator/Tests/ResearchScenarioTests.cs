using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResearchScenarioTests(Action<string,Action> Run)
    {
        Run("Replay verifies both fixed-point stocks on the actual economy line every turn",()=>
        {
            var v=FieldView(0);
            v.Economy.MoneyStockExact=-16488.629m;
            v.Economy.InfluenceStockExact=0.001m;
            var values=Tools.PlayerCounters.Read(v);
            string Header(decimal cash,decimal influence)=>
                $"**Macro Yields & Stocks**: Money=`{cash:0.0##}` | Influence=`{influence:0.0##}`";
            var good=Header(values.Money!.Value,values.Influence!.Value);
            Assert(PlayerChangesReplay.ContainsStocks(good,values),"Exact negative stock lost.");
            var history=new PlayerChangesReplay();
            foreach(var (turn,load,tick) in new[]{(35,"a",400),(36,"b",401),(37,"b",402),(38,"b",1)})
            {
                v.Meta.LoadId=load;v.Meta.Turn=turn;v.Meta.SandboxFrame=tick;
                history.Observe(v,good,"");
            }
            Assert(history.ToString().StartsWith("Player transitions=1,"),"Reload or reversed frame counted as live change.");
            Assert(!PlayerChangesReplay.ContainsStocks(Header(-16488.6m,0m)+"\n"+good,values) &&
                !PlayerChangesReplay.ContainsStocks(Header(-16488.629m,0m),values),
                "Accepted rounded or stale stock, or another line.");
        });
        Run("Only eligible openings contribute to tool counts, with complete unique palettes",()=>
        {
            var tally=new OpeningPalette();
            var palette=TurnToolCatalog.EvaluateDynamicPalette(FieldView(0),new HashSet<string>());
            tally.Add(30,0,false,palette);
            Assert(tally.Checked==0 && tally.Available==0,"Inactive seat included.");
            tally.Add(30,1,true,palette);
            Assert(tally.Checked==1 && tally.Available==palette.ActiveToolNames.Count,"Missing active tool.");
            try {tally.Add(30,1,true,palette);throw new Exception("Duplicate sample.");}
            catch(InvalidDataException){}
            palette.ActiveToolNames.Remove("view_panel");
            try {tally.Add(31,1,true,palette);throw new Exception("Missing fixed tool.");}
            catch(InvalidDataException){}
        });
        Run("Model progress is single-seat, atomic and contains no player content",()=>
        {
            var tmp=Directory.CreateTempSubdirectory();
            try
            {
                var root=tmp.FullName;
                var path=Path.Combine(root,"turns","turn_0030","empire_2");
                var file=Path.Combine(path,"seat_progress.json");
                Directory.CreateDirectory(path);
                var m=new TurnMetaAndVictoryState{Turn=30,EmpireIndex=2,GameId="g",LoadId="l",EmpireName="never-in-progress"};
                using (var obs=new SeatTurnProgress(root,m,3,true))
                {
                    obs.Mark(SeatTurnProgress.State.Request,1,0);
                    obs.Mark(SeatTurnProgress.State.Executing,1,0);
                    obs.Complete(new EmpireTurnSessionResult{TotalRounds=2,VerifiedSucceededActions=3,
                        CalledEndTurnCleanly=true,TurnSummary="never-in-progress"},true);
                }
                string json=File.ReadAllText(file);
                using var data=System.Text.Json.JsonDocument.Parse(json);
                var v=data.RootElement;
                Assert(v.GetProperty("Seat").GetInt32()==2 && v.GetProperty("Reply").GetBoolean() &&
                    v.GetProperty("Stage").GetString()=="Submitted" && v.GetProperty("Verified").GetInt32()==3 &&
                    v.GetProperty("Round").GetInt32()==2 && !json.Contains("never-in-progress"),"Unscoped progress.");
                using (var obs=new SeatTurnProgress(root,m,4,true))obs.Mark(SeatTurnProgress.State.Request,1,0);
                Assert(File.ReadAllText(file).Contains("Interrupted") && Directory.GetFiles(path).Length==1,"Stale live request.");
                m.EmpireIndex=3;
                using (var obs=new SeatTurnProgress(root,m,4,true))obs.Mark(SeatTurnProgress.State.Request,1,0);
                Assert(!Directory.Exists(Path.Combine(root,"turns","turn_0030","empire_3")),"Unexpected directory.");
            }
            finally {tmp.Delete(true);}
        });
        Run("Experiment order list permits player-visible preparations, not administrative actions",()=>
        {
            bool Allowed(string op,int target=3)=>new PreparationOrder{
                Seat=1,Tool="diplomacy",Args=new(){{"empireId",target.ToString()},{"action",op}}}.IsValid(4,300);
            Assert(Allowed("DeclareFormalWar") && Allowed("DeclareSurpriseWar") && Allowed("ProposeEndWarTreaty") &&
                !Allowed("DeclareForcedWar") && !Allowed("DeclareFormalWar",1) && !Allowed("DeclareFormalWar",4) &&
                !Allowed("ForceWhitePeace") && Allowed("SignTreaty") && !Allowed("FirstMeet"),"Wrong war or treaty controls.");
            var orphan=new PreparationOrder{Seat=1,Tool="diplomacy",Args=new(){{"empireId","3"},{"action","SignTreaty"}}};
            bool refused=false;
            try {PreparationOrder.ValidateOfferSteps([orphan],4);} catch(InvalidDataException){refused=true;}
            Assert(refused,"A structurally valid signature cannot answer a saved proposal.");
            var step=new PreparationOrder{Seat=2,Turn=89,Tool="enact_civic",Args=new(){{"civic","Civics_Economy02"},{"choice","1"}}};
            Assert(step.IsValid(4,89) && step.IsValid(4) && !step.IsValid(4,90),"Civic setup stage.");
            step.Args.Add("override","true");
            Assert(!step.IsValid(4,89),"Extra fields accepted.");
            var act=new PreparationOrder{Seat=2,Tool="army_upkeep",Args=new(){{"op","heal"},{"armyId","100"},{"units","24,25"}}};
            Assert(act.IsValid(4,90),"Own unit preparation rejected.");
            act.Args["op"]="disband";
            Assert(!act.IsValid(4,90),"Roster manipulation enabled outside the reviewed actions.");
        });
        Run("Starting conditions distinguish peace-time combat, formal war and simultaneous battles",()=>
        {
            var rows=Enumerable.Range(0,4).ToDictionary(i=>i,TacticalView);
            var r=new SeatConditions{Seat=1,MinActiveBattles=1,MinWars=0,AtPeaceWith=[2],MinWarSupport=new(){{2,55}}};
            rows[1].Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,DiplomaticState="Peace",MyWarSupport=55,IsAtWar=false}];
            var plan=new ScenarioPlan{SeatCount=4,SourceTitle="Test",SourceTurn=127,TargetTurn=127,Require=[r]};
            plan.Validate();
            Assert(!plan.Check(rows).Any(),"Skirmish required formal war.");
            r.MinActiveBattles=2;r.MinWars=1;r.MinWarSupport[2]=55.001m;
            Assert(plan.Check(rows).Count()==3,"Expected three separate failures.");
            r.MinWars=4;
            try {plan.Validate();throw new Exception("Impossible war count.");} catch(InvalidDataException){}
        });
        Run("Opening fingerprint recognizes offers, choices, territory affiliations and own mercenary expiry",()=>
        {
            var rows=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            var v=rows[1];
            string Key()=>ScenarioPlan.Fingerprint(rows);
            string hash=Key();
            void Diff(string label){string next=Key();Assert(hash!=next,label);hash=next;}
            v.EventsAndNotifications.PendingNarrativeEvents.Add(new(){DefinitionName="A",EventGuid=44,Choices={new(){ChoiceIndex=0,IsAvailable=true}}});
            Diff("Narrative event absent.");
            v.CultureAndCivics.ActiveOsmosisEvents.Add(new(){PlayerEventId="osmosis:opaque",SettlementGuid=10});
            Diff("Osmosis absent.");
            v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=3,PendingAgreementProposition=new(){Category="Information",
                Status="Proposed",SignerEmpireIndex=1,InitiatorEmpireIndex=3}});
            Diff("Agreement absent.");
            v.Diplomacy.MajorRelations.Last().PendingAgreementProposition.Bribe=17;
            Diff("Counter amount absent.");
            v.Settlements.Add(new(){SettlementGuid=27,MainTerritoryIndex=51});
            Diff("Settlement absent.");
            v.Settlements.Last().AttachedTerritoryIndices.Add(52);
            Diff("Land change absent.");
            v.Economy.MercenaryInfos.Add(new(){ArmyGuid=33,RenterEmpireIndex=1,NumberOfTurnRemaining=2});
            Diff("Contract absent.");
            v.Economy.MercenaryInfos.Last().NumberOfTurnRemaining=1;
            Diff("Contract expiry absent.");
            v.Meta.SandboxFrame++;v.Meta.LoadId="changed";
            Assert(hash==Key(),"Incidental frame keys used.");
        });
        Run("Additional native phase recordings are based on actual participant changes",()=>
        {
            var rows=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            Assert(NativeJourney.BattleSignature(rows)==null,"Idle frame classified as a battle.");
            rows[1]=TacticalView(1);
            string? first=NativeJourney.BattleSignature(rows);
            rows[1].Meta.SandboxFrame++;
            Assert(first!=null && first==NativeJourney.BattleSignature(rows),"Unchanged battle repeated.");
            rows[1].Military.ActiveBattles[0].CurrentRound++;
            Assert(first!=NativeJourney.BattleSignature(rows),"New round missed.");
        });
    }
}
