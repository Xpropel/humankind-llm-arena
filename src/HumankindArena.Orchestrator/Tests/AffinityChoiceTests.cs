using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAffinityChoiceTests(Action<string,Action> Run)
    {
        RunAnnexConflict272(Run);
        static EmpireCompleteHumanView View(string orientation="Warmonger",int frame=14)
        {
            var v=TacticalView(2);v.Meta.SandboxFrame=frame;
            v.Settlements=[new(){SettlementGuid=553,Status="City",Population=8}];
            var a=v.EraAndCulture;
            a.AffinityOrientation=orientation;a.CurrentEraIndex=4;
            a.AffinityTargets=new(){ViewerEmpireIndex=2,Turn=v.Meta.Turn,SandboxFrame=frame,
                Ability=AffinityChoices.Current(orientation),
                Targets=[new(){TargetId=553,FailureFlags="None",CooldownTurns=0}]};
            return v;
        }
        static GameActionCommandDto Order(string ability)=>new(){ActionType="use_affinity_ability",
            Parameters=new(){{"ability",ability},{"settlementGuid","553"}}};
        Run("SR36 shared cooldown preserves each owned migration tooltip, including zero and unknown", () =>
        {
            var v = View("Farmer");
            v.Meta.BridgeVersion = "0.6.20";
            v.Settlements.Add(new() { SettlementGuid = 554, Status = "City" });
            var set = v.EraAndCulture.AffinityTargets;
            set.Targets = [
                new() { TargetId = 553, FailureFlags = "ActionNotReady", CooldownTurns = 2, InfluenceCost = 150, PopulationGain = 0 },
                new() { TargetId = 554, FailureFlags = "ActionNotReady", CooldownTurns = 2, InfluenceCost = 150, PopulationGain = 7 }
            ];
            Assert(AffinityChoices.Scoped(v) && !set.Targets.Any(AffinityChoices.Ready), "invalid fixture");
            foreach (var policy in new[] { PromptBudgetPolicy.Legacy80K, PromptBudgetPolicy.HighCapacity1M70 })
            {
                string text = EnginePanelInspector.FormatCulturesAffinitySummaryForPolicy(v, policy);
                Assert(text.Contains("cityId=553 / ActionNotReady / migration gain +0 Population") &&
                    text.Contains("cityId=554 / ActionNotReady / migration gain +7 Population") &&
                    text.Contains("ready 0/2"), "shared timer erased migration choices " + text);
            }
            set.Targets[0].PopulationGain = null;
            string panel = EnginePanelInspector.InspectPanel(v, "cultures", null);
            Assert(panel.Contains("migration gain +7 Population") && !panel.Contains("migration gain +0 Population"),
                "unreported migration was shown as zero");
            set.SandboxFrame++;
            Assert(!EnginePanelInspector.InspectPanel(v, "cultures", null).Contains("migration gain"),
                "stale migration quote became visible");
        });
        Run("SR36 scientists retain target-specific locks and concurrent blockers on equal timers", () =>
        {
            var v = View("Scientist");
            v.Meta.BridgeVersion = "0.6.20";
            v.Settlements.Add(new() { SettlementGuid = 554, Status = "City" });
            var set = v.EraAndCulture.AffinityTargets;
            set.Targets = [
                new() { TargetId = 553, FailureFlags = "ActionNotReady", CooldownTurns = 3, ToggledOn = false, ActiveDurationMinimum = 2 },
                new() { TargetId = 554, FailureFlags = "ActionNotReady", CooldownTurns = 3, ToggledOn = false, ActiveDurationMinimum = 4 }
            ];
            Assert(AffinityChoices.Scoped(v), "invalid science targets");
            string text = EnginePanelInspector.FormatAffinityTargetAvailability(v);
            Assert(text.Contains("minimum 2t") && text.Contains("minimum 4t") && text.Contains("city Ind (base=") && text.Contains(", with affinity=") && text.Contains(")/Sci (base=") && !text.Contains("before->after"),
                "shared cooldown erased science previews " + text);
            foreach (var q in set.Targets) q.FailureFlags = "SettlementCaptured, ActionNotReady";
            v.EraAndCulture.AffinityStatus = new() { ["CooldownTurns"] = "3" };
            string blocked = EnginePanelInspector.FormatCulturesAffinitySummaryForPolicy(v, PromptBudgetPolicy.HighCapacity1M70);
            Assert(blocked.Contains("SettlementCaptured") && !blocked.Contains("next ready"),
                "cooldown alone promised availability despite another native blocker " + blocked);
        });
        Run("Absent founders, hidden leaders and old tenet links do not become decisions or sample readings",()=>
        {
            var known=new ReligionSummaryDto{ReligionIndex=3,LeaderEmpireIndex=0};
            var legacy=new TenetDto{PreviousTenetIndex=0,PreviousTenetName="RecordedName"};
            string Wire(object input)=>System.Text.Json.JsonSerializer.Serialize(input);
            var recorded=System.Text.Json.JsonSerializer.Deserialize<TenetDto>(Wire(legacy));
            Assert(known.FounderEmpireIndex is null && Wire(known).Contains("\"LeaderEmpireIndex\":0") &&
                recorded?.PreviousTenetIndex==0 && recorded.PreviousTenetName=="RecordedName","A known zero disappeared or a founder was guessed.");
            var row=new TenetDto{DefinitionName="Locked",TierIndex=1,NextTenetCheckKnown=true,ChooseFailureFlags="None"};
            Assert(row.OwnerReligionIndex is null && !ActionAvailabilityEvaluator.IsTenetCandidate(row,1) &&
                V065FollowupRenderFacts.FormatTenetPrereqTag(row)=="" &&
                Wire(row).Contains("\"PreviousTenetIndex\":null") && Wire(row).Contains("\"PreviousTenetName\":null"),
                "A hidden lock became free, or a retired link became a readout.");
            row.IsAvailable=true;
            Assert(ActionAvailabilityEvaluator.IsTenetCandidate(row,1),"Absent owner of a free tenet blocked selection.");
            row.OwnerReligionIndex=1;
            Assert(!ActionAvailabilityEvaluator.IsTenetCandidate(row,1),"Known lock did not block selection.");
        });
        Run("Migration tooltip totals are restricted to a current owned city with visible native terms",()=>
        {
            var v=View("Farmer");
            var set=v.EraAndCulture.AffinityTargets;
            var q=set.Targets[0];
            Assert(!AffinityChoicePanel.Describe(v,q).Contains("migration gain"),"Missing total became zero.");
            q.PopulationGain=0;
            Assert(AffinityChoicePanel.Describe(v,q).Contains("migration gain +0 Population"),"A real zero was lost.");
            q.PopulationGain=7;
            q.CooldownTurns=2;
            q.FailureFlags="ActionNotReady";
            string text=AffinityChoicePanel.Describe(v,q);
            Assert(!AffinityChoices.Ready(q) && text.Contains("migration gain +7 Population") && text.Contains("ActionNotReady"),
                "A preview overrode cooldown, or its own aggregate was lost.");
            foreach (string flags in new[]{"NoCitySelected","SettlementCaptured, ActionNotReady","SettlementStatusPrerequisite",
                "SettlementIsNotYours","ActionProhibited","Undefined",""})
            {
                q.FailureFlags=flags;
                Assert(!AffinityChoices.Scoped(v) && !AffinityChoicePanel.Describe(v,q).Contains("migration gain"),
                    "A generic tooltip disclosed the detailed migration result.");
            }
            q.FailureFlags="None";
            q.PopulationGain=-1;
            Assert(!AffinityChoices.Scoped(v),"A negative migration result was accepted.");
            q.PopulationGain=7;
            set.SandboxFrame++;
            Assert(!AffinityChoices.Scoped(v),"A stale population gain was accepted.");
            set.SandboxFrame--;
            v.Settlements.Clear();
            Assert(!AffinityChoices.Scoped(v),"A foreign population quote survived city loss.");
            var military=View();
            military.EraAndCulture.AffinityTargets.Targets[0].PopulationGain=7;
            Assert(!AffinityChoices.Scoped(military),"Militia inherited a migration quote.");
        });
        Run("A missing cooldown requires native city confirmation without inventing a zero turn clock",()=>
        {
            foreach (var orientation in new[]{"Warmonger","Farmer","Builder","Scientist"})
            {
                var v=View(orientation);
                var set=v.EraAndCulture.AffinityTargets;
                var q=set.Targets[0];
                q.CooldownTurns=null;
                if (orientation=="Warmonger")q.PopulationCost=4;
                if (orientation=="Farmer")q.InfluenceCost=180;
                if (orientation is "Builder" or "Scientist")q.ToggledOn=false;
                Assert(!AffinityChoices.Ready(q),"No clock and no native button were accepted.");
                q.CityOrderValid=true;
                Assert(AffinityChoices.Ready(q) && ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).Item1 &&
                    SimulationOrderToolHandler.ValidateAgainstLiveState(Order(set.Ability),v)==null &&
                    AffinityChoicePanel.Describe(v,q).Contains("ready") && q.CooldownTurns==null,
                    "A native-ready target was rejected or its absent cooldown was rewritten.");
                q.CooldownTurns=1;
                Assert(!AffinityChoices.Ready(q),"A contradictory timer was ignored.");
                q.CooldownTurns=0;q.CityOrderValid=false;
                Assert(!AffinityChoices.Ready(q) && !ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).Item1 &&
                    SimulationOrderToolHandler.ValidateAgainstLiveState(Order(set.Ability),v)!=null,
                    "An explicit native rejection was lost.");
                q.CityOrderValid=true;q.FailureFlags="ActionNotReady";
                Assert(!AffinityChoices.Ready(q),"A conflicting failure mask was bypassed.");
            }
            var territory=View("Cultural");
            territory.Map.ExploredTerritories=[new(){TerritoryIndex=553,OwnerEmpireIndex=2}];
            territory.EraAndCulture.AffinityTargets.Targets[0].CityOrderValid=true;
            Assert(!AffinityChoices.Scoped(territory),"A city validator authorized a territory action.");
        });
        Run("The live Warmonger orientation accepts Iron Reserves only for an eligible own city",()=>
        {
            var v=View();
            var cmd=Order(AffinityChoices.Militarist);
            var q=v.EraAndCulture.AffinityTargets.Targets[0];q.PopulationCost=4;
            Assert(AffinityChoices.Current("Militarist")==AffinityChoices.Current("Warmonger") &&
                   AffinityChoices.Current("Cultural")==AffinityChoices.Current("Aesthete") &&
                   AffinityChoices.Current("Farmer")==AffinityChoices.Current("Agrarian"),"Native names differ from display names.");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null,"A legal levy was rejected.");
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).Item1,"Eligible city is hidden.");
            v.Settlements[0].Population=4;
            Assert(AffinityChoicePanel.Describe(v,q).Contains("after cost 0, would leave no population"),
                "A legal expenditure can leave the selected city empty.");
            q.FailureFlags="NoValidTile";
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)?.Contains("NoValidTile")==true &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).Item1,"An unavailable city was offered.");
            q.FailureFlags=null!;
            Assert(!AffinityChoices.Ready(q),"No quote cannot mean ready.");
        });
        Run("Target choices bind to one viewer, current frame and a unique target. A territory with index zero is valid",()=>
        {
            var v=View("Cultural");var x=v.EraAndCulture.AffinityTargets;
            x.Targets[0].TargetId=0;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=0,OwnerEmpireIndex=2}];
            Assert(AffinityChoices.Scoped(v),"Own territory zero was discarded.");
            x.ViewerEmpireIndex=0;Assert(!AffinityChoices.Scoped(v),"Mixed seats.");
            x.ViewerEmpireIndex=2;x.SandboxFrame++;Assert(!AffinityChoices.Scoped(v),"Wrong snapshot.");
            x.SandboxFrame--;x.Targets.Add(x.Targets[0]);Assert(!AffinityChoices.Scoped(v),"Duplicate target.");
            x.Targets.RemoveAt(1);v.Map.ExploredTerritories[0].OwnerEmpireIndex=0;
            Assert(!AffinityChoices.Scoped(v),"Foreign territory targeted.");
        });
        Run("Cultural Blitz returns the live shared cooldown across territories, without guessing a turn quota",()=>
        {
            var v=View("Cultural");
            var a=v.EraAndCulture.AffinityTargets;
            a.Targets=[];
            v.Map.ExploredTerritories=[];
            foreach(int id in new[]{36,40,42,43,44})
            {
                v.Map.ExploredTerritories.Add(new(){TerritoryIndex=id,OwnerEmpireIndex=2});
                a.Targets.Add(new(){TargetId=(ulong)id,FailureFlags="None",CooldownTurns=0,MoneyCost=10});
            }
            var prior=new HashSet<string>{"use_affinity"};
            DynamicToolPaletteSnapshot Choice()=>TurnToolCatalog.EvaluateDynamicPalette(v,prior);
            string? CheckTerritory(int id)=>SimulationOrderToolHandler.ValidateAgainstLiveState(
                new GameActionCommandDto{ActionType="use_affinity_ability",Parameters=new(){
                    ["ability"]=AffinityChoices.Cultural,["territoryIndex"]=id.ToString()}},v);
            Assert(Choice().ActiveToolNames.Contains("use_affinity") && CheckTerritory(40)==null &&
                AffinityChoicePanel.Guide(v).Contains("across these targets"),"A success flag hid the current target set.");
            v.Meta.SandboxFrame++;a.SandboxFrame=v.Meta.SandboxFrame;
            foreach(var row in a.Targets){row.FailureFlags="ActionNotReady";row.CooldownTurns=2;}
            var menu=Choice();
            Assert(!menu.ActiveToolNames.Contains("use_affinity") && menu.ExcludedToolsWithReason["use_affinity"]=="AffinityOnCooldown(2t)",
                "A live cooldown was replaced by a once-per-turn message.");
            foreach(int id in new[]{42,36,43,44})
            {
                var denied=CheckTerritory(id);
                Assert(denied!=null && denied.Contains("ActionNotReady") && denied.Contains("cooldown 2t") &&
                    denied.Contains("territoryId="+id),"The reason was not tied to the current target.");
            }
            a.SandboxFrame--;
            Assert(!Choice().ActiveToolNames.Contains("use_affinity") && CheckTerritory(36)!.Contains("AffinityTargetUnavailable"),
                "A stale row permitted another action.");
            a.SandboxFrame=v.Meta.SandboxFrame;
            foreach(var row in a.Targets){row.FailureFlags="None";row.CooldownTurns=0;}
            Assert(CheckTerritory(35)!.Contains("AffinityTargetUnavailable") && CheckTerritory(36)==null &&
                Choice().ActiveToolNames.Contains("use_affinity"),"Missing or refreshed target mishandled.");
        });
        Run("An earlier affinity claim cannot hide a separately eligible city in a later frame",()=>
        {
            var v=View("Builder");var first=v.EraAndCulture.AffinityTargets.Targets.Single();
            first.ToggledOn=false;first.CooldownTurns=3;first.FailureFlags="ActionNotReady";
            v.Settlements.Add(new(){SettlementGuid=554,Status="City"});
            v.EraAndCulture.AffinityTargets.Targets.Add(new(){TargetId=554,ToggledOn=false,CooldownTurns=0,FailureFlags="None",CityOrderValid=true});
            var pal=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>{"use_affinity"});
            var menu=System.Text.Json.JsonSerializer.Serialize(pal.OpenAiTools[pal.ActiveToolNames.IndexOf("use_affinity")]);
            Assert(!menu.Contains("553") && menu.Contains("554"),"The current city card was not respected.");
        });
        Run("The affinity schema has one current ability, only legal targets and no shared mutation",()=>
        {
            static string Schema(EmpireCompleteHumanView v)
            {
                var pal=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                int i=pal.ActiveToolNames.IndexOf("use_affinity");
                return i<0?"":System.Text.Json.JsonSerializer.Serialize(pal.OpenAiTools[i]);
            }
            var a=View();
            a.Settlements.Add(new(){SettlementGuid=554,Status="City"});
            a.EraAndCulture.AffinityTargets.Targets.Add(new(){TargetId=554,FailureFlags="NoValidTile",CooldownTurns=0});
            string first=Schema(a);
            var b=View("Cultural");
            b.Map.ExploredTerritories=[new(){TerritoryIndex=9,OwnerEmpireIndex=2}];
            b.EraAndCulture.AffinityTargets.Targets[0].TargetId=9;
            string other=Schema(b);
            Assert(first.Contains("553")&&!first.Contains("554")&&!first.Contains("territoryId")&&
                   other.Contains("territoryId")&&!other.Contains("cityId")&&!other.Contains("553")&&
                   Schema(a)==first,"Another target or player polluted the affinity tool.");
        });
        Run("An army being selectable cannot make a blank hex an annexation site or reveal a center under fog",()=>
        {
            var v=View("Expansionist");var x=v.EraAndCulture.AffinityTargets;
            v.Military.OwnArmies=[new(){ArmyGuid=553,OwnerEmpireIndex=2,Column=1,Row=0,TileIndex=1,State="Idle"}];
            var q=x.Targets[0];q.Annexing=false;
            var h=v.Map.ExploredHexTiles[1];h.TerritoryIndex=13;
            var t=new TerritoryCompleteState{OwnerEmpireIndex=3,TerritoryIndex=13,AdminCenterTileIndex=1,SettlementStatus="City",SettlementCenterTileIndex=6};
            v.Map.ExploredTerritories=[t];h.DistrictName="";
            Assert(!AffinityChoices.Scoped(v),"Missing site evidence.");
            h.DistrictName="Extension_Base_AdministrativeCenter";
            Assert(AffinityChoices.Scoped(v),"Visible administrative center.");
            h.VisibilityState="ExploredFogged";
            Assert(!AffinityChoices.Scoped(v) && !AffinityChoices.VisibleCenter(v,t,h),"Fogged center.");
            h.VisibilityState="LiveVisible";t.SettlementCenterTileIndex=h.TileIndex;
            Assert(!AffinityChoices.VisibleCenter(v,t,h),"City main plaza is not a valid center.");
        });
        Run("T247 E3: a successful annex position with duration survives an unreported cooldown",()=>
        {
            var v=View("Expansionist",28);
            var e=v.EraAndCulture.AffinityTargets;
            e.ViewerEmpireIndex=v.Meta.EmpireIndex=3;
            e.Turn=v.Meta.Turn=247;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=3,IsSelf=true},new(){EmpireIndex=0}];
            v.Military.OwnArmies=[new(){ArmyGuid=24568,OwnerEmpireIndex=3,State="Idle",TileIndex=1969,Column=1,Row=1}];
            var h=v.Map.ExploredHexTiles[1];
            h.Column=h.Row=1;h.TileIndex=1969;h.TerritoryIndex=31;h.VisibilityState="LiveVisible";
            h.DistrictName="Extension_Base_AdministrativeCenter";
            v.Map.ExploredTerritories=[new(){OwnerEmpireIndex=0,TerritoryIndex=31,AdminCenterTileIndex=1969,
                SettlementStatus="City",SettlementCenterTileIndex=2273}];
            var q=e.Targets[0];
            q.TargetId=24568;q.Annexing=false;q.CooldownTurns=null;q.TerritoryActionTurns=5;
            var order=SimulationOrderToolHandler.TranslateToBridgeCommand("annex","use_affinity",
                new(){{"ability",AffinityChoices.Expansionist},{"armyId","24568"}},v).Cmd;
            Assert(AffinityChoices.Scoped(v) && AffinityChoices.Ready(q) && q.CooldownTurns==null &&
                ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).IsAvailable &&
                order!=null && order.Parameters.GetValueOrDefault("expectedOrigin")=="1969" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)==null,
                "The observed T247 eligible position became an impossible action.");
            q.CooldownTurns=1;
            Assert(!AffinityChoices.Ready(q),"A positive cooldown was bypassed.");
            q.CooldownTurns=null;q.TerritoryActionTurns=null;
            Assert(!AffinityChoices.Ready(q),"No clock and no position result.");
            q.TerritoryActionTurns=5;q.FailureFlags="ActionLocked";
            Assert(!AffinityChoices.Ready(q),"A blocked position was offered.");
            q.FailureFlags="None";h.VisibilityState="ExploredFogged";
            Assert(!AffinityChoices.Scoped(v),"A timed quote survived loss of vision.");
        });

        Run("City19 annexation pin calculates only from three current raw readings",()=>
        {
            var a=ArmyActionTime.Annexation(247,5,249,249);
            Assert(a is { Left:3,Total:5,Start:247,Observed:249 } &&
                ArmyActionTime.Annexation(247,5,252,252)?.Left==0 &&
                ArmyActionTime.Annexation(0,0,0,0)?.Left==0,"Native UI pin operands or real zero changed.");
            Assert(ArmyActionTime.Annexation(null,5,249,249)==null &&
                ArmyActionTime.Annexation(247,null,249,249)==null &&
                ArmyActionTime.Annexation(247,5,null,249)==null &&
                ArmyActionTime.Annexation(247,5,249,250)==null &&
                ArmyActionTime.Annexation(250,5,249,249)==null &&
                ArmyActionTime.Annexation(247,5,253,253)==null &&
                ArmyActionTime.Annexation(247,int.MaxValue,249,249)==null,
                "Missing, stale, expired or sentinel readings became a countdown.");
            var city=new SettlementCompleteState{ActiveTerritorySteals=[new(){TerritoryIndex=8,
                TurnAtStart=247,TotalTurns=5,ObservedTurn=249}]};
            string text=EnginePanelInspector.FormatBeingStolenAlert(city,249);
            Assert(text.Contains("3/5 turns left") && text.Contains("client calculation from UI pin") &&
                !text.Contains("armyId") && !text.Contains("by E0") &&
                !EnginePanelInspector.FormatBeingStolenAlert(city,250).Contains("3/5 turns left") &&
                city.ActiveTerritorySteals[0].RemainingTurns==null && city.ActiveStealRemainingTurns==null,
                "Defense display altered the raw DTO, disclosed an actor or used an old clock.");
        });

        Run("City19 an acting army's annexation timer cannot use a static offer or another viewer",()=>
        {
            var v=View("Expansionist");
            v.Meta.Turn=v.EraAndCulture.AffinityTargets.Turn=249;
            var h=v.Map.ExploredHexTiles[0];h.VisibilityState="LiveVisible";h.TerritoryIndex=31;
            var q=v.EraAndCulture.AffinityTargets.Targets[0];
            q.TargetId=811;q.Annexing=true;q.TerritoryActionTurns=5;
            var army=new ArmyCompleteState {ArmyGuid=811,OwnerEmpireIndex=v.Meta.EmpireIndex,State="StealingTerritory",
                TileIndex=h.TileIndex,TerritoryIndex=31,Column=h.Column,Row=h.Row,OvertimeRemainingTurns=5,
                OwnCondition=new(){OwnRosterVerified=true,Annexation=new(){TurnAtStart=247,TotalTurns=5,ObservedTurn=249}}};
            v.Military.OwnArmies=[army];
            string current=AffinityChoicePanel.Describe(v,q);
            Assert(current.Contains("3/5 turns left") && current.Contains("client calculation from UI pin") &&
                !current.Contains("5t remaining") && ArmyActionTime.NativeRemaining(army)==null,
                "The pre-action duration or the reused AI slot was interpreted as time left.");
            army.OwnCondition.Annexation.ObservedTurn=248;
            Assert(ArmyActionTime.OwnAnnexation(v,army)==null &&
                AffinityChoicePanel.Describe(v,q).Contains("timer unavailable"),"Stale timer appeared.");
            army.OwnCondition.Annexation.ObservedTurn=249;
            army.OwnerEmpireIndex++;
            Assert(ArmyActionTime.OwnAnnexation(v,army)==null,"Another owner's clock appeared.");
            army.OwnerEmpireIndex--;
            army.OwnCondition.OwnRosterVerified=false;
            Assert(ArmyActionTime.OwnAnnexation(v,army)==null,"No proof of the formation roster.");
            army.OwnCondition.OwnRosterVerified=true;
            v.Military.OwnArmies.Add(army);
            Assert(ArmyActionTime.OwnAnnexation(v,army)==null,"Duplicate actor accepted.");
            army.State="CuttingForest";
            Assert(ArmyActionTime.NativeRemaining(army)==null,"A forest action inherited another operation's clock.");
            army.OwnCondition.CutForest=new(){RemainingTurns=0};
            Assert(ArmyActionTime.NativeRemaining(army)==0,"A measured zero forest timer disappeared.");
            army.State="Besieging";
            Assert(ArmyActionTime.NativeRemaining(army)==null,"Siege reused a stale timer.");
            army.State="Ransacking";
            Assert(ArmyActionTime.NativeRemaining(army)==5,"Native ransack countdown lost.");
            army.State="Infiltrating";
            Assert(ArmyActionTime.NativeRemaining(army)==5,"Native infiltration countdown lost.");
        });

        Run("A cancellation confirms only the original ongoing operation on the same tile and seat",()=>
        {
            var a=TacticalView(2);var b=TacticalView(2);b.Meta.SandboxFrame++;
            a.Military.OwnArmies=[new(){ArmyGuid=3650,OwnerEmpireIndex=2,State="StealingTerritory",TileIndex=1,OvertimeRemainingTurns=5}];
            b.Military.OwnArmies=[new(){ArmyGuid=3650,OwnerEmpireIndex=2,State="Idle",TileIndex=1}];
            var op=new GameActionCommandDto{ActionType="cancel_army_action",Parameters=new(){
                {"armyGuid","3650"},{"expectedState","StealingTerritory"},{"expectedOrigin","1"}}};
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderToggleArmyStealTerritoryAction"};
            OrderOutcomeKind Proof()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,op,ticket,a,b).Outcome;
            Assert(Proof()==OrderOutcomeKind.Applied,"Position and actor matched.");
            ticket.OrderType="OrderCancelArmyAction";
            Assert(Proof()==OrderOutcomeKind.PendingOrUnverified,"Generic cancellation verified as annexation.");
            ticket.OrderType="OrderToggleArmyStealTerritoryAction";
            b.Military.OwnArmies[0].TileIndex++;
            Assert(Proof()==OrderOutcomeKind.PendingOrUnverified,"A move could release an action.");
            b.Military.OwnArmies.Clear();
            Assert(Proof()==OrderOutcomeKind.PendingOrUnverified,"A missing formation cannot confirm cancellation.");
        });
        Run("The lock, active duration and cooldown are separate city clocks",()=>
        {
            var v=View("Builder");
            var q=v.EraAndCulture.AffinityTargets.Targets[0];
            q.ToggledOn=true;q.MinActiveLockTurns=2;q.ActiveTurnsRemaining=6;q.CooldownDuration=4;q.CooldownTurns=3;
            var text=AffinityChoicePanel.Render(v,1);
            Assert(text.Contains("expires in 6t") && text.Contains("locked 2t") && text.Contains("switch-off 4t") &&
                !AffinityChoices.Ready(q),"Mixed up timers.");
            q.MinActiveLockTurns=0;
            Assert(AffinityChoices.Ready(q),"An unlocked mode may end before the active clock expires.");
            q.ToggledOn=false;
            Assert(!AffinityChoices.Ready(q),"An inactive city on cooldown may not reactivate.");
        });
        Run("Affinity proof needs the exact city and its actual state change. A successful ticket or treasury change alone is insufficient",()=>
        {
            var a=View("Builder");var z=View("Builder",15);var cmd=Order(AffinityChoices.Builder);
            a.EraAndCulture.AffinityTargets.Targets[0].ToggledOn=false;
            var end=z.EraAndCulture.AffinityTargets.Targets[0];end.ToggledOn=false;
            z.Economy.MoneyStock=500;
            var ticket=new GameActionResultDto{Succeeded=true,OrderType="OrderToggleIndustryModeAt"};
            OrderOutcomeKind Proof()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,a,z).Outcome;
            Assert(Proof()==OrderOutcomeKind.PendingOrUnverified,"Unrelated change was promoted.");
            end.ToggledOn=true;
            Assert(Proof()==OrderOutcomeKind.Applied,"Verified toggle lost.");
            cmd.Parameters["settlementGuid"]="999";
            Assert(Proof()==OrderOutcomeKind.PendingOrUnverified,"A different city is not evidence.");
        });
    }
}
