#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Validate the current player readouts and legacy compatibility.
internal static class R272WarNoticeTests
{
    private static EmpireCompleteHumanView View(bool visible=true)
    {
        var v=new EmpireCompleteHumanView {
            Meta=new(){GameId="fixture",LoadId="isolated",Turn=35,EmpireGuid=76,EmpireIndex=0,
                EmpireName="Self",NumberOfMajorEmpires=4,SandboxFrame=324,SeatObservationSequence=198,
                WorldWidth=10,WorldHeight=8,BridgeVersion="0.6.20",IsAlive=true,FameLeaderboardEnabled=true,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(88),
                KnownFameStandings=[new(){EmpireIndex=0,EmpireName="Self",IsAlive=true,IsSelf=true}]},
            EraAndCulture=new(){CurrentEraIndex=6,CurrentFactionName="Fixture",CurrentFactionLocalizedName="Self"},
            Diplomacy=new(){GrievanceViewerEmpireIndex=0},
            Map=new(){TotalWorldTiles=80,HexTilesIncluded=true,ExploredTileCount=1,VisibleTileCount=visible?1:0,
                ExploredHexTiles=[new(){TileIndex=24,Column=4,Row=2,TerritoryIndex=5,BorderDistance=-1,
                    VisibilityState=visible?"LiveVisible":"ExploredFogged"}],
                ExploredTerritories=[new(){TerritoryIndex=5,OwnerEmpireIndex=null,Claimed=true,
                    SettlementCenterTileIndex=-1,AdminCenterTileIndex=-1}]}
        };
        return v;
    }

    private static string Hud(EmpireCompleteHumanView v,int level=0)
    {
        // The real HUD builder and its normal caps. No model, notebook, or manuals required.
        var method=typeof(TurnPromptAssembler).GetMethod("BuildLayer2ComprehensiveHudState",
            BindingFlags.Static|BindingFlags.NonPublic)??throw new InvalidOperationException("HUD builder");
        return (string)method.Invoke(null,new object?[]{v,null,0,null,null,null,PromptVerbosity.ForLevel(level),null,null})!;
    }

    private static string MainPanel(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"military",null);
    private static string Actions(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"military","ransack");
    private static string Air(EmpireCompleteHumanView v,HashSet<ulong>? filter=null)
    {
        var sb=new StringBuilder();
        EnginePanelInspector.AppendActiveNuclearStrikesSection(sb,v,filter);
        return sb.ToString();
    }

    private static NuclearStrikeDto Row(bool? canceled,int from=2,int to=0)=>new(){
        InstigatorEmpireIndex=from,TargetEmpireIndex=to,TargetTileIndex=24,TargetColumn=4,TargetRow=2,
        Radius=2,TurnLaunched=35,TurnToTrigger=36,IsFirst=true,IsFirstCapital=false,IsCanceled=canceled};

    private static void Project(EmpireCompleteHumanView v)
    {
        BattlefieldVisibility.Project(v);
        PlayerViewBoundary.Check(v,0,"fixture",35);
        if(v.UnavailableSections.Count!=0)throw new InvalidOperationException("Incomplete fixture");
    }

    public static int Run(bool patched=true)
    {
        int count=0;
        void Check(bool ok,int n)
        {
            if(!ok)throw new InvalidOperationException("R272WarNoticeTests "+n);
            count++;
        }

        // A positive territorial claim can coexist with a deliberately masked target.
        var v=View();
        v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
        v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=0,ArmyGuid=777,Column=4,Row=2,TileIndex=24,
            TerritoryIndex=5,State="Ransacking",IsLocked=false,UnitsTotalCount=1,OwnCondition=new(){OwnRosterVerified=true},
            Units=[new(){UnitGuid=888,DefinitionName="FixtureUnit",MovementRatio=1,HealthRatio=1}]});
        v.Map.ExploredHexTiles.Single().VisibleArmyGuid=777;
        v.Military.ActiveRansacks.Add(new(){ArmyGuid=777,ArmyEmpireIndex=0,TargetEmpireIndex=2,TargetType="District",
            TileIndex=24,Column=4,Row=2,InitialDuration=3,RemainingTurns=2});
        Project(v);
        var raid=v.Military.ActiveRansacks.Single();
        Check(raid.TargetEmpireIndex==-1 && v.Map.ExploredTerritories.Single() is {Claimed:true,OwnerEmpireIndex:null},1);
        foreach(string page in new[]{MainPanel(v),Actions(v)})
            Check(page.Contains("owner unknown")==patched && page.Contains("Unclaimed/Neutral")!=patched,2);
        string hud=Hud(v);
        Check(hud.Contains("vs owner unknown")==patched && hud.Contains("vs E-1")!=patched,3);
        Check(!patched || !hud.Contains("vs owner unknown ``"),4);
        v.Map.ExploredTerritories.Single().OwnerEmpireIndex=0;
        Check(Actions(v).Contains("owner unknown")==patched,5); // never infer from the border
        v.Meta.KnownFameStandings.Add(new(){EmpireIndex=2,IsAlive=true,EmpireName="Other"});
        raid.TargetEmpireIndex=2;
        Project(v);
        Check(Actions(v).Contains("-> E2 District") && MainPanel(v).Contains("ransacking E2 District"),6);
        Check(Hud(v).Contains("vs E2"),7);
        raid.TargetEmpireIndex=-1;raid.TargetType="RoundHouse";v.Meta.BridgeVersion="0.6.17";
        Check(Actions(v).Contains("Unclaimed/Neutral RoundHouse") && MainPanel(v).Contains("Unclaimed/Neutral RoundHouse"),8);

        var report=View();var canceled=Row(true);report.Military.ActiveNuclearStrikes.Add(canceled);
        Project(report);
        Check(report.Military.ActiveNuclearStrikes.Single().InstigatorEmpireIndex==-1 &&
            ActionAvailabilityEvaluator.IsAllocatedNuclearStrike(canceled),9);
        foreach(var text in new[]{MainPanel(report),Air(report)})
        {
            Check(text.Contains("IsCanceled=`True`") && text.Contains("T36"),10);
            Check(text.Contains("Detonates")!=patched && text.Contains("STRIKE CANCELED")==patched,11);
            Check(text.Contains("E-1")!=patched && text.Contains("### Active Nuclear Strikes")!=patched,12);
        }
        foreach(int level in new[]{0,3})
        {
            var alert=Hud(report,level);
            Check(alert.Contains("STRIKE CANCELED")==patched && alert.Contains("STRIKE IN PROGRESS")!=patched,13);
            Check(alert.Contains("Triggers T36")!=patched && alert.Contains("unknown -> E0")==patched,14);
        }
        canceled.OwnLauncherUnitGuid=987654321; // malformed foreign launcher must stay hidden
        Check(!MainPanel(report).Contains("987654321") && !Air(report).Contains("987654321") &&
            Air(report,new(){987654321})=="",15);
        canceled.OwnLauncherUnitGuid=null;
        canceled.IsCanceled=null;
        Check(Hud(report).Contains("cancellation unknown")==patched && Air(report).Contains("cancellation unknown")==patched,16);
        Check(!Air(report).Contains("IsCanceled=`False`"),17);
        canceled.IsCanceled=false;
        Check(Hud(report).Contains("STRIKE IN PROGRESS") && Air(report).Contains("IsCanceled=`False`"),18);
        foreach(int turn in new[]{34,35,int.MaxValue})
        {
            canceled.TurnToTrigger=turn;
            Check(Hud(report).Contains("STRIKE IN PROGRESS")!=patched && Air(report).Contains("outcome unknown")==patched,19);
        }
        canceled.TurnToTrigger=36;canceled.TurnLaunched=37;
        Check(Hud(report).Contains("STRIKE IN PROGRESS")!=patched,20);
        canceled.TurnLaunched=35;canceled.IsCanceled=true;
        var own=Row(false,0,2);own.OwnLauncherUnitGuid=4502;
        report.Meta.KnownFameStandings.Add(new(){EmpireIndex=2,EmpireName="Other",IsAlive=true});
        report.Military.ActiveNuclearStrikes.Add(own);
        Project(report);
        string both=Air(report);
        Check(both.Contains("### Active Nuclear Strikes") && both.Contains("IsCanceled=`True`") &&
            both.Contains("IsCanceled=`False`") && both.Contains("OwnLauncherUnitId=`4502`"),21);
        Check(Air(report,new(){4502}).Contains("OwnLauncherUnitId=`4502`") &&
            !Air(report,new(){4502}).Contains("IsCanceled=`True`"),22);
        Check(!Hud(report).Contains("OwnLauncherUnitId") && canceled.InstigatorEmpireIndex==-1,23);
        var hidden=View(false);hidden.Military.ActiveNuclearStrikes.Add(Row(false,2,1));
        Project(hidden);
        Check(hidden.Military.ActiveNuclearStrikes.Count==0 && Air(hidden)=="" && !Hud(hidden).Contains("[NUCLEAR STRIKE"),24);
        var ownFog=View(false);ownFog.Military.ActiveNuclearStrikes.Add(Row(null,0,1));
        Project(ownFog);
        Check(ownFog.Military.ActiveNuclearStrikes.Single().TargetEmpireIndex==-1 &&
            Hud(ownFog).Contains("E0 -> unknown")==patched,25);
        var mismatch=View();var bad=Row(false);bad.TargetRow=6;mismatch.Military.ActiveNuclearStrikes.Add(bad);
        Project(mismatch);
        Check(!mismatch.Military.ActiveNuclearStrikes.Any() && !Hud(mismatch).Contains("[NUCLEAR STRIKE"),26);
        var prior=View();prior.Meta.BridgeVersion="0.6.17";prior.Military.ActiveNuclearStrikes.Add(Row(null));
        Check(Hud(prior).Contains("[NUCLEAR STRIKE IN PROGRESS]") && Air(prior).Contains("Detonates=`T36`"),27);
        return count;
    }
}
