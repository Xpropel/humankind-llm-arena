#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Validate the current player readouts and legacy compatibility.
internal static class R272SeaStatusTests
{
    private static EmpireCompleteHumanView View()
    {
        var v=new EmpireCompleteHumanView {
            Meta=new(){GameId="synthetic",LoadId="isolated",EmpireIndex=0,EmpireGuid=15,
                WorldWidth=10,WorldHeight=8,SandboxFrame=501,SeatObservationSequence=42,Turn=28,
                BridgeVersion="0.6.20",NumberOfMajorEmpires=4,EmpireName="Self",FameLeaderboardEnabled=true,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(501),IsAlive=true},
            EraAndCulture=new(){CurrentEraIndex=2,CurrentFactionName="Fixture",CurrentFactionLocalizedName="Self"},
            Diplomacy=new(){GrievanceViewerEmpireIndex=0},
            Map=new(){TotalWorldTiles=80,HexTilesIncluded=true,ExploredTileCount=1,VisibleTileCount=1,
                ExploredHexTiles=[new(){TileIndex=24,Column=4,Row=2,TerritoryIndex=1,VisibleArmyGuid=777,
                    VisibilityState="LiveVisible",IsWater=true,MovementType="ShallowWater",TerrainType="TerrainType_CoastalWater"}],
                ExploredTerritories=[new(){TerritoryIndex=1,Claimed=false,OwnerEmpireIndex=-1}]}
        };
        v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
        v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=0,ArmyGuid=777,TileIndex=24,Column=4,Row=2,
            TerritoryIndex=1,State="Idle",IsLocked=false,IsOnWater=true,CanLostAtSea=true,
            IsLostAtSea=null,IsLostAtSeaFatal=null,UnitsTotalCount=1,
            OwnCondition=new(){OwnRosterVerified=true},
            Units=[new(){UnitGuid=702,DefinitionName="FixtureUnit",HealthRatio=1,MovementRatio=1}]});
        v.EventsAndNotifications.RecentNotifications.Add(new(){NotificationId=19,ViewerEmpireIndex=0,ObservedAtTurn=28,
            FirstSeenTurn=27,IsNewThisTurn=false,Category="ArmyLostAtSea",DataType="ArmyLostAtSeaNotificationData",
            Status="Read",Flags="None",PayloadComplete=true,
            Fields=new(){["ArmyGUID"]="777"},Payload=new(){["ArmyGUID"]=777UL}});
        return v;
    }

    private static string Prompt(EmpireCompleteHumanView v)
    {
        var method=typeof(TurnPromptAssembler).GetMethod("BuildLayer2ComprehensiveHudState",
            BindingFlags.Static|BindingFlags.NonPublic)??throw new InvalidOperationException("HUD builder");
        return (string)method.Invoke(null,new object?[]{v,null,0,null,null,null,PromptVerbosity.Full,null,null})!;
    }

    private static string Notice(EmpireCompleteHumanView v,TurnNotificationDto n)
    {
        var method=typeof(TurnPromptAssembler).GetMethod("FormatCleanNotificationSummary",
            BindingFlags.Static|BindingFlags.NonPublic)??throw new InvalidOperationException("Notice");
        return (string)method.Invoke(null,new object[]{n,10,v})!;
    }

    public static int Run(bool patched=true)
    {
        int count=0;
        void Check(bool ok,int id)
        {
            count++;
            if(!ok)throw new InvalidOperationException("R272SeaStatusTests "+id.ToString(CultureInfo.InvariantCulture));
        }
        var v=View();var a=v.Military.OwnArmies.Single();var n=v.EventsAndNotifications.RecentNotifications.Single();
        string Tag()=>EnginePanelInspector.FormatArmySeaRiskTag(a,v);
        string Current()=>Notice(v,n);
        string Military()=>EnginePanelInspector.InspectPanel(v,"military",null);
        PlayerViewBoundary.Check(v,0,"synthetic",28);
        Check(OwnSeaReadout.Describe(v,a).Contains("IsLostAtSea=unknown"),1);
        foreach(string line in new[]{Tag(),Military(),Prompt(v)})
        {
            Check(line.Contains("CanLostAtSea=`True`") && line.Contains("IsLostAtSea=`unknown`")==patched,2);
            Check(line.Contains("IsLostAtSea=`False`")!=patched && line.Contains("OnShallowWater (Safe")!=patched,3);
        }
        foreach(string alert in new[]{Current(),EnginePanelInspector.InspectPanel(v,"notifications",null),Prompt(v)})
        {
            Check(alert.Contains("Current IsLostAtSea=unknown")==patched,4);
            Check(alert.Contains("STILL ALIVE")!=patched,5);
        }
        Check(Current().Contains("native event turn unreported"),6);
        a.IsLostAtSea=false;
        Check(Tag().Contains("OnShallowWater") && Tag().Contains("IsLostAtSea=`False`"),7);
        Check(Current().Contains("F501 IsLostAtSea=False")==patched && Current().Contains("SAFE NOW")!=patched,8);
        n.Payload["ArmyGUID"]=JsonSerializer.SerializeToElement(777UL);
        Check(Current().Contains("F501 IsLostAtSea=False")==patched,9);
        v.Map.ExploredHexTiles.Single().VisibleArmyGuid=0;
        Check(Tag().Contains("OnShallowWater")!=patched && Tag().Contains("IsLostAtSea=`False`"),10);
        a.IsLostAtSea=true;a.IsLostAtSeaFatal=true;a.TurnsBeforeDyingInDeepWater=1;
        Check(Tag().Contains("**LOST_AT_SEA**") && Tag().Contains("FatalNextTurn=`True`"),11);
        Check(Current().Contains("F501 IsLostAtSea=True")==patched,12);
        a.IsLostAtSea=a.IsLostAtSeaFatal=null;a.Flags="AtHighSea";a.GoToDestinationTileIndex=27;
        foreach(bool? underway in new bool?[]{true,false,null})
        {
            a.OwnCondition.HasGoToAction=underway;
            Check(Tag().Contains("cancel_move")== (underway==true) && Tag().Contains("ON_DEEP_WATER"),13);
            Check(Tag().Contains("IsLostAtSea=`unknown`")==patched && !Tag().Contains("IsLostAtSea=`False`"),14);
        }
        n.ViewerEmpireIndex=1;
        Check(Current()=="Notification unavailable.",15);
        n.ViewerEmpireIndex=0;n.ObservedAtTurn=27;
        Check(Current()=="Notification unavailable.",16);
        n.ObservedAtTurn=28;n.Category="ArmyLostAtSeaDestroyed";n.DataType="ArmyLostAtSeaDestroyedNotificationData";
        n.Fields.Clear();n.Payload.Clear();
        Check(Current().Contains("DESTROYED at Sea") && !Current().Contains("Current IsLostAtSea"),17);

        if(patched)
        {
            // Exercise the state join alone against intentionally inconsistent objects.
            void Missing(int index,Action<EmpireCompleteHumanView,ArmyCompleteState,TurnNotificationDto> edit)
            {
                var f=View();var own=f.Military.OwnArmies.Single();var note=f.EventsAndNotifications.RecentNotifications.Single();
                own.IsLostAtSea=false;
                edit(f,own,note);
                var summary=Notice(f,note);
                Check(summary.Contains("Current IsLostAtSea=unknown") && !summary.Contains("F501 IsLostAtSea=") &&
                      !summary.Contains("SAFE NOW") && !summary.Contains("STILL ALIVE"),index);
            }
            Missing(20,(f,b,x)=>x.Fields.Clear());
            Missing(21,(f,b,x)=>x.Payload.Clear());
            Missing(22,(f,b,x)=>x.Payload["ArmyGUID"]=778UL);
            Missing(23,(f,b,x)=>x.Payload["ArmyGUID"]="777");
            Missing(24,(f,b,x)=>x.Fields["ArmyGUID"]="0777");
            Missing(25,(f,b,x)=>x.PayloadComplete=false);
            Missing(26,(f,b,x)=>x.Status="Obsolete");
            Missing(27,(f,b,x)=>x.Flags="Read, Obsolete");
            Missing(28,(f,b,x)=>f.Military.OwnArmies.Clear());
            Missing(29,(f,b,x)=>b.OwnerEmpireIndex=1);
            Missing(30,(f,b,x)=>b.OwnCondition.OwnRosterVerified=false);
            Missing(31,(f,b,x)=>b.OwnCondition.OwnRosterVerified=null);
            Missing(32,(f,b,x)=>f.Military.OwnArmies.Add(b));
            Missing(33,(f,b,x)=>b.UnitsTotalCount=2);
            Missing(34,(f,b,x)=>f.EventsAndNotifications.RecentNotifications.Add(x));
            Missing(35,(f,b,x)=>f.Military.OwnArmies.Add(new(){OwnerEmpireIndex=0,ArmyGuid=987,Units=[new(){UnitGuid=702}]}));
            Missing(36,(f,b,x)=>f.Meta.SeatObservationSequence=null);
            Missing(37,(f,b,x)=>f.UnavailableSections.Add("Domain9.Military"));
            Missing(38,(f,b,x)=>f.Meta.LoadId="");
            Missing(39,(f,b,x)=>{x.Fields.Clear();x.Payload.Clear();x.Fields["TileIndex"]="24";});
            var fake=View();var row=fake.EventsAndNotifications.RecentNotifications.Single();
            row.Category="Unknown";row.DataType="UnknownNotificationData";row.Fields["Title"]="ArmyLostAtSeaDestroyed";
            Check(!Notice(fake,row).Contains("DESTROYED at Sea"),40);
        }
        var old=View();var previous=old.Military.OwnArmies.Single();previous.IsLostAtSea=false;
        old.Meta.BridgeVersion="0.6.17";
        Check(EnginePanelInspector.FormatArmySeaRiskTag(previous,old).Contains("OnShallowWater (Safe, IsLostAtSea=`False`)"),41);
        Check(Notice(old,old.EventsAndNotifications.RecentNotifications.Single()).Contains("SAFE NOW"),42);
        return count;
    }
}
