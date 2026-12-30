using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureStrike17Tests(Action<string, Action> Run)
    {
        Run("Unread tactical measurements remain null on the wire alongside explicit zeros and false",()=>
        {
            void Missing<T>(T row,params string[] names)
            {
                var wire=System.Text.Json.JsonSerializer.SerializeToElement(row);
                foreach(var name in names)
                    Assert(wire.GetProperty(name).ValueKind==System.Text.Json.JsonValueKind.Null,
                        typeof(T).Name+"."+name+" manufactured a default reading.");
            }
            Missing(new BattleReportDto(),"RoundCount","MaximumRoundPerTurn","BattleActionCount",
                "WaitingForThirdPartyReinforcement");
            Missing(new BattleViewerTurnDto(),"ConfirmationTimeLimitSeconds","DeployedUnitThisRound");
            Missing(new BattleViewerUnitTurnDto(),"MovementRatio","AttackRange","VisionRange","BaseStrength",
                "BaseStrengthExact","DamageResistance","VeterancyLevel","IsTurnFinished");
            Missing(new BattleReportUnitDto(),"HealthRatio","HealthMax","CombatStrength","CombatStrengthExact",
                "AttackDamage","UnitsKilled","AtSea","CanAttack","IsRangedUnit","IsFortified");
            Missing(new BattleExternalSupportDto(),"UnitCount","HealthRatio","CombatStrength","AttackRange","LockedByBattle");
            Missing(new VisibleFortification(),"HealthRatio");
            Missing(new BombardResultDto(),"HasFortification","FortificationDamageMinimum","FortificationDamageMaximum");
            Missing(new BattlePreviewModifierDto(),"Value");
            Missing(new BattleInstantForecastDto(),"TotalFortificationDamage");
            Missing(new BattlePreviewUnitLossDto(),"HealthRatio","IsRanged","CanRetaliate");

            var observed=new BattleReportUnitDto{TileIndex=0,HealthRatio=0,AttackDamage=0,UnitsKilled=0,
                IsRangedUnit=false,CanAttack=false,ViewerTurn=new(){MovementRatio=0,DamageResistance=-1}};
            var wire=System.Text.Json.JsonSerializer.SerializeToElement(observed);
            Assert(wire.GetProperty("UnitsKilled").GetSingle()==0 && wire.GetProperty("HealthRatio").GetSingle()==0 &&
                wire.GetProperty("AttackDamage").GetSingle()==0 && !wire.GetProperty("CanAttack").GetBoolean() &&
                !wire.GetProperty("IsRangedUnit").GetBoolean() && wire.GetProperty("TileIndex").GetInt32()==0 &&
                wire.GetProperty("ViewerTurn").GetProperty("MovementRatio").GetSingle()==0 &&
                wire.GetProperty("ViewerTurn").GetProperty("DamageResistance").GetSingle()==-1,
                "A genuine zero, false or signed modifier disappeared.");
        });

        Run("Visible battle totals require complete readings and never print arbitrary diagnostics",()=>
        {
            var view=TacticalView();
            var b=view.Military.ActiveBattles.Single();
            var u=b.Report.Units.First();
            string Panel()=>EnginePanelInspector.InspectPanel(view,"military","battle:99:roster");
            string Prompt()=>EnginePanelInspector.FormatBattleReportPromptSuffix(b,view.Meta.EmpireIndex);
            Assert(Panel().Contains("MovementRatio=unknown") && Prompt().Contains("/Kills=Unknown"),Panel()+Prompt());
            u.UnitsKilled=0;u.ViewerTurn.MovementRatio=0;u.ViewerTurn.DamageResistance=-1;
            u.CanAttack=false;u.HealthRatio=0;u.HealthMax=0;
            Assert(Prompt().Contains("/Kills=Unknown"),Prompt());
            b.Report.Units.Last().UnitsKilled=0;
            Assert(Prompt().Contains("/Kills=0") && Panel().Contains("HP=0% MaxHP=0") &&
                Panel().Contains("MovementRatio=0") && Panel().Contains("Resistance=-1") &&
                Panel().Contains("CanAttack=False"),Panel()+Prompt());
            b.Report.Warnings.Add("private operator text");
            b.Report.Warnings.Add(BattleReportReadings.PartialRoster);
            var combined=Panel()+Prompt();
            Assert(combined.Contains(BattleReportReadings.PartialRoster) && combined.Contains("OwnRoster=Incomplete") &&
                combined.Contains("/Kills=Unknown") && !combined.Contains("private operator text"),combined);
        });

        Run("Military FixedPoint display keeps zero, missing and high-precision observations separate",()=>
        {
            var a=new ArmyCompleteState{MovementSpeed=4,CombatStrength=2097152};
            var unit=new UnitCompleteState{MovementRatio=1f};
            a.Units.Add(unit);
            Assert(a.CombatStrengthExact==null && a.HealthRatio==null && unit.HealthRatio==null &&
                unit.LandSpeed==null && unit.AttackRange==null && unit.LandCombatStrength==null,
                "A missing native value became zero or a Single was presented as an exact reading.");
            Assert(EnginePanelInspector.FormatUnitMovement(a,unit)=="Unknown" &&
                EnginePanelInspector.FormatArmyMpDisplay(1,null)=="Unknown","Army speed replaced a missing unit speed.");
            unit.LandSpeed=0;unit.LandCombatStrength=0;
            Assert(EnginePanelInspector.FormatUnitMovement(a,unit)=="0.0/0.0" && ViewerUnitFacts.LandStrength(a)=="0",
                "A legitimate zero speed or strength was overwritten.");
            const decimal exact=2097151.9990234375m;
            a.CombatStrengthExact=exact;
            var b=new ArmyCompleteState{CombatStrength=0,CombatStrengthExact=0};
            Assert(ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)=="2097151.9990234375" &&
                ViewerUnitFacts.TotalStrength([a,b])=="2097151.9990234375","A near-endpoint strength was rounded away.");
            b.CombatStrength=null;b.CombatStrengthExact=null;
            Assert(ViewerUnitFacts.TotalStrength([a,b])=="Unknown","Missing formation counted as zero.");
            var view=FieldView();
            var roster=view.Military.OwnArmies.Single();
            roster.CombatStrengthExact=exact;
            roster.Upkeep=0;roster.UpkeepExact=0.125m;
            var panel=EnginePanelInspector.InspectPanel(view,"military",null);
            Assert(panel.Contains("2097151.9990234375") && panel.Contains("0.125/t"),panel);
        });

        Run("Nonparticipants lose exact siege values in both public markers and settlement joins",()=>
        {
            var v=FieldView();
            var marker=new SiegeSummaryDto{TileIndex=2,Column=2,Row=0,BesiegerEmpireIndex=0,DefenderEmpireIndex=2,
                IsVisibleToViewer=true,SettlementFortificationExact=0m,BesiegersCombatStrengthExact=8.125m,
                DefendersCombatStrengthExact=10.5m};
            v.Military.ActiveSieges.Add(marker);
            var city=new SettlementCompleteState{ActiveSiege=new SiegeSummaryDto{BesiegerEmpireIndex=0,DefenderEmpireIndex=2,
                BesiegersCombatStrengthExact=123.5m,DefendersCombatStrengthExact=0m,SettlementFortificationExact=0.125m}};
            v.Settlements.Add(city);
            BattlefieldVisibility.Project(v);
            Assert(marker.BesiegersCombatStrengthExact==null && marker.DefendersCombatStrengthExact==null &&
                marker.SettlementFortificationExact==null && city.ActiveSiege.BesiegersCombatStrengthExact==null &&
                city.ActiveSiege.DefendersCombatStrengthExact==null && city.ActiveSiege.SettlementFortificationExact==null,
                "Auxiliary siege data exposed a private quantity.");
            var publicRow=city.ActiveSiege;
            publicRow.TileIndex=publicRow.Column=2;publicRow.Row=0;publicRow.IsVisibleToViewer=true;
            marker.ViewerRole=publicRow.ViewerRole="ThirdPartyVisible";
            bool Safe()=>BattleScope.IsSafe(v,new(){0,1,2});
            Assert(Safe(),"The redacted public row must remain usable.");
            marker.SettlementFortificationExact=0m;
            Assert(!Safe(),"An unseen exact zero disclosed settlement defenses.");
            marker.SettlementFortificationExact=null;
            publicRow.BesiegersCombatStrengthExact=2.125m;
            Assert(!Safe(),"The city join bypassed the exact-value check.");
        });

        Run("Reinforcement distances use each seat's observed marker and never infer direct admission", () =>
        {
            for(int me=0;me<4;me++)
            {
                var v=FieldView(me);
                var b=TacticalView(me).Military.ActiveBattles.Single();
                b.ViewerTurn.OwnContenderVerified=true;
                b.BattleTileIndex=b.BattleColumn=b.BattleRow=0;
                v.Military.ActiveBattles.Add(b);
                var candidate=new BattleReinforcementDto{ArmyGuid=33,TileIndex=0,EmpireIndex=me,
                    OwnCandidate=true,IsVisibleToViewer=true};
                b.Reinforcements.Add(candidate);
                int calls=0;
                void Read()=>ViewerArmyProjection.ReadMarkerDistances(v,(from,to)=>
                {
                    calls++;
                    return from==0&&to==0?0:from==0&&to==2?2:int.MaxValue;
                });
                Read();
                Assert(candidate.DistanceToBattle==0 && candidate.CanJoin==null,"The observed zero is not a join permission.");
                b.BattleTileIndex=b.BattleColumn=2;
                Read();
                Assert(candidate.DistanceToBattle==2 && calls==2,"The visible battle marker changed.");
                v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
                Read();
                Assert(candidate.DistanceToBattle==null && calls==2,"Fogged marker reached the native distance query.");
                v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
                b.ViewerTurn.EmpireIndex=(me+1)%4;
                Read();
                Assert(candidate.DistanceToBattle==null && calls==2,"Another participant's marker was used.");
                var army=v.Military.VisibleForeignArmies.Single();
                army.MinDistanceToOwnArmy=1;army.IsAdjacentToViewerArmy=true;army.Domain="Water";
                var text=EnginePanelInspector.InspectPanel(v,"military",null);
                Assert(text.Contains("AdjacentOwnArmy=True") && text.Contains("Atk=UNKNOWN") &&
                    army.CanBeAttackPreviewTarget==null && army.AttackPreviewUnavailableReason==null,text);
            }
        });

        Run("Repeated read diagnostics are player-local and reset only on a successful identical input",()=>
        {
            var a=new PlayerReadFeedback();
            var b=new PlayerReadFeedback();
            var call=new LlmToolCall{Name="battle_preview",ArgumentsJson="""{"armyId":"6","forcedPenultimateTile":603}"""};
            Assert(a.Observe(call,false)=="" && b.Observe(call,false)=="","Shared failure count.");
            call.ArgumentsJson="""{"forcedPenultimateTile":603, "armyId":"6"}""";
            Assert(a.Observe(call,false).Contains("failed 2 times"),"Same failure was not recognized.");
            call.ArgumentsJson="""{"forcedPenultimateTile":604, "armyId":"6"}""";
            Assert(a.Observe(call,false)=="" && a.Observe(call,true)=="" && a.Observe(call,false)=="","Changed input or success retained failure count.");
            call.Name="battle_command";
            Assert(a.Observe(call,false)=="" && a.Observe(call,false)=="","An order was labelled a read.");
        });
        Run("Failed approach uses observed map edges only and never suggests a hidden or stale position",()=>
        {
            var v=FieldView();
            v.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=1,Column=1,Row=0});
            v.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=3,Column=3,Row=0});
            var q=new BattlePreviewRequestDto{ExpectedGameId=v.Meta.GameId,ExpectedLoadId=v.Meta.LoadId,
                ExpectedTurn=v.Meta.Turn,ArmyGuid=33,TargetArmyGuid=500,
                Approach=new(){MaxTurns=1,ForcedPenultimateTile=0}};
            string Show()=>PlayerReadFeedback.Approach(v,q);
            string text=Show();
            Assert(text.Contains("1 (1,0)") && !text.Contains("(3,0)") && text.Contains("penultimate tile 0"),text);
            q.ExpectedLoadId="old";
            Assert(Show()=="","Wrong load.");
            q.ExpectedLoadId=v.Meta.LoadId;
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(Show()=="","A contact under fog named the target.");
        });
        Run("T252 distinguishes excess selected units, an unknown position and a missing native reply",()=>
        {
            var v=FieldView();
            int sent=0;
            ToolProcessOutcome Read(string id)=>LiveStrikePanel.ReadAsync(v,1,127,id,null,(q,ct)=>
            {
                sent++;
                return Task.FromResult<StrikeAnswer?>(null);
            },default).GetAwaiter().GetResult();
            var bad=Read("bombard:artillery_strike:33:31,32:2:0");
            Assert(bad.ErrorCode=="SelectUnit" && bad.Feedback.Contains("exactly one") && sent==0,"Missing exact cardinality.");
            Assert(Read("bombard:artillery_strike:33:32:3:0").ErrorCode=="PreviewPositionUnavailable" &&
                Read("bombard:artillery_strike:33:32:1:0").ErrorCode=="PreviewTargetUnconfirmed" && sent==0,
                "Queried an unobserved or unidentified position.");
            var none=Read("bombard:artillery_strike:33:32:2:0");
            Assert(!none.Succeeded && none.Feedback.Contains("Reason unknown") && sent==1 &&
                none.AuditedActions.Count==0,"No safe preview turned into a definite refusal.");
            var foe=v.Military.VisibleForeignArmies[0];
            foe.IsInvisible=true;
            var concealed=Read("bombard:artillery_strike:33:32:2:0");
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Military.VisibleForeignArmies.Clear();
            var empty=Read("bombard:artillery_strike:33:32:2:0");
            Assert(sent==1 && empty.Feedback==concealed.Feedback && empty.ErrorCode==concealed.ErrorCode,
                "A concealed contact changed preview feedback.");
        });

        Run("Strike preview blocks empty and disguised targets without blocking a visible position order",()=>
        {
            var v=FieldView();
            Assert(StrikePreviewRules.Select(v,"air_strike",700,[71],1)==null,
                "A squadron without a primary ground target enabled reconnaissance.");
            var tile=v.Map.ExploredHexTiles[2];
            var formation=v.Military.VisibleForeignArmies.Single();
            StrikeSelection? Select()=>StrikePreviewRules.Select(v,"artillery_strike",33,[32],2);
            var first=Select();
            Assert(first!=null && StrikePreviewRules.Current(v,first),"An observed army may be previewed.");
            formation.IsInvisible=true;
            Assert(Select()==null && !StrikePreviewRules.Current(v,first!),"Hidden army became a target.");
            formation.IsInvisible=null;tile.VisibleArmyGuid=0;
            Assert(Select()==null,"An unbound contact authorized a preview.");
            v.Military.VisibleForeignArmies.Clear();
            var args=StrikePreviewRules.Parameters("artillery_strike",33,[32],2);
            Assert(Select()==null && FieldOperationRules.Check(v,"artillery_strike",args)==null,
                "Do not use an empty position to query for hidden targets or pre-empt the position order.");
            tile.TerritoryIndex=8;tile.DistrictName="Plant";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=8,OwnerEmpireIndex=2});
            Assert(Select()!=null,"An independently observed district was dropped.");
            tile.VisibilityState="Detected";
            Assert(Select()==null,"Detection alone cannot authorize a world preview.");
        });

        Run("Native strike types, valid zero damage, actual rejection flags and observed formation labels survive inspection",()=>
        {
            var v=FieldView();
            var army=v.Military.VisibleForeignArmies.Single();
            army.Name="Harbor Guard";
            army.Units.Add(new(){AntiAirCombatStrength=0});
            army.Units.Add(new(){AntiAirCombatStrength=5.75f});
            foreach(var (op,type,parent,id) in new (string,string,ulong,ulong)[]{
                ("artillery_strike","ArtilleryStrike",33,32),("air_strike","AirStrike",700,71),
                ("missile_strike","MissileStrike",701,73),("nuclear_strike","NuclearStrike",701,73)})
            {
                var q=StrikePreviewRules.Select(v,op,parent,[id],2)!;
                var a=new StrikeAnswer{Selection=q,SandboxFrame=v.Meta.SandboxFrame,Preview=new()
                {
                    Available=true,IsValid=true,DamageActionType=type,AttackerEmpireIndex=1,
                    CenterTileIndex=2,FailureFlags="None",
                    FailureMasks=[new(){EnumType="ArmyActionFailureFlags_Part1",MaskHex="0x0",Names=[]},
                                  new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex="0x0",Names=[]}],
                    Results={new(){TargetEntityType="Army",TileIndex=2,EntityGuid=500,EmpireIndex=2,
                                   HealthDamageMinimum=0,HealthDamageMaximum=0}}
                }};
                var p=a.Preview;
                var r=p.Results.Single();
                r.EntityName=StrikePreviewRules.ObservedName(v,q,r);
                ToolProcessOutcome Inspect()=>LiveStrikePanel.ReadAsync(v,1,127,$"bombard:{op}:{parent}:{id}:2:0",null,
                    (_,_)=>Task.FromResult<StrikeAnswer?>(a),CancellationToken.None).GetAwaiter().GetResult();
                var result=Inspect();
                Assert(result.Succeeded && result.Feedback.Contains("Harbor Guard") && result.Feedback.Contains("0–0") &&
                    result.AuditedActions.Count==0 && (op=="artillery_strike" ||
                    result.Feedback.Contains("#1 0, #2 5.75") && result.Feedback.Contains("Interception unknown")),result.Feedback);
                r.FortificationDamageMinimum=0;r.FortificationDamageMaximum=0;
                Assert(!Inspect().Succeeded,"A missing wall status authorized a damage reading.");
                r.HasFortification=false;
                Assert(!Inspect().Succeeded,"An explicit absence of walls authorized a damage reading.");
                r.HasFortification=true;
                Assert(Inspect().Succeeded,"Observed zero wall damage was dropped.");
                r.FortificationDamageMinimum=r.FortificationDamageMaximum=null;r.HasFortification=null;
                p.DamageActionType="Artillery";
                Assert(!Inspect().Succeeded,"Ability tag accepted as a damage type.");
                p.DamageActionType=type;r.EntityName="different contact";
                Assert(!Inspect().Succeeded,"Unverified name escaped the preview.");
                r.EntityName=army.Name;p.AntiAirDefenderCombatStrength=5.75m;
                Assert(!Inspect().Succeeded,"A matching visible defense permitted a private total.");
                p.AntiAirDefenderCombatStrength=null;p.AntiAirSources.Add(new(){TileIndex=2,AntiAirCombatStrength=5.75m});
                Assert(!Inspect().Succeeded,"A matching tile permitted a mixed-source defense row.");
                p.AntiAirSources.Clear();p.Results.Clear();p.AttackerEmpireIndex=null;
                p.IsValid=false;p.FailureFlags="ArmyLockedByBattle";
                p.FailureMasks[0].MaskHex="0x80";p.FailureMasks[0].Names=[p.FailureFlags];
                var rejected=Inspect();
                Assert(rejected.Succeeded && rejected.Feedback.Contains("validator = False") &&
                    rejected.Feedback.Contains("ArmyLockedByBattle") && !rejected.Feedback.Contains("0–0") &&
                    rejected.AuditedActions.Count==0,rejected.Feedback);
            }
        });

        Run("Tactical bombard contacts must resolve to one deployed unit of the current seat's battle",()=>
        {
            var v=FieldView();
            var b=TacticalView().Military.ActiveBattles.Single();
            var live=b.BattleUnits.Single(u=>u.EmpireIndex==2);
            live.State="Deployed";live.DefinitionName="target";
            v.Military.ActiveBattles.Add(b);
            var q=StrikePreviewRules.Select(v,"air_strike",700,[71],2)!;
            var r=new BombardResultDto{EmpireIndex=2,TileIndex=2,TargetEntityType="Unit",ConstructibleDefinitionName="target"};
            Assert(StrikePreviewRules.MatchesTarget(v,q,r),"Verified tactical contact rejected.");
            b.Report.RoundCount=null;
            Assert(!StrikePreviewRules.MatchesTarget(v,q,r),"An undated tactical report supplied a target.");
            b.Report.RoundCount=b.CurrentRound+1;
            Assert(!StrikePreviewRules.MatchesTarget(v,q,r),"A different round supplied a target.");
            b.Report.RoundCount=b.CurrentRound;
            live.BattleSightOnly=true;
            Assert(!StrikePreviewRules.MatchesTarget(v,q,r),"Tactical-only sight promoted to a world target.");
            live.BattleSightOnly=false;b.Report.Units.Add(b.Report.Units.Last());
            Assert(!StrikePreviewRules.MatchesTarget(v,q,r),"Same-template collision accepted.");
            b.CurrentRound++;
            Assert(!StrikePreviewRules.Current(v,q),"Prior round reused.");
            b.ViewerTurn.EmpireIndex=0;
            Assert(!StrikePreviewRules.MatchesTarget(v,q,r),"Wrong participant accepted.");
        });
    }
}
