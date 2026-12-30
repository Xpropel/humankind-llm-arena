using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Handler=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunUnitCollectionChecks(Action<string,Action> run)
    {
        const string item="Curiosity_Era1_World_Unit01";
        const string raw="""{"armyId":"690","x":30,"y":31,"maxTurns":2}""";
        var call=new LlmToolCall{Id="go",Name="move_army",ArgumentsJson=raw};
        var cmd=new GameActionCommandDto{ActionId="go",ActionType="move_army",Parameters=new(){
            ["armyGuid"]="690",["tileIndex"]="2386",["maxTurns"]="2"}};
        var ticket=new GameActionResultDto{ActionId="go",ActionType="move_army",OrderType="OrderGoTo",Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        ArmyCompleteState Army(ulong id,ulong member,int tile)=>new(){
            ArmyGuid=id,OwnerEmpireIndex=1,TileIndex=tile,Column=tile%76,Row=tile/76,IsLocked=false,State="Idle",
            IsAutoExplore=false,IsRetreating=false,TerritoryIndex=17,UnitsTotalCount=1,
            Units=[new(){UnitGuid=member,DefinitionName="Unit_Land_Test"}],
            OwnCondition=new(){IsLockedByBattle=false,HasGoToAction=false,OwnRosterVerified=true}};
        EmpireCompleteHumanView View(int f,bool extra=false)
        {
            bool old=f==10;
            var v=FieldView(1);
            var m=v.Meta;
            m.Turn=4;m.WorldWidth=76;m.WorldHeight=43;m.IsAlive=true;m.EmpireIndex=1;m.EmpireGuid=400;
            m.GameId="test";m.LoadId="load";m.SandboxFrame=f;m.SeatObservationSequence=f;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);m.BridgeVersion=ArenaRelease.Current;
            v.Military.OwnArmies=[Army(690,691,old?2462:2386)];v.Military.OwnSquadrons=[];
            v.Military.VisibleForeignArmies=[];
            if(extra)v.Military.OwnArmies.Add(Army(699,701,2387));
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];v.Map.VisibleCollectibles=[];
            foreach(int i in new[]{2462,2386,2387})
            {
                ulong flag=old && i==2462 || extra && i==2386?690UL:extra && i==2387?699UL:0UL;
                v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Row=i/76,Column=i%76,VisibilityState="LiveVisible",
                    VisibleArmyGuid=flag,TerritoryIndex=17,CollectibleIndex=old && i==2386?9:-1});
            }
            var e=v.EventsAndNotifications;
            e.RecentNotifications=[];e.NotificationCount=old?0:1;
            e.NotificationsTruncated=false;e.UnreadableNotificationCount=0;
            if(old)v.Map.VisibleCollectibles.Add(new(){TileIndex=2386,Row=31,Column=30,CollectibleIndex=9,
                DefinitionName=item,CollectibleType=item,IsVisible=true,TerritoryIndex=17,IsAvailableToCollect=true});
            else e.RecentNotifications.Add(new(){DataType="CuriosityCollectedNotificationData",NotificationId=19,
                ViewerEmpireIndex=1,IsNewThisTurn=true,Turn=4,FirstSeenTurn=4,ObservedAtTurn=4,
                Fields=new(){["ArmyGUID"]="690",["TileIndex"]="2386",["CuriosityDefinitionName"]=item},
                Payload=new(){["ArmyGUID"]=690UL,["TileIndex"]=2386,["CuriosityDefinitionName"]=item}});
            return v;
        }
        Handler.MarchWindow Start(EmpireCompleteHumanView b,EmpireCompleteHumanView f)
        {
            var w=Handler.MarchWindow.Open(b,cmd,ticket)!;w.Add(f);return w;
        }
        EmpireCompleteHumanView PlainArrival(int f,bool flag=false)
        {
            var v=View(f);
            foreach(var a in v.Military.OwnArmies)a.OwnCondition!.CanFurtherGoToAction=false;
            v.Map.VisibleCollectibles.Clear();v.Map.ExploredHexTiles[1].CollectibleIndex=-1;
            v.EventsAndNotifications.RecentNotifications.Clear();v.EventsAndNotifications.NotificationCount=0;
            if(flag)v.Map.ExploredHexTiles[1].VisibleArmyGuid=690;
            return v;
        }
        run("SR37-marker: one delayed player read, exact delivery and no invented marker",()=>{
            foreach(bool synchronized in new[]{true,false})foreach(bool sameFrame in new[]{false,true}){
                var b=PlainArrival(10);var f=PlainArrival(11);var z=PlainArrival(12,synchronized);
                if(sameFrame)z.Meta.SandboxFrame=11;
                var w=Start(b,f);
                int reads=0;
                Task<EmpireCompleteHumanView> Read(EmpireCompleteHumanView prior,int ms,CancellationToken ct){
                    Assert(prior==f && ms==550,"bound wait");reads++;return Task.FromResult(z);
                }
                EmpireCompleteHumanView Check(EmpireCompleteHumanView now)=>Handler.ReadCollectionRosterAsync(
                    cmd,ticket,b,now,w,call,Read,()=>false,()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult();
                Assert(w.ForReceipt(f,cmd,ticket,call).Gap!=null && Check(f)==z && reads==1,"one read");
                var (m,gap)=w.ForReceipt(z,cmd,ticket,call);
                Assert(m?.MarkerPendingAt is {Frame:11,Observation:11,Tile:2386} && m.Positions.Length==2 &&
                    m.Positions[^1].Observation==12 && (gap==null)==synchronized,"observed marker only");
                Assert(Check(z)==z && reads==1,"no second read");
                string body="SUCCESS: accepted\n"+m!.Line();
                bool Delivered(MarchReading value)=>value.Delivered("move_army",raw,"go",body,1,4,b,z);
                Assert(Delivered(m) && !Delivered(m with{MarkerPendingAt=m.Positions[^1]}) &&
                    !Delivered(m with{MarkerPendingAt=m.MarkerPendingAt! with{Tile=2462}}) &&
                    !Delivered(m with{MarkerPendingAt=m.MarkerPendingAt! with{Frame=10}}) &&
                    !Delivered(m with{MarkerPendingAt=m.MarkerPendingAt! with{Observation=10}}),"strict marker clock");
            }
        });
        run("SR37-marker: an exact non-unit pickup is separate from a roster change",()=>{
            const string science="Curiosity_Era1_World_Science02";
            var b=View(10);var f=View(11);var z=View(12);
            foreach(var v in new[]{b,f,z})v.Military.OwnArmies[0].OwnCondition!.CanFurtherGoToAction=false;
            var pickup=b.Map.VisibleCollectibles[0];pickup.DefinitionName=science;pickup.CollectibleType=science;
            int reads=0;
            EmpireCompleteHumanView Check()=>Handler.ReadCollectionRosterAsync(cmd,ticket,b,f,Start(b,f),call,
                (_,ms,_)=>{Assert(ms==550,"marker delay");reads++;return Task.FromResult(z);},()=>false,
                ()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult();
            Assert(Check()==f && reads==0,"mismatched notification");
            var notice=f.EventsAndNotifications.RecentNotifications[0];
            notice.Fields["CuriosityDefinitionName"]=science;notice.Payload["CuriosityDefinitionName"]=science;
            Assert(Check()==z && reads==1 && Handler.UnitSiteReading(cmd,ticket,b,f)==null,"bounded read");
        });
        run("SR37-marker: no delay for conflicting, hidden or already confirmed movements",()=>{
            void Skip(Action<EmpireCompleteHumanView,EmpireCompleteHumanView> mutate){
                var b=PlainArrival(10);var f=PlainArrival(11);mutate(b,f);
                Assert(Handler.ReadCollectionRosterAsync(cmd,ticket,b,f,Start(b,f),call,(_,_,_)=>throw new InvalidOperationException(),
                    ()=>false,()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult()==f,"unexpected read");
            }
            Skip((_,f)=>f.Map.ExploredHexTiles[1].VisibleArmyGuid=690);
            Skip((_,f)=>f.Map.ExploredHexTiles[1].VisibleArmyGuid=999);
            Skip((b,_)=>b.Map.ExploredHexTiles[0].VisibleArmyGuid=0);
            Skip((b,_)=>b.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged");
            Skip((b,_)=>b.Military.OwnArmies[0].IsLocked=true);
            Skip((_,f)=>f.Military.OwnArmies[0].IsRetreating=true);
            Skip((_,f)=>f.Military.OwnArmies[0].OwnCondition!.CanFurtherGoToAction=true);
            Skip((_,f)=>f.Military.OwnArmies[0].Units[0].DefinitionName="Other");
            Skip((_,f)=>f.Military.OwnArmies.Add(Army(700,701,2387)));
            Skip((_,f)=>f.Meta.SeatObservationSequence=10);
            Skip((_,f)=>f.Map.ExploredHexTiles.Add(f.Map.ExploredHexTiles[1]));
        });
        run("SR37-collection: read once and distinguish the player notice from subsequent own roster",()=>{
            var b=View(10);var f=View(11);var z=View(12,true);
            Assert(Handler.UnitSiteReading(cmd,ticket,b,f)?.Contains("no new army yet")==true,"no reward inference");
            var w=Start(b,f);
            int reads=0;
            Task<EmpireCompleteHumanView> Read(EmpireCompleteHumanView prev,int delay,CancellationToken ct){
                Assert(ReferenceEquals(prev,f) && delay==280,"previous");reads++;return Task.FromResult(z);
            }
            var result=Handler.ReadCollectionRosterAsync(cmd,ticket,b,f,w,call,Read,()=>false,
                ()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult();
            Assert(ReferenceEquals(result,z) && reads==1 && w.Finish(z,cmd,ticket,call)?.Positions is
                [ {Frame:10},{Frame:12,Observation:12,Tile:2386} ],"single fresh probe");
            Assert(Handler.UnitSiteReading(cmd,ticket,b,z)?.Contains(
                "new own army 699 with unit 701 at (31,31). Cause unconfirmed")==true,"own row");
            Assert(Handler.ReadCollectionRosterAsync(cmd,ticket,b,z,w,call,Read,()=>false,
                ()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult()==z && reads==1,"no repeat");
        });
        run("SR37-collection: a second-era unit site gets one fresh own roster read",()=>{
            const string site="Curiosity_Era2_World_Unit01";
            var b=View(10);var f=View(11);var z=View(12,true);
            var spot=b.Map.VisibleCollectibles.Single();
            spot.DefinitionName=site;spot.CollectibleType=site;
            foreach(var v in new[]{f,z}){
                var notice=v.EventsAndNotifications.RecentNotifications.Single();
                notice.Fields["CuriosityDefinitionName"]=site;notice.Payload["CuriosityDefinitionName"]=site;
            }
            int reads=0;var window=Start(b,f);
            Task<EmpireCompleteHumanView> Read(EmpireCompleteHumanView from,int delay,CancellationToken ct){
                Assert(from==f && delay==280 && ++reads==1,"one player refresh only");
                return Task.FromResult(z);
            }
            Assert(Handler.UnitSiteReading(cmd,ticket,b,f)?.Contains("no new army yet")==true,"early snapshot");
            var latest=Handler.ReadCollectionRosterAsync(cmd,ticket,b,f,window,call,Read,()=>false,
                ()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult();
            Assert(latest==z && reads==1 && Handler.UnitSiteReading(cmd,ticket,b,latest)?.Contains(
                "new own army 699 with unit 701 at (31,31). Cause unconfirmed")==true,"unconfirmed roster delta");
            Assert(Handler.ReadCollectionRosterAsync(cmd,ticket,b,z,window,call,Read,()=>false,
                ()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult()==z && reads==1,"extra call");
            foreach(string wrong in new[]{item,"Curiosity_Era3_World_Unit01",site+"x",site.ToLowerInvariant()}){
                spot.CollectibleType=wrong;
                Assert(Handler.UnitSiteReading(cmd,ticket,b,z)==null,"mismatched pickup");
                spot.DefinitionName=wrong;
                Assert(Handler.UnitSiteReading(cmd,ticket,b,z)==null,"mismatched notification");
                spot.DefinitionName=site;spot.CollectibleType=site;
            }
            z.Military.OwnArmies[^1].OwnerEmpireIndex=2;
            Assert(Handler.UnitSiteReading(cmd,ticket,b,z)==null,"foreign reinforcement");
            z.Military.OwnArmies[^1].OwnerEmpireIndex=1;
            z.Meta.LoadId="different";
            Assert(Handler.UnitSiteReading(cmd,ticket,b,z)==null,"different load");
        });
        run("SR37-collection: a later observation of the same arrival keeps exactly two points",()=>{
            var b=View(10);var f=View(11);var z=View(12,true);
            z.Meta.SandboxFrame=f.Meta.SandboxFrame;
            var w=Start(b,f);
            var latest=Handler.ReadCollectionRosterAsync(cmd,ticket,b,f,w,call,(_,_,_)=>Task.FromResult(z),
                ()=>false,()=>throw new InvalidOperationException(),default).GetAwaiter().GetResult();
            Assert(ReferenceEquals(latest,z) && w.Finish(z,cmd,ticket,call)?.Positions is
                [{Frame:10},{Frame:11,Observation:12,Tile:2386}] && w.Finish(f,cmd,ticket,call)==null,"restamped arrival");
            var unscoped=Start(b,f);unscoped.Add(z);
            Assert(unscoped.Finish(z,cmd,ticket,call)==null,"ordinary repeated frames remain invalid");
            z.Military.OwnArmies[0].TileIndex=2387;z.Military.OwnArmies[0].Column=31;
            var conflict=Start(b,f);conflict.UpdateArrival(z);
            Assert(conflict.Finish(z,cmd,ticket,call)==null,"no same frame displacement");
        });
        run("SR37-collection: incomplete, hidden or conflicting witnesses never establish a unit",()=>{
            void Deny(Action<EmpireCompleteHumanView> corrupt){
                var z=View(12,true);corrupt(z);
                Assert(Handler.UnitSiteReading(cmd,ticket,View(10),z)==null,"unexpected attribution");
            }
            Deny(z=>z.Military.OwnArmies[1].OwnerEmpireIndex=0);
            Deny(z=>z.Military.OwnArmies[0].IsAutoExplore=true);
            Deny(z=>z.Military.OwnArmies[0].GoToDestinationTileIndex=2386);
            Deny(z=>z.Military.OwnArmies[1].Units[0].UnitGuid=691);
            Deny(z=>z.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false);
            Deny(z=>z.Military.OwnArmies.Add(Army(710,711,2387)));
            Deny(z=>z.EventsAndNotifications.RecentNotifications[0].Payload["TileIndex"]=2387);
            Deny(z=>z.EventsAndNotifications.RecentNotifications[0].IsNewThisTurn=false);
            Deny(z=>z.EventsAndNotifications.NotificationCount=null);
            Deny(z=>z.EventsAndNotifications.RecentNotifications[0].ViewerEmpireIndex=2);
            Deny(z=>z.EventsAndNotifications.NotificationsTruncated=true);
            Deny(z=>z.Map.ExploredHexTiles[2].VisibilityState="Explored");
            Deny(z=>z.Map.ExploredHexTiles[1].CollectibleIndex=9);
            Deny(z=>z.Map.ExploredHexTiles[2].VisibleArmyGuid=555);
            foreach(int missing in new[]{1,2,3}){
                var sample=View(12,true);
                if((missing&1)!=0)sample.Map.ExploredHexTiles[1].VisibleArmyGuid=0;
                if((missing&2)!=0)sample.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                Assert(Handler.UnitSiteReading(cmd,ticket,View(10),sample)==
                    "Unit curiosity collected by army 690 on tile 2386. Rewards unconfirmed. Check the military panel","incomplete flags");
                var prior=View(10);var window=Start(prior,sample);
                var retained=Handler.ReadCollectionRosterAsync(cmd,ticket,prior,sample,window,call,
                    (_,_,_)=>throw new InvalidOperationException(),()=>false,()=>throw new InvalidOperationException(),
                    default).GetAwaiter().GetResult();
                Assert(ReferenceEquals(sample,retained),"no probe after roster change");
            }
            Deny(z=>z.Map.ExploredHexTiles.Add(z.Map.ExploredHexTiles[1]));
            Deny(z=>z.Meta.LoadId="other");
        });
        run("SR37-collection: closed, cancelled and rolled back clocks cannot publish a roster",()=>{
            var b=View(10);var f=View(11);var z=View(12,true);
            int reads=0,failures=0;
            EmpireCompleteHumanView Test(bool closed,CancellationToken ct)=>Handler.ReadCollectionRosterAsync(
                cmd,ticket,b,f,Start(b,f),call,(_,_,_)=>{reads++;return Task.FromResult(z);},
                ()=>closed,()=>failures++,ct).GetAwaiter().GetResult();
            Assert(Test(true,default)==f && reads==0,"closed");
            bool cancelled=false;
            try{Test(false,new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
            Assert(cancelled && reads==0 && failures==0,"cancelled");
            z.Meta.LoadId="invalid";
            Assert(Test(false,default)==f && reads==1 && failures==1,"rollback");
            f.EventsAndNotifications.RecentNotifications[0].Fields["ArmyGUID"]="699";
            Assert(Test(false,default)==f && reads==1,"mismatched notice");
        });
    }
}
