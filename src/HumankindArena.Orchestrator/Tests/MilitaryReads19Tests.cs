using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMilitaryReads19Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Frame(int frame=332)
        {
            var v=FieldView();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.SandboxFrame=frame;
            v.Economy.MoneyStockExact=100m;
            var a=v.Military.OwnArmies[0];
            a.OwnCondition=new(){OwnRosterVerified=true};
            foreach(var u in a.Units)
            {
                u.HasUpgrade=true;u.UpgradeDefinitionName="Next";
                u.UpgradeCostExact=77.005m;u.CanUpgradeNow=true;u.HasUpgradeRightHere=true;
                u.HealthRatio=.75f;u.HealCostExact=5m;
            }
            return v;
        }

        Run("Unknown readiness, active GoTo and genuine zero MP keep distinct meanings across panels and prompts",()=>
        {
            var a=Frame().Military.OwnArmies[0];
            a.OwnCondition=null;
            Assert(ArmyReadinessOptions.Destination(a,12,10)=="Unknown" &&
                ArmyReadinessOptions.VisibleCompact(a).Contains("HasGoToAction=unknown"),"Missing became inactive.");
            a.OwnCondition=new(){HasGoToAction=false,AwakeState="Awake",CanFurtherGoToAction=false};
            Assert(ArmyReadinessOptions.Destination(a,12,10)=="None" && ArmyReadinessOptions.VisibleCompact(a)=="",
                "A confirmed inactive route was lost.");
            a.OwnCondition.HasGoToAction=true;
            Assert(ArmyReadinessOptions.Destination(a,12,10)=="Unknown","Active destination guessed.");
            a.GoToDestinationTileIndex=0;
            Assert(ArmyReadinessOptions.Destination(a,12,10)=="(0,0)" &&
                ArmyReadinessOptions.MovementNotice(a,0).Contains("GoTo is active") &&
                ArmyReadinessOptions.MovementNotice(a,0.000001f)=="" && ArmyReadinessOptions.MovementNotice(a,null)=="",
                "A missing or positive movement reading was treated as zero.");
        });

        Run("The game can quote all candidates with no strategic-qualified member or only an explicit eligible subset",()=>
        {
            var v=Frame();
            var a=v.Military.OwnArmies[0];
            var q=a.OwnCondition.UpgradeQuote=new(){ResourceEligibleUnitIds=[],MoneyExact=154.01m,
                EnoughStrategicForOne=false,EnoughMoney=false};
            a.UpgradeTotalCost=154.01f;
            string Label()=>EnginePanelInspector.VerifiedCareQuote(a,v,true);
            Assert(FormationQuoteScope.Matches(a,1,true,out bool complete) && complete &&
                Label().Contains("all listed candidates=154.01 Money") && Label().Contains("No candidate") &&
                Label().Contains("Treasury below"),Label());
            q.EnoughMoney=null;v.Economy.MoneyStockExact=null;
            Assert(!Label().Contains("Treasury") && Label().Contains("154.01"),"Unobserved affordability.");
            q.EnoughStrategicForOne=true;q.ResourceEligibleUnitIds=[32];q.MoneyExact=77.005m;
            Assert(!FormationQuoteScope.Safe(v,a),"A partial price appeared as the whole formation.");
            a.UpgradeTotalCost=null;
            Assert(Label().Contains("[32] only=77.005") && !Label().Contains("all listed"),Label());
            q.ResourceEligibleUnitIds=[31,32];q.MoneyExact=0m;a.UpgradeTotalCost=0;
            Assert(Label().Contains("candidates=0 Money"),"A genuine zero was dropped.");
            q.ResourceEligibleUnitIds=[32,31,32];Assert(Label()=="","Repeated identifier.");
            q.ResourceEligibleUnitIds=[31,99];Assert(Label()=="","Foreign identifier.");
            q.ResourceEligibleUnitIds=[];Assert(Label()=="","Contradictory positive resource flag.");
            q.EnoughStrategicForOne=null;Assert(Label()=="","Unread resource flag.");
        });

        Run("Explicit military audit requests reject mixed or incomplete modes",()=>
        {
            foreach(var args in new[]{new[]{"--seat","0"},["--army","33"],["--seat","0","--army","33","--x","1"],
                ["--seat","1","--squadron","700","--units","71,71","--x","2","--y","0"],
                ["--seat","1","--squadron","700","--units","71","--x","2"],
                ["--seat","1","--army","33","--target","33","--x","2","--y","0"],
                ["--seat","1","--army","33","--target","500","--y","0"],
                ["--seat","1","--army","33","--target","0","--x","2","--y","0"],
                ["--seat","1","--completed","33","--target","500","--x","2","--y","0"],
                ["--seat","1","--squadron","33","--target","500","--units","88","--x","2","--y","0"],
                ["--seat","1","--army","33","--forest","--forest"],
                ["--seat","1","--army","33","--forest","--target","500","--x","2","--y","0"],
                ["--seat","1","--completed","33","--forest"],
                ["--seat","1","--army","33","--completed","33"],["--seat","1","--army","33","--seat","0"]})
            {
                try { MilitaryReadAudit.Options.Parse(args);throw new Exception("Ambiguous selection."); }
                catch(ArgumentException){}
            }
        });

        static (int Status,JsonElement Result) Read(string[] args,EmpireCompleteHumanView v,EmpireCompleteHumanView after,
            BattlePreviewDto? preview=null)
        {
            int captures=0;
            using var output=new StringWriter();
            int result=MilitaryReadAudit.ReadAsync(MilitaryReadAudit.Options.Parse(args),
                _=>Task.FromResult<EmpireCompleteHumanView?>(++captures==1?v:after),
                (q,_)=>Task.FromResult<FormationMenu?>(new(){Selection=q,Frame=333,
                    Buttons=[new(){Name="UpgradeUnits",MoneyExact=0m,Ready=false}]}),
                (q,_)=>Task.FromResult<StrikeAnswer?>(new(){Selection=q,SandboxFrame=333,Preview=new(){
                    Available=true,IsValid=true,DamageActionType="AirStrike",AttackerEmpireIndex=1,CenterTileIndex=2,
                    Results=[new(){TileIndex=2,EmpireIndex=2,EntityGuid=500,TargetEntityType="Army",
                        HealthDamageMinimum=0m,HealthDamageMaximum=0m}]} }),
                output,CancellationToken.None,(seat,q,_)=>{
                    Assert(seat==1 && q.ArmyGuid==33 && q.TargetArmyGuid==500 && q.Approach==null &&
                        q.ExpectedGameId==v.Meta.GameId && q.ExpectedLoadId==v.Meta.LoadId &&
                        q.ExpectedTurn==v.Meta.Turn,"Unexpected selector.");
                    return Task.FromResult(preview);
                }).GetAwaiter().GetResult();
            string text=output.ToString();
            Assert(!text.Contains("SECRET") && !text.Contains("unit-test") && !text.Contains("EntityGuid\":"),"Raw seat data printed.");
            using var doc=JsonDocument.Parse(text);
            var row=doc.RootElement.Clone();
            Assert(row.GetProperty("orders").GetInt32()==0,"Military read sent an order.");
            return(result,row);
        }

        Run("Military audit separates snapshot costs from read-only preview fields and drops stale results",()=>
        {
            var a=Frame();var z=Frame(335);
            a.Military.VisibleForeignArmies[0].Name=z.Military.VisibleForeignArmies[0].Name="SECRET";
            a.Military.OwnArmies[0].UpgradeTotalCost=z.Military.OwnArmies[0].UpgradeTotalCost=0;
            var (status,menu)=Read(["--seat","1","--army","33","--turn","127"],a,z);
            Assert(status==0 && menu.GetProperty("snapshotFields").ToString().Contains("ArmyCompleteState.UpgradeTotalCost") &&
                menu.GetProperty("onDemandFields").ToString().Contains("FormationButton.Ready"),menu.ToString());
            string[] args=["--seat","1","--squadron","700","--units","71,72","--x","2","--y","0"];
            var (code,air)=Read(args,a,z);
            Assert(code==0 && air.GetProperty("queries").GetInt32()==1 &&
                air.GetProperty("onDemandFields").ToString().Contains("BombardResultDto.HealthDamageMinimum") &&
                air.GetProperty("snapshotFields").GetArrayLength()==0,air.ToString());
            z.Meta.LoadId="reload";
            var (failed,mismatch)=Read(args,a,z);
            Assert(failed==2 && mismatch.GetProperty("onDemandFields").GetArrayLength()==0,"A stale answer was counted.");
            z.Meta.LoadId=a.Meta.LoadId;a.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(Read(args,a,z).Result.GetProperty("queries").GetInt32()==0,"Fogged cursor called.");
        });

        Run("A read-only field preview separates a blocked direct order from denial and stale contacts",()=>
        {
            var a=Frame();var z=Frame(335);
            var p=new BattlePreviewDto
            {
                ViewerEmpireIndex=1,AttackerEmpireIndex=1,AttackerArmyGuid=33,AttackerTileIndex=0,AttackerPositionTileIndex=0,
                Turn=a.Meta.Turn,LoadId=a.Meta.LoadId,GameId=a.Meta.GameId,ResultFrame=333,Message="SECRET",
                DefenderEmpireIndex=2,DefenderGuid=500,DefenderKind="Army",BattleTileIndex=2,
                Succeeded=true,IsValid=true,EngineValid=true,IsFinished=false,RequestStatus="Completed",
                Attacker=new(){EmpireIndex=1},Defender=new(){EmpireIndex=2},DirectOrderAllowed=false,
                BattleCreationAllowed=true,AttackDiplomaticAbility=false
            };
            string[] args=["--seat","1","--army","33","--target","500","--x","2","--y","0"];
            (int Status,JsonElement Result) Check()=>Read(args,a,z,p);
            var (status,answer)=Check();
            Assert(status==0 && answer.GetProperty("queries").GetInt32()==1 && answer.GetProperty("previewValid").GetBoolean() &&
                !answer.GetProperty("directOrderAllowed").GetBoolean() && answer.GetProperty("battleCreationAllowed").GetBoolean() &&
                !answer.GetProperty("attackDiplomaticAbility").GetBoolean(),answer.ToString());
            p.DirectOrderAllowed=true;Assert(Check().Status==2,"Contradictory direct order and diplomatic flags.");
            p.AttackDiplomaticAbility=true;Assert(Check().Status==0,"An eligible direct selection disappeared.");
            p.DirectOrderAllowed=p.AttackDiplomaticAbility=p.BattleCreationAllowed=null;
            p.IsValid=false;p.EngineValid=false;p.Attacker=p.Defender=null;
            var (code,refusal)=Check();
            Assert(code==0 && !refusal.GetProperty("previewValid").GetBoolean() &&
                refusal.GetProperty("directOrderAllowed").ValueKind==JsonValueKind.Null,"A native refusal became a transport failure.");
            p.ResultFrame=331;Assert(Check().Status==2,"Pre-request answer.");
            p.ResultFrame=336;Assert(Check().Status==2,"No enclosing frame after the answer.");
            p.ResultFrame=333;z.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var stale=Check();
            Assert(stale.Status==2 && stale.Result.GetProperty("previewValid").ValueKind==JsonValueKind.Null,
                "A lost contact supplied a reading.");
            a.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(Check().Result.GetProperty("queries").GetInt32()==0,"Probed a fogged army.");
        });

        Run("Forest inspection reports visible authorised rows and independently proves only complete same-turn routes",()=>
        {
            var a=Frame();var z=Frame(335);
            foreach(var v in new[]{a,z})
            {
                v.Meta.IsAlive=true;
                var own=v.Military.OwnArmies[0];
                own.State="Idle";own.OwnCondition.IsLockedByBattle=false;own.OwnCondition.HasGoToAction=false;
                v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                v.Military.VisibleForeignArmies.Clear();
            }
            bool late=false,stale=false;
            var targets=new List<CutForestTargetPreviewDto>{
                new(){TileIndex=0,Column=0,Row=0,CanCut=true,FailureFlags="None"},
                new(){TileIndex=1,Column=1,Row=0,CanCut=true,FailureFlags="None",Duration=2},
                new(){TileIndex=2,Column=2,Row=0,CanCut=false,FailureFlags="ActionProhibited"}
            };
            (int status,JsonElement answer) Check()
            {
                using var output=new StringWriter();
                int reads=0;
                int code=MilitaryReadAudit.ReadAsync(MilitaryReadAudit.Options.Parse(
                    ["--forest","--seat","1","--army","33","--turn","127"]),
                    _=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?a:z),
                    (_,_)=>throw new Exception("Menu"),(_,_)=>throw new Exception("Strike"),output,default,
                    forest:(q,v,_)=>Task.FromResult<NativeCombatQueryResponse?>(new(){
                        Selection=q,Succeeded=true,RequestStatus="Valid",SandboxFrame=stale?331:333,
                        CutForest=new(){ArmyGuid=33,ArmyFailureFlags="None",Targets=targets}}),
                    path:(seat,q,_)=>{
                        Assert(seat==1 && q.ArmyGuid==33 && q.ExpectedOriginTileIndex==0 && q.TargetTileIndex==1 &&
                            q.ExpectedTurn==127 && q.Options.MaxTurns==1,"An unapproved cursor or route was requested.");
                        return Task.FromResult<RoutePreviewResponseDto?>(new(){ViewerEmpireIndex=1,ArmyGuid=33,
                            LoadId=a.Meta.LoadId,Turn=127,Succeeded=true,OriginTileIndex=0,TargetTileIndex=1,
                            EffectiveOptions=new(){MaxTurns=1},TotalSteps=1,StepTileIndices=[1],PathResultStatus="Success",
                            TurnsRequired=late?2:1,Steps=[new(){TileIndex=1,StepIndex=0,Column=1,Row=0,TurnIndex=1,IsExplored=true}]});
                    }).GetAwaiter().GetResult();
                using var doc=JsonDocument.Parse(output.ToString());
                var row=doc.RootElement.Clone();
                Assert(row.GetProperty("orders").GetInt32()==0,"An order appeared during forest inspection.");
                return(code,row);
            }
            var (status,answer)=Check();
            var rows=answer.GetProperty("forest").GetProperty("candidates");
            Assert(status==0 && answer.GetProperty("queries").GetInt32()==2 && rows.GetArrayLength()==2 &&
                rows[0].GetProperty("x").GetInt32()==1 && rows[0].GetProperty("routeVerified").GetBoolean() &&
                rows[0].GetProperty("handoffChecksPassed").GetBoolean() && rows[0].GetProperty("nativeSteps").GetInt32()==1 &&
                rows[1].GetProperty("atOrigin").GetBoolean() && rows[1].GetProperty("routeVerified").ValueKind==JsonValueKind.Null,
                answer.ToString());
            late=true;
            rows=Check().answer.GetProperty("forest").GetProperty("candidates");
            Assert(rows.EnumerateArray().Any(x=>x.GetProperty("x").GetInt32()==1 &&
                !x.GetProperty("routeVerified").GetBoolean() && !x.GetProperty("handoffChecksPassed").GetBoolean() &&
                x.GetProperty("nativeSteps").ValueKind==JsonValueKind.Null),"Late route passed.");
            stale=true;Assert(Check().status==2,"A stale menu survived.");
            stale=false;z.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            var lost=Check();
            Assert(lost.status==2 && lost.answer.GetProperty("queries").GetInt32()==1 &&
                lost.answer.GetProperty("forest").ValueKind==JsonValueKind.Null,"A lost target was probed.");
            z.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            targets.Add(targets[1]);Assert(Check().status==2,"Duplicate candidate.");
        });

        Run("Only a verified completed own operation can contribute the seven receipt fields",()=>
        {
            var a=Frame();var z=Frame(338);
            foreach(var v in new[]{a,z})v.Military.CompletedRansacks.Add(new(){
                ArmyGuid=33,ArmyEmpireIndex=1,TileIndex=0,Column=0,Row=0,InitialDuration=2,
                TurnCompleted=126,TargetType="RoundHouse",MoneyRewardReceivedExact=0m,FoodRewardReceivedExact=0m,
                ScienceRewardReceivedExact=0m,FameRewardReceivedExact=0m,PopulationRewardReceivedExact=0m,
                InfluenceRewardReceivedExact=1.75m});
            string[] args=["--seat","1","--completed","33"];
            var (status,row)=Read(args,a,z);
            Assert(status==0 && row.GetProperty("snapshotFields").GetArrayLength()==7 &&
                row.GetProperty("queries").GetInt32()==0,row.ToString());
            z.Military.CompletedRansacks[0].ArmyEmpireIndex=2;
            Assert(Read(args,a,z).Status!=0,"Wrong participant.");
        });
    }
}
