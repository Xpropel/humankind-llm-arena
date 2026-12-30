using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Preview277 = HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Counterfactual DTOs only. No Bridge, order submission, network or replay files.
    private static void RunEnemyRouteParity277Tests(Action<string,Action> Run)
    {
        const string receipt = "31415926535897932384626433832795"; // synthetic, stable for comparison
        static EmpireCompleteHumanView Seat(int seat, int frame)
        {
            var v=FieldView(seat);
            var m=v.Meta;
            m.BridgeVersion="0.6.20"; m.IsAlive=true; m.EmpireGuid=(ulong)(100+seat);
            m.Turn=56; m.SandboxFrame=frame; m.SeatObservationSequence=frame+seat;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame).AddMilliseconds(seat);
            return v;
        }

        static EmpireCompleteHumanView Pair(int change=0,bool routed=false,int frame=110)
        {
            var owner=Seat(2,frame);
            var source=owner.Military.OwnArmies.Single();
            owner.Military.VisibleForeignArmies.Clear();
            owner.Map.ExploredHexTiles[2].VisibleArmyGuid=source.ArmyGuid=2599;
            source.TileIndex=source.Column=2; source.MovementSpeed=4; source.UnitsTotalCount=1;
            source.GoToDestinationTileIndex=change==1 ? 8 : 7;
            source.GoToDestinationTurn=change==2 ? 7 : 2;
            source.State=change==3 ? "Idle" : "GoTo";
            source.Flags=change==3 ? "PrivateFlagB" : "PrivateFlagA";
            source.OwnCondition=new(){HasGoToAction=change!=3,CanFurtherGoToAction=change!=3,OwnRosterVerified=true};
            source.IsAutoExplore=false; source.IsInvisible=false;
            source.Units.Clear();
            source.Units.Add(new(){UnitGuid=8999,DefinitionName="Scout",HealthRatio=change==5 ? .5f : .75f,
                CombatStrength=17,CombatStrengthExact=17m,MovementRatio=change==4 ? .125f : .875f,
                MovementRatioExact=change==4 ? .125m : .875m});
            string original=JsonSerializer.Serialize(source);
            var v=Seat(1,frame);
            var a=v.Military.OwnArmies.Single();
            a.ArmyGuid=1489; a.Column=a.TileIndex=routed ? 0 : 1;
            v.Map.ExploredHexTiles[a.TileIndex].VisibleArmyGuid=a.ArmyGuid;
            a.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false};
            var copy=JsonSerializer.Deserialize<ArmyCompleteState>(original)!;
            Assert(v.Meta.GameId==owner.Meta.GameId && v.Meta.LoadId==owner.Meta.LoadId &&
                v.Meta.EmpireGuid!=owner.Meta.EmpireGuid && v.Meta.SeatObservationSequence!=owner.Meta.SeatObservationSequence &&
                v.Meta.Turn==owner.Meta.Turn && v.Meta.SandboxFrame==owner.Meta.SandboxFrame &&
                SeatReadProjection.DetectedArmy(v.Meta,1,2,copy.OwnerEmpireIndex,true,copy.IsInvisible,copy)==copy,
                "Foreign contact must be detected, not inferred from another seat's clock.");
            HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(copy);
            v.Military.VisibleForeignArmies[0]=copy;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=copy.ArmyGuid;
            Assert(original==JsonSerializer.Serialize(source) && FieldIdentity.VisibleForeignArmy(v,2)==copy &&
                EnginePanelInspector.ArmyPathTime(owner,source)==(change==3 ? "" :
                    $" [DestinationTurn={source.GoToDestinationTurn}] (raw path estimate. Verify arrival by position.)") &&
                EnginePanelInspector.ArmyPathTime(v,source)=="" && EnginePanelInspector.ListedRouteNote(v,source)=="" &&
                EnginePanelInspector.ArmyPathTime(v,copy)=="" && EnginePanelInspector.ListedRouteNote(v,copy)=="" &&
                PlayerViewBoundary.HasSafeOperations(v,new(){0,1,2}),"Lost own route or retained a private foreign field.");
            return v;
        }

        static BattlePreviewRequestDto Request(EmpireCompleteHumanView v,bool routed)
        {
            var args=new Dictionary<string,string>{{"armyId","1489"},{"targetArmyId","2599"}};
            if(routed)args.Add("maxTurns","3");
            return Preview277.BuildBattlePreviewRequest(args,v,1489).Request ??
                throw new InvalidOperationException("Synthetic selector refused.");
        }

        // Project only a visible roster into a synthetic, valid engine matchup.
        static BattlePreviewDto Match(EmpireCompleteHumanView v,bool routed)
        {
            var a=v.Military.OwnArmies.Single();
            var target=v.Military.VisibleForeignArmies.Single();
            var unit=target.Units.Single();
            var p=new BattlePreviewDto {Succeeded=true,IsValid=true,EngineValid=true,IsFinished=false,
                RequestStatus="Completed",TargetSelector="targetArmyId",ResultFrame=v.Meta.SandboxFrame,
                GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,ViewerEmpireIndex=1,
                AttackerEmpireIndex=1,AttackerArmyGuid=a.ArmyGuid,AttackerTileIndex=a.TileIndex,
                AttackerPositionTileIndex=1,AttackerIsAdjacent=!routed,
                DefenderEmpireIndex=2,DefenderGuid=target.ArmyGuid,DefenderKind="Army",
                BattleTileIndex=2,BattleColumn=2,BattleRow=0,DirectPreviewStatus="Confirmed",
                ApproachPreviewStatus=routed ? "Confirmed" : "Omitted",
                Attacker=new(){EmpireIndex=1,Units={new(){EmpireIndex=1,ArmyGuid=1489,UnitGuid=31,
                    UnitDefinitionName="Scout",TileIndex=1,Column=1,Row=0,GroupRole="Attacker",IsVisibleToViewer=true}}},
                Defender=new(){EmpireIndex=2,Units={new(){EmpireIndex=2,ArmyGuid=2599,
                    UnitDefinitionName=unit.DefinitionName,GroupRole="Defender",HealthRatio=unit.HealthRatio,
                    CombatStrength=unit.CombatStrength,CombatStrengthExact=unit.CombatStrengthExact,
                    TileIndex=2,Column=2,Row=0,IsVisibleToViewer=true}}}};
            PreviewVisibility.FinishGroup(p.Attacker,1,1,19,19m);
            PreviewVisibility.FinishGroup(p.Defender,1,1,17,17m);
            if(routed)
            {
                p.PathResultStatus="Success"; p.ApproachStatus=FieldApproachStatus.PathFound;
                p.EffectiveApproach=new(){MaxTurns=3,AcceptHostileAtDestination=true};
            }
            else p.DirectOrderAllowed=p.BattleCreationAllowed=p.AttackDiplomaticAbility=true;
            return p;
        }

        static (string Contact,string Body,string Hash) Render(int change,bool routed)
        {
            var v=Pair(change,routed);
            var q=Request(v,routed); var p=Match(v,routed); var a=v.Military.OwnArmies.Single();
            Assert(!Preview277.TryPreflightBattlePreview(v,a,q).IsBlocked &&
                PlayerViewBoundary.VisibleBattlePreview(v,q,p),"Expected an admissible visible preview.");
            string body=Preview277.FormatBattlePreviewResult(v,a,p,a.ArmyGuid)+Preview277.FormatSplitPreviewBlocks(q,p,v,a);
            var proof=ToolDeliveryProof.Capture(body,1,56,v,v,"battle_preview")!;
            Assert(body.Contains("DefenderGuid=2599") && body.Contains(change==5 ? "HP=50%" : "HP=75%") &&
                body.Contains("No order sent.") && !body.Contains("PrivateFlag") && !body.Contains("DestinationTurn") &&
                body.Contains(routed ? "DirectOrderValid=unverified" : "DirectOrderValid=true") &&
                (!routed || body.Contains("Status=NotChecked") && body.Contains("GoToOrderValid=unverified")) &&
                proof.HasFullBody(body) && proof.InputObservation==111 && proof.ReturnedObservation==111,
                "Lost public preview facts, leaked orders or changed read clock.");
            return (JsonSerializer.Serialize(v.Military.VisibleForeignArmies.Single()),body,proof.BodySha256);
        }

        foreach(bool routed in new[]{false,true})
        Run("EnemyRoute277 "+(routed?"approach":"direct")+" isolates destination, turn, flags and MP",()=>
        {
            var baseline=Render(0,routed);
            for(int i=1;i<=4;++i)Assert(Render(i,routed)==baseline,"Private variant changed projection, reply or digest: "+i);
            var hp=Render(5,routed);
            Assert(hp.Contact!=baseline.Contact && hp.Body!=baseline.Body && hp.Hash!=baseline.Hash,
                "Positive control: visible HP must still reach the reader.");
        });

        Run("EnemyDefense277 foreign unit sanitation drops PopCost but preserves published facts",()=>
        {
            foreach(int value in new[]{0,2,-1})
            {
                var v=Pair();
                var contact=v.Military.VisibleForeignArmies.Single();
                var row=contact.Units.Single();
                string before=JsonSerializer.Serialize(contact);
                row.PopCost=value;
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(contact);
                Assert(row.PopCost==null && JsonSerializer.Serialize(contact)==before,
                    "Army sanitizer changed a public fact or retained private population.");
                var air=new SquadronCompleteState {SquadronGuid=900,OwnerEmpireIndex=2,TileIndex=2,Column=2,
                    UnitCount=1,Units={new(){PopCost=value,DefinitionName="Jet",HealthRatio=.75f}}};
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(air);
                Assert(air.Units.Single() is {PopCost:null,DefinitionName:"Jet",HealthRatio:0.75f},
                    "Shared unit sanitizer missed squadron or stripped public facts.");
            }
        });

        Run("EnemyDefense277 explicit foreign PopCost fails closed even if the producer was bypassed",()=>
        {
            var v=Pair();
            var land=v.Military.VisibleForeignArmies.Single().Units.Single();
            var air=new SquadronCompleteState{SquadronGuid=900,OwnerEmpireIndex=2,TileIndex=2,Column=2,
                UnitCount=1,Units={new(){DefinitionName="Jet",HealthRatio=.75f}}};
            v.Military.VisibleForeignSquadrons.Add(air);
            v.Map.ExploredHexTiles[2].VisibleSquadronGuid=900;
            var tiles=new HashSet<int>{0,1,2};
            foreach(int value in new[]{0,2,-1})
            {
                Assert(PlayerViewBoundary.HasSafeOperations(v,tiles),"Null baseline.");
                land.PopCost=value;
                Assert(!PlayerViewBoundary.HasSafeOperations(v,tiles,out string reason) &&
                    reason=="HasSafeOperations.ForeignArmyLeak","Foreign army population survived.");
                land.PopCost=null;
                air.Units[0].PopCost=value;
                Assert(!PlayerViewBoundary.HasSafeOperations(v,tiles,out reason) &&
                    reason=="HasSafeOperations.ForeignSquadronLeak","Foreign squadron population survived.");
                air.Units[0].PopCost=null;
            }
        });

        Run("EnemyDefense277 native zero, positive and absent own costs stay distinct",()=>
        {
            var v=Pair(); var a=v.Military.OwnArmies.Single();
            a.Units[0].PopCost=0; a.Units[1].PopCost=2;
            v.Military.OwnSquadrons[0].Units[0].PopCost=2;
            var row=EnginePanelInspector.FormatArmyUnitRoster(a,true,true,1);
            Assert(PlayerViewBoundary.HasSafeOperations(v,new(){0,1,2}) &&
                row.Contains(",PopCost=0)") && row.Contains(",PopCost=2)") &&
                !EnginePanelInspector.FormatArmyUnitRoster(a,true,true,2).Contains("PopCost"),
                "Wrong owner or real zero lost.");
            a.Units[0].PopCost=null; a.Units[1].PopCost=null;
            Assert(!EnginePanelInspector.FormatArmyUnitRoster(a,true,true,1).Contains("PopCost"),
                "Unknown own population was converted to a price.");
        });

        Run("EnemyRoute277 falsy values are not redaction",()=>
        {
            var v=Pair(); var contact=v.Military.VisibleForeignArmies.Single();
            var clean=JsonSerializer.Serialize(contact);
            Action<ArmyCompleteState>[] inject={
                a=>a.GoToDestinationTileIndex=0,a=>a.GoToDestinationTurn=0,
                a=>a.Flags="None",a=>a.State="Idle",a=>a.ActiveOvertimeAction="None",
                a=>a.OvertimeRemainingTurns=0,a=>a.OvertimeTurnsEstimatedAtStart=0,
                a=>a.OwnCondition=new(){HasGoToAction=false},a=>a.OwnCondition=new(){CanFurtherGoToAction=false},
                a=>a.OwnCondition=new(){IsLockedByBattle=false},a=>a.IsAutoExplore=false,a=>a.IsLocked=false,
                a=>a.IsInvisible=false,a=>a.IsIntelGatherer=false,a=>a.Upkeep=0,a=>a.UpkeepExact=0,
                a=>a.Units[0].UnitGuid=0,a=>a.Units[0].MovementRatio=0,a=>a.Units[0].MovementRatioExact=0,
                a=>a.Units[0].IsPatrolling=false,a=>a.Units[0].OwnCondition=new(),
                a=>a.StealthValue=0,a=>a.StealthMax=0,a=>a.StealthDetection=0,
                a=>a.IsLostAtSea=false,a=>a.IsLostAtSeaFatal=false,a=>a.TurnsBeforeDyingInDeepWater=0,
                a=>a.LostAtSeaDamageRatio=0,a=>a.AircraftCarrierArmyGuid=0,a=>a.MercenaryDurationInTurns=0,
                a=>a.NomadicGrowthStock=0,a=>a.NomadicGrowthLimit=0,
                a=>a.CanUpgradeAnyNow=false,a=>a.UpgradeReadyUnitCount=0,a=>a.UpgradeCandidateUnitCount=0,
                a=>a.UpgradeBudgetLimited=false,a=>a.UpgradeTotalCost=0,a=>a.HasUpgradeRightHere=false,
                a=>a.CanHealNow=false,a=>a.HealCostKnown=false,a=>a.HealCost=0,a=>a.HealCostExact=0,
                a=>a.Units[0].Experience=0,a=>a.Units[0].VeterancyLevel=0,a=>a.Units[0].HasUpgrade=false,
                a=>a.Units[0].CanUpgradeNow=false,a=>a.Units[0].CanHealNow=false,
                a=>a.Units[0].Upkeep=0,a=>a.Units[0].UpkeepExact=0,a=>a.Units[0].HealCost=0,
                a=>a.Units[0].HealCostExact=0,a=>a.Units[0].HealCostKnown=false,
                a=>a.Units[0].UpgradeCost=0,a=>a.Units[0].UpgradeCostExact=0,
                a=>a.Units[0].HasUpgradeRightHere=false,a=>a.Units[0].HealResourcesMet=false,
                a=>a.Units[0].UpgradeResourcesMet=false
            };
            for(int i=0;i<inject.Length;i++)
            {
                inject[i](contact);
                Assert(!PlayerViewBoundary.HasSafeOperations(v,new(){0,1,2},out string reason) &&
                    reason=="HasSafeOperations.ForeignArmyLeak","Foreign field accepted or wrong refusal: "+i);
                HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(contact);
                Assert(JsonSerializer.Serialize(contact)==clean,"Sanitizer did not restore original row: "+i);
            }
        });

        Run("EnemyRoute277 rejects stale, hidden, ambiguous and foreign handles before rendering",()=>
        {
            var v=Pair(); var a=v.Military.VisibleForeignArmies.Single(); var q=Request(v,false);
            bool Visible(BattlePreviewDto p)=>PlayerViewBoundary.VisibleBattlePreview(v,q,p);
            Assert(Visible(Match(v,false)) &&
                SeatReadProjection.DetectedArmy(v.Meta,1,2,2,false,false,a)==null &&
                SeatReadProjection.DetectedArmy(v.Meta,1,2,2,true,null,a)==null &&
                SeatReadProjection.DetectedArmy(v.Meta,1,2,2,true,true,a)==null &&
                SeatReadProjection.DetectedArmy(v.Meta,3,2,2,true,false,a)==null &&
                SeatReadProjection.DetectedArmy(v.Meta,1,3,2,true,false,a)==null,"Seat or sight guard.");
            foreach(var inject in new Action<BattlePreviewDto>[]{
                p=>p.ViewerEmpireIndex=2,p=>p.GameId="other",p=>p.LoadId="other",p=>p.Turn--,
                p=>p.ResultFrame=109,p=>p.DefenderGuid=4804,p=>p.Defender.Units[0].UnitGuid=0,
                p=>p.Defender.Units[0].IsVisibleToViewer=false,p=>p.Defender.ReinforcementCombatStrength=0})
            {
                var p=Match(v,false); inject(p); Assert(!Visible(p),"Mismatched or unredacted matchup.");
            }
            var good=Match(v,false);
            q.TargetArmyGuid=4804;
            Assert(!Visible(good) && Preview277.TryPreflightBattlePreview(v,v.Military.OwnArmies.Single(),q).IsBlocked,
                "Battle ID reused as an army selector.");
            q.TargetArmyGuid=2599;
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Visible(good),"Roster survived fog.");
            v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            v.Military.VisibleForeignArmies.Add(a);
            Assert(!Visible(good),"Duplicate visible contact.");
            v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            Assert(!Visible(good) && Preview277.TryPreflightBattlePreview(v,v.Military.OwnArmies.Single(),q).IsBlocked,
                "An unobserved target survived local preflight.");
        });

        static EmpireCompleteHumanView Active(int change=0,int frame=113,bool hidden=false)
        {
            var v=Pair(change,false,frame);
            var m=v.Military;
            var a=m.OwnArmies.Single();
            a.OwnCondition.IsLockedByBattle=true; a.IsLocked=true;
            a.NativeBattleIndex=m.VisibleForeignArmies.Single().NativeBattleIndex=17;
            m.ActiveBattles.Add(new(){BattleGuid=4804,NativeBattleIndex=17,BattleTileIndex=2,BattleColumn=2,BattleRow=0,
                BattleState="Confirmation",IsAmbush=false,AttackerEmpireIndex=1,DefenderEmpireIndex=2,
                AttackerMainArmyGuid=1489,DefenderMainArmyGuid=2599,OwnEngagementReceipt=receipt,
                ViewerTurn=new(){EmpireIndex=1,BattleState="Confirmation",ViewerRole="Attacker",OwnGroupRole="Attacker",
                    OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false,CanConfirmNow=true}});
            if(hidden){m.VisibleForeignArmies.Clear();v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;}
            BattlefieldVisibility.Project(v);
            var b=m.ActiveBattles.Single();
            Assert(b.NativeBattleIndex==null && b.ViewerBattleSlot==0 && a.NativeBattleIndex==null &&
                a.ViewerBattleSlot==0 && b.OwnEngagementReceipt==receipt && b.DefenderMainArmyGuid==(hidden?0UL:2599UL) &&
                (hidden || m.VisibleForeignArmies.Single() is {NativeBattleIndex:null,ViewerBattleSlot:0}),
                "Unexpected battle projection.");
            return v;
        }

        Run("EnemyDefense277 a redacted identity must not erase contradictory current contacts",()=>
        {
            var input=Pair();
            var contact=input.Military.VisibleForeignArmies.Single();
            contact.OwnerEmpireIndex=5; contact.IsMinorEmpireArmy=true;
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("check-site","attack",new()
            {
                {"armyId","1489"},{"targetId","2599"},{"mode","direct"},{"x","2"},{"y","0"},{"useInstantResolve","false"}
            },input).Cmd!;
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderCreateBattle",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                SubmittedTargetTile=2,SubmittedTargetKind="Army",EngagementReceipt=receipt};
            void Check(string layout,bool expected)
            {
                var v=Pair(frame:113);
                var m=v.Military;
                m.OwnArmies[0].NativeBattleIndex=17; m.OwnArmies[0].OwnCondition.IsLockedByBattle=true;
                m.VisibleForeignArmies.Clear(); v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                void Show(ulong id,int tile,int? native)
                {
                    var row=JsonSerializer.Deserialize<ArmyCompleteState>(JsonSerializer.Serialize(contact))!;
                    row.ArmyGuid=id; row.TileIndex=row.Column=tile; row.NativeBattleIndex=native;
                    m.VisibleForeignArmies.Add(row); v.Map.ExploredHexTiles[tile].VisibleArmyGuid=id;
                }
                bool replaced=layout is "moved" or "both" or "substitute" or "other-battle" or "other-defender";
                var b=new BattleCompleteState{BattleGuid=4804,NativeBattleIndex=17,BattleTileIndex=2,BattleColumn=2,BattleRow=0,
                    BattleState="Confirmation",IsAmbush=false,AttackerEmpireIndex=1,DefenderEmpireIndex=5,
                    AttackerMainArmyGuid=1489,DefenderMainArmyGuid=replaced?2601UL:2599UL,
                    OwnEngagementReceipt=replaced?null:receipt,
                    ViewerTurn=new(){EmpireIndex=1,BattleState="Confirmation",ViewerRole="Attacker",
                        OwnGroupRole="Attacker",OwnContenderVerified=true}};
                m.ActiveBattles.Add(b);
                switch(layout)
                {
                    case "other-defender":
                    case "with-neighbour":
                    case "old-report":
                    case "lost-report":
                        // The native battle pin locates the player at 1. The order selected 2.
                        // A different live army at 0 participates. Only one layout puts the
                        // confirmed defender there while the requested army stays out of the slot.
                        b.BattleType="Normal"; b.CurrentRound=-1; b.BattleTileIndex=b.BattleColumn=1;
                        b.Report=new(){Available=true,RoundCount=-1,IsAmbush=false,AttackerEmpireIndex=1,
                            DefenderEmpireIndex=5,AttackerTileIndex=1,DefenderTileIndex=layout=="with-neighbour"?2:0,
                            SimulationBattleState=layout=="old-report"?"Deployment":"Confirmation"};
                        if(layout=="lost-report") b.Report=null;
                        Show(2599,2,layout=="with-neighbour"?17:null);
                        Show(2601,0,17);
                        break;
                    case "lost": break;
                    case "moved": Show(2599,0,null); Show(2601,2,17); break;
                    case "both": Show(2599,2,17); Show(2601,2,17); break;
                    case "substitute": Show(2601,2,17); break;
                    case "other-battle": Show(2599,0,18); break;
                    case "separate": Show(2599,2,17); Show(2601,0,18); break;
                    case "nearby": Show(2599,2,17); Show(2601,0,17); break;
                    case "same": Show(2599,2,17); break;
                    default: throw new InvalidOperationException("Unknown test layout.");
                }
                if(layout is "other-battle" or "separate")
                {
                    v.Map.ExploredHexTiles.Add(new(){TileIndex=12,Column=0,Row=1,VisibleArmyGuid=2400,
                        VisibilityState="LiveVisible",TerrainType="Plain",BattleUnitIndex=-1,BorderDistance=-1});
                    v.Map.VisibleTileCount++; v.Map.ExploredTileCount++;
                    m.OwnArmies.Add(new(){ArmyGuid=2400,OwnerEmpireIndex=1,TileIndex=12,Column=0,Row=1,
                        NativeBattleIndex=18,OwnCondition=new(){IsLockedByBattle=true,OwnRosterVerified=true},
                        Units={new(){UnitGuid=771,DefinitionName="Scout",HealthRatio=1}}});
                    m.ActiveBattles.Add(new(){BattleGuid=4805,NativeBattleIndex=18,BattleTileIndex=0,BattleColumn=0,BattleRow=0,
                        BattleState="Confirmation",IsAmbush=false,AttackerEmpireIndex=1,DefenderEmpireIndex=5,
                        AttackerMainArmyGuid=2400,DefenderMainArmyGuid=layout=="separate"?2601UL:2599UL,
                        ViewerTurn=new(){EmpireIndex=1,BattleState="Confirmation",ViewerRole="Attacker",
                            OwnGroupRole="Attacker",OwnContenderVerified=true}});
                }
                m.OwnArmyCount=m.OwnArmiesTotalCount=m.OwnArmies.Count;
                m.VisibleForeignArmyCount=m.VisibleForeignArmiesTotalCount=m.VisibleForeignArmies.Count;
                m.ForeignArmyUnitsTotalCount=m.VisibleForeignArmies.Sum(x=>x.Units.Count);
                BattlefieldVisibility.Project(v);
                var visible=v.Map.ExploredHexTiles.Where(h=>h.VisibilityState=="LiveVisible").Select(h=>h.TileIndex).ToHashSet();
                Assert(b.DefenderEmpireIndex==-1 && b.DefenderMainArmyGuid==0 && b.OwnEngagementReceipt==null &&
                    b.ViewerBattleSlot==0 && BattleScope.IsSafe(v,visible) && PlayerViewBoundary.HasSafeOperations(v,visible),
                    "Expected projected redaction and valid public observations: "+layout);
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,input,v);
                Assert(result.Outcome==(expected?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                    result.Feedback.Contains("Engagement verified for army 1489 in battleId=4804")==expected &&
                    !result.Feedback.Contains(receipt),"Site evidence misbound: "+layout);
                if(layout!="other-defender")return;
                Assert(b.Report?.DefenderTileIndex==0 &&
                    FieldIdentity.VisibleForeignArmy(v,2) is {ArmyGuid:2599,ViewerBattleSlot:null} &&
                    FieldIdentity.VisibleForeignArmy(v,0) is {ArmyGuid:2601,ViewerBattleSlot:0} &&
                    result.Feedback.Contains("Attack order accepted.") && result.Feedback.Contains("Do not resend") &&
                    !result.Feedback.Contains("2601") && !result.Feedback.Contains("ViewerBattleSlot") &&
                    result.Feedback.Contains("NEW ACTIVE BATTLE ALERT"),"Lost an independent alert or attributed the contact.");
                ticket.PostOrderResponseValue=0;
                var inconsistent=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,input,v);
                ticket.PostOrderResponseValue=1;
                Assert(inconsistent.Outcome!=OrderOutcomeKind.Applied && !inconsistent.Feedback.Contains("Attack order accepted."),
                    "An inconsistent numeric reply asserted acceptance.");
                var moving=SimulationOrderToolHandler.TranslateToBridgeCommand("check-go","attack",new()
                {
                    {"armyId","1489"},{"targetId","2599"},{"mode","move"},{"maxTurns","2"},{"acceptHostileAtDestination","true"}
                },input).Cmd!;
                var route=new GameActionResultDto{ActionId=moving.ActionId,ActionType=moving.ActionType,Succeeded=true,
                    OrderType="OrderGoToAndCreateBattle",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    SubmittedTargetTile=2,SubmittedTargetKind="Army",EngagementReceipt=receipt};
                var conflicts=new HashSet<SimulationOrderToolHandler.DisputedEngagement>();
                var routed=SimulationOrderToolHandler.VerifyDuringReadback(1,moving,route,input,v,conflicts);
                Assert(routed.Outcome==OrderOutcomeKind.PendingOrUnverified && conflicts.Count==1 &&
                    routed.Feedback.Contains("Do not resend"),"A routed attack bound to the wrong defender.");
                v.Meta.SandboxFrame++; v.Meta.SeatObservationSequence++;
                v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
                m.VisibleForeignArmies.Clear(); m.VisibleForeignArmyCount=m.VisibleForeignArmiesTotalCount=0;
                m.ForeignArmyUnitsTotalCount=0;
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                b.Report=null;
                var later=SimulationOrderToolHandler.VerifyDuringReadback(1,moving,route,input,v,conflicts);
                Assert(later.Outcome==OrderOutcomeKind.PendingOrUnverified && later.Feedback.Contains("Do not resend"),
                    "Later contact loss erased the conflict.");
            }
            Check("same",true); Check("lost",true); Check("nearby",true); Check("separate",true);
            Check("moved",false); Check("both",false); Check("substitute",false); Check("other-battle",false);
            Check("other-defender",false); Check("with-neighbour",true);
            Check("old-report",true); Check("lost-report",true);
        });

        Run("EnemyRoute277 refusal links the existing engagement only for the current participant",()=>
        {
            static string Refusal(EmpireCompleteHumanView v)
            {
                var q=Request(v,false);
                var p=new BattlePreviewDto{Succeeded=true,IsValid=false,EngineValid=false,IsFinished=false,
                    ViewerEmpireIndex=1,AttackerEmpireIndex=1,AttackerArmyGuid=1489,AttackerTileIndex=1,
                    GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,ResultFrame=v.Meta.SandboxFrame,
                    DefenderGuid=2599,DefenderKind="Army",DefenderEmpireIndex=2,BattleTileIndex=2,BattleColumn=2,BattleRow=0,
                    RequestStatus="Completed",TargetSelector="targetArmyId",DirectPreviewStatus="EngineInvalid",
                    ApproachPreviewStatus="Omitted",Attacker=null,Defender=null};
                var split=Preview277.FormatSplitPreviewBlocks(q,p);
                var detail=Preview277.FormatBattlePreviewFailure(p,includeEligibility:split.Length==0);
                var context=Preview277.PreviewRefusalContext(v,q,p,_=>throw new InvalidOperationException("Unexpected refresh."),
                    CancellationToken.None).GetAwaiter().GetResult();
                Assert(!PlayerViewBoundary.VisibleBattlePreview(v,q,p) && detail.ErrorCode=="BattlePreviewUnavailable",
                    "Rejection promoted to preview.");
                return EmpireTurnToolSession.FramePlayerPanel(new(){Name="battle_preview"},v,detail.Text+context+split);
            }
            var v=Active(); var b=v.Military.ActiveBattles.Single(); var a=v.Military.OwnArmies.Single();
            var body=Refusal(v);
            Assert(body.StartsWith("[Player view T56 E1 F113]\nERROR",StringComparison.Ordinal) &&
                body.Contains("battle:4804") && body.Contains("No order was sent.") && !body.Contains(receipt) &&
                !body.Contains("DestinationTurn") && !body.Contains("PrivateFlag"),"Invalid existing battle guidance.");
            for(int i=1;i<=4;i++)Assert(body==Refusal(Active(i)),"Private route changed refusal: "+i);
            string Hint()=>Preview277.CurrentEngagement(v,a);
            Assert(Hint().Contains("battle:4804") &&
                Preview277.CurrentEngagement(v,v.Military.VisibleForeignArmies.Single())=="","Wrong battle subject.");
            a.ViewerBattleSlot=1; Assert(Hint()=="","Wrong slot."); a.ViewerBattleSlot=0;
            b.ViewerTurn.EmpireIndex=2; Assert(Hint()=="","Wrong seat."); b.ViewerTurn.EmpireIndex=1;
            b.IsFinished=true; Assert(Hint()=="","Completed battle.");
        });

        Run("EnemyDefense277 a matching defender cannot promote an attending army to the main attacker",()=>
        {
            static void IncludeOther(EmpireCompleteHumanView v,bool joined)
            {
                v.Map.ExploredHexTiles.Add(new(){TileIndex=14,Column=2,Row=1,VisibleArmyGuid=2400,
                    VisibilityState="LiveVisible",TerrainType="Plain",BattleUnitIndex=-1,BorderDistance=-1});
                v.Map.VisibleTileCount++; v.Map.ExploredTileCount++;
                v.Military.OwnArmies.Add(new(){ArmyGuid=2400,OwnerEmpireIndex=1,TileIndex=14,Column=2,Row=1,
                    ViewerBattleSlot=joined?0:null,OwnCondition=new(){IsLockedByBattle=joined,OwnRosterVerified=true},
                    Units={new(){UnitGuid=771,DefinitionName="Scout",HealthRatio=1}}});
                v.Military.OwnArmyCount=2; v.Military.OwnArmiesTotalCount=2;
            }
            var input=Pair();
            IncludeOther(input,false);
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("check-main","attack",new()
            {
                {"armyId","1489"},{"targetId","2599"},{"mode","direct"},{"x","2"},{"y","0"},{"useInstantResolve","false"}
            },input).Cmd!;
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderCreateBattle",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                SubmittedTargetTile=2,SubmittedTargetKind="Army",EngagementReceipt=receipt};
            void Check(ulong main,bool report,bool expected)
            {
                var z=Active();
                IncludeOther(z,main==2400);
                var b=z.Military.ActiveBattles.Single();
                b.AttackerMainArmyGuid=main;
                if(main!=1489)b.OwnEngagementReceipt=null;
                if(report)
                {
                    z.Military.OwnArmies[0].ViewerBattleSlot=null;
                    b.Report=new(){Available=true,Units={new(){EmpireIndex=1,ArmyGuid=1489,UnitGuid=31,
                        BattleUnitGuid=121,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true}}};
                }
                BattlefieldVisibility.Project(z);
                Assert(BattleScope.IsSafe(z,new(){0,1,2,14}) && PlayerViewBoundary.HasSafeOperations(z,new(){0,1,2,14}) &&
                    b.DefenderMainArmyGuid==2599 && (report ? b.Report.Units.Any(u=>u.ArmyGuid==1489) :
                        z.Military.OwnArmies[0].ViewerBattleSlot==b.ViewerBattleSlot),"Participant projection fixture.");
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,input,z);
                Assert(result.Outcome==(expected?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                    !result.Feedback.Contains(receipt),"Attack attributed by membership alone.");
            }
            Check(1489,false,true);
            Check(2400,false,false);
            Check(2400,true,false);
            Check(0,false,false);

            // A contradictory second report can also mention this army. Do not turn two
            // candidates into one by filtering the conflicting row before counting.
            var mixed=Active();
            IncludeOther(mixed,true);
            mixed.Military.OwnArmies[1].ViewerBattleSlot=1;
            mixed.Military.ActiveBattles.Add(new(){BattleGuid=4805,ViewerBattleSlot=1,
                BattleState="Confirmation",IsAmbush=false,AttackerEmpireIndex=1,DefenderEmpireIndex=2,
                AttackerMainArmyGuid=2400,DefenderMainArmyGuid=2599,
                ViewerTurn=new(){EmpireIndex=1,BattleState="Confirmation",ViewerRole="Attacker",
                    OwnContenderVerified=true,OwnGroupRole="Attacker"},
                Report=new(){Available=true,Units={new(){EmpireIndex=1,ArmyGuid=1489,UnitGuid=31,
                    BattleUnitGuid=123,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true}}}});
            BattlefieldVisibility.Project(mixed);
            Assert(BattleScope.IsSafe(mixed,new(){0,1,2,14}) &&
                mixed.Military.ActiveBattles.Count(row=>row.DefenderMainArmyGuid==2599)==2 &&
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,input,mixed).Outcome==
                    OrderOutcomeKind.PendingOrUnverified,"A contradictory candidate was filtered into success.");

            // An explicit reinforcement still uses participant membership, not attack attribution.
            var old=Active(frame:110); var next=Active();
            foreach(var v in new[]{old,next})
            {
                IncludeOther(v,true);
                var b=v.Military.ActiveBattles.Single();
                b.AttackerMainArmyGuid=2400; b.OwnEngagementReceipt=null;
            }
            var a=old.Military.OwnArmies[0];
            a.ViewerBattleSlot=null; a.OwnCondition.IsLockedByBattle=false; a.IsLocked=false;
            var join=new GameActionCommandDto{ActionId="join",ActionType="join_battle",
                Parameters=new(){{"armyGuid","1489"},{"battleGuid","4804"}}};
            var accepted=new GameActionResultDto{ActionId=join.ActionId,ActionType=join.ActionType,Succeeded=true,
                OrderType="OrderJoinBattle",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,join,accepted,old,next).Outcome==
                OrderOutcomeKind.Applied,"Explicit join lost its own evidence.");
        });

        Run("EnemyRoute277 only a new matching battle verifies a dispatch",()=>
        {
            var cmd=new GameActionCommandDto{ActionId="synthetic-attack",ActionType="attack_target",
                Parameters=new(){{"attackerArmyGuid","1489"},{"targetGuid","2599"},{"targetTileIndex","2"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderCreateBattle",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                SubmittedTargetTile=2,SubmittedTargetKind="Army",EngagementReceipt=receipt};
            string Verify(EmpireCompleteHumanView before,EmpireCompleteHumanView after,bool expected)
            {
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
                Assert((result.Outcome==OrderOutcomeKind.Applied)==expected &&
                    (!expected || result.Feedback.Contains("battleId=4804")) &&
                    !result.Feedback.Contains(receipt) && !result.Feedback.Contains(ticket.EngagementReceipt) &&
                    !result.Feedback.Contains("PrivateFlag") && !result.Feedback.Contains("DestinationTurn"),
                    "Incorrect battle binding or receipt leak.");
                return result.Feedback;
            }
            string original=Verify(Pair(),Active(),true);
            for(int i=1;i<=4;i++)Assert(Verify(Pair(i),Active(i),true)==original,"Route changed engagement: "+i);
            Verify(Active(frame:110),Active(),false);
            Verify(Pair(),Pair(frame:113),false);
            Verify(Pair(),Active(frame:110),false);
            var z=Active(); z.Meta.LoadId="different"; Verify(Pair(),z,false);
            z=Active(); z.Military.ActiveBattles.Single().DefenderMainArmyGuid=99; Verify(Pair(),z,false);
            z=Active(); z.Military.ActiveBattles.Single().ViewerTurn.EmpireIndex=2; Verify(Pair(),z,false);
            ticket.OrderResponse="Pending"; Verify(Pair(),Active(),false); ticket.OrderResponse="Valid";
            ticket.SubmittedTargetTile=1; Verify(Pair(),Active(),false); ticket.SubmittedTargetTile=2;
            Verify(Pair(),Active(hidden:true),true);
            ticket.EngagementReceipt="11111111111111111111111111111111";
            Verify(Pair(),Active(hidden:true),false);
        });
    }
}
