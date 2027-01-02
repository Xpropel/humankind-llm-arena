using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void Cursor11Tests(Action<string,Action> run)
    {
        DeploymentDiscovery292Tests(run);
        DeploymentSight296Tests(run);
        RunBattleCursor307Tests(run);
        RunLaterMoveCursor317Tests(run);
        RunBattleSight318Tests(run);
        RunBattleMoveLimit318Tests(run);
        RunRejectedAttack312Tests(run);
        RunBattleRange312Tests(run);
        static BattleCellResult Pair(BattleCellRequest q,bool moving=true)
        {
            return new(){Selection=q,Action=moving?TacticalRules.MoveAttack:TacticalRules.Attack,
                Succeeded=true,SandboxFrame=333,Path=moving?[0,1,2]:[],PenultimateTileIndex=moving?1:null,
                Forecast=new(){OwnBattleUnit=q.Unit,ContactTile=q.To,AttackerTileIndex=moving?1:q.From,
                    DamageMin=0,DamageMax=1.25f,OwnStrength=23.5f,ContactStrength=0,ResponseMin=0,ResponseMax=2,
                    OwnCombatStrengthBreakdown=[new(){BaseValue="Deficit",OwnLabel="own detail",Gain=-1}],
                    ContactCombatStrengthBreakdown=[new(){BaseValue="Standard",Gain=0}]}};
        }
        static ToolProcessOutcome Show(EmpireCompleteHumanView view,string id,Func<BattleCellRequest,BattleCellResult?> get)=>
            LiveBattleCellPanel.ReadAsync(view,view.Meta.EmpireIndex,view.Meta.Turn,"battle:99:"+id,null,
                (q,_)=>Task.FromResult(get(q)),default).GetAwaiter().GetResult();

        run("SR37 unconfirmed open battle move distinguishes the range from the selected cell",()=>{
            var v=TacticalView();v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.SeatObservationSequence=18;
            var q=TacticalRules.Select(v,99,88,1,TacticalRules.Move)!;
            var cmd=new GameActionCommandDto{ActionId="cursor",ActionType="battle_tactical",Parameters=TacticalRules.Bind(q,TacticalRules.Move)};
            var ticket=new GameActionResultDto{ActionId="cursor",ActionType=cmd.ActionType,OrderResponse="BridgeRejected",
                Message="Battle selection unavailable. Refresh your military panel and verify the phase, acting side, battle unit and visible cell."};
            string Text()=>SimulationOrderToolHandler.UnconfirmedBattleMove(cmd,ticket,v);
            string line=Text();
            Assert(line.Contains("No native move was posted") && line.Contains("F332, battle 99 round 1") &&
                line.Contains("unit 88 (0,0) to (1,0)") && line.Contains("battle:99:unit:88:1:0") && !line.Contains("enemy"),"Move fallback "+line);
            ticket.OrderType="OrderBattleMove";Assert(Text()=="","Posted order");ticket.OrderType="";
            ticket.PostOrderResponseValue=0;Assert(Text()=="","Native response");ticket.PostOrderResponseValue=null;
            ticket.IsTimeout=true;Assert(Text()=="","Timeout");ticket.IsTimeout=false;
            cmd.Parameters["round"]="2";Assert(Text()=="","Stale round");cmd.Parameters["round"]="1";
            cmd.Parameters["target"]="enemy";Assert(Text()=="","Contact");cmd.Parameters["target"]="open";
            v.Meta.EmpireIndex++;Assert(Text()=="","Different viewer");
        });
        static EmpireCompleteHumanView MoveActor(int seat=1)
        {
            var v=TacticalView(seat);
            v.Meta.IsAlive=true;v.Meta.BridgeVersion="0.6.20";v.Meta.SeatObservationSequence=27;
            v.Meta.WorldSeed=null;v.Meta.CapturedAtUtc=DateTimeOffset.UtcNow;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;
            b.Report.SimulationBattleState=b.BattleState;
            return v;
        }
        static BattleCellResult Range(BattleCellRequest q,params int[] tiles)=>new(){
            Selection=q,Succeeded=true,SandboxFrame=332,Reachable=tiles.ToList()};
        static BattleCellResult Move(BattleCellRequest q)=>new(){
            Selection=q,Succeeded=true,SandboxFrame=332,Action=TacticalRules.Move,Path=[q.To]};
        static EmpireCompleteHumanView FirstRound(int seat=1)
        {
            var v=MoveActor(seat);var b=v.Military.ActiveBattles.Single();
            b.CurrentRound=b.Report.RoundCount=0;b.ArenaSize=4;
            b.ViewerTurn.OwnGroupRole="Attacker";b.ViewerTurn.BattleSightOnly=[3];
            b.ViewerTurn.RequireManualBattles=true;
            return v;
        }
        static string Panel(EmpireCompleteHumanView v,string suffix="")=>
            HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"military","battle:99"+suffix);
        const string movesHint="battle:99:unit:<battleUnitId>:moves";
        run("R291 battle discovery lists checked moves before the first read on each acting seat",()=>{
            for(int seat=0;seat<4;seat++){
                var v=FirstRound(seat);
                foreach(string suffix in new[]{"",":roster",":targets"}){
                    string text=Panel(v,suffix);
                    Assert(text.Split(movesHint,StringSplitOptions.None).Length==2 &&
                        text.Contains("Sight and range alone cannot confirm a move.") &&
                        !text.Contains("enabled=true delegates"),"Missing or repeated move page "+suffix);
                }
                var b=v.Military.ActiveBattles.Single();
                b.Report.Units[0].ViewerTurn.IsTurnFinished=true;b.Report.Units[0].ViewerTurn.IsDeployedAndIdle=false;
                Assert(!Panel(v).Contains(":moves") && Panel(v).Contains("only battleId and action=end_round") &&
                    !Panel(v).Contains("with the listed battleUnitId"),"End round needs no actor.");
                b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="Deployment";
                b.CurrentRound=b.Report.RoundCount=-1;b.ViewerTurn.DeploymentReady=false;
                b.ViewerTurn.ViewerDeploymentTiles=[0,1];
                string placement=Panel(v);
                Assert(!placement.Contains(":moves") && placement.Contains("Deployment phase:") &&
                    placement.Contains("only battleId and action=end_deployment") &&
                    !placement.Contains(":approaches"),"Deployment offered combat cursors.");
            }
        });
        run("R291 battle discovery suppresses the move page when the actor or phase is unverified",()=>{
            for(int i=0;i<11;i++){
                var v=FirstRound();var b=v.Military.ActiveBattles.Single();
                switch(i){
                    case 0:b.EmpirePlayingIndex=2;break;
                    case 1:b.ViewerTurn.ForceAIControl=true;break;
                    case 2:b.Report.Units[0].CanMove=false;break;
                    case 3:b.Report.Units[0].ViewerTurn.IsDeployedAndIdle=false;break;
                    case 4:b.Report.RoundCount=1;break;
                    case 5:b.ViewerTurn.OwnContenderVerified=null;break;
                    case 6:v.Meta.BridgeVersion="0.6.17";break;
                    case 7:v.Meta.SeatObservationSequence=null;break;
                    case 8:b.Report.Units.Add(b.Report.Units[0]);break;
                    case 9:b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="Confirmation";break;
                    case 10:b.BattleState=b.ViewerTurn.BattleState=b.Report.SimulationBattleState="ContenderRoundAcknowledge";break;
                }
                Assert(!Panel(v).Contains(":moves") && !Panel(v,":roster").Contains(":moves") &&
                    !LiveBattleMoves.Actor(v,1,127,99,88),"Ineligible move hint "+i);
            }
        });
        run("R291 battle discovery separates battlefield sight from a confirmed move and an unposted refusal",()=>{
            var v=FirstRound();
            Assert(TacticalRules.LiveCell(v,v.Military.ActiveBattles[0],3) &&
                !v.Military.ActiveBattles[0].ViewerTurn.VisibleArenaTiles.Contains(3),"Expected battlefield-only sight.");
            var cmd=new GameActionCommandDto{ActionId="read",ActionType="battle_tactical",
                Parameters=TacticalRules.Bind(TacticalRules.Select(v,99,88,3,TacticalRules.Move)!,TacticalRules.Move)};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderResponse="BridgeRejected",
                Message="Battle selection unavailable. Refresh your military panel and verify the phase, acting side, battle unit and visible cell."};
            string Reject()=>SimulationOrderToolHandler.UnconfirmedBattleMove(cmd,ticket,v);
            string note=Reject();
            Assert(note.Contains("No native move was posted") && note.Contains("round 0") &&
                note.Contains("Battle-only sight at F332") && note.Contains("The cause is unconfirmed.") &&
                note.Contains("battle:99:unit:88:moves") && note.Contains("battle:99:unit:88:3:0") &&
                note.Contains("No automatic retry.") && !note.Contains("blocked") && !note.Contains("enemy"),note);
            foreach(bool offered in new[]{false,true}){
                var row=Show(v,"unit:88:moves",q=>q.To<0?Range(q,3,1):q.To==3 && !offered?null:Move(q));
                Assert(row.Succeeded && row.AuditedActions.Count==0 &&
                    row.Feedback.Contains(offered?"(3,0) move_unit":"(3,0) unconfirmed") &&
                    row.Feedback.Contains("(1,0) move_unit") && row.Feedback.Contains("No order sent."),row.Feedback);
            }
            var unit=v.Military.ActiveBattles[0].Report.Units[0];
            unit.CanMove=false;Assert(!Reject().Contains(":moves"),"Unavailable move page advertised.");unit.CanMove=true;
            ticket.ActionId="other";Assert(Reject()=="","Wrong action.");ticket.ActionId=cmd.ActionId;
            ticket.IsTimeout=true;Assert(Reject()=="","Timeout treated as an unposted move.");ticket.IsTimeout=false;
            ticket.PostOrderResponseValue=1;Assert(Reject()=="","Posted move treated as unposted.");ticket.PostOrderResponseValue=null;
            cmd.Parameters["round"]="1";Assert(Reject()=="","Changed round.");cmd.Parameters["round"]="0";
            v.Military.ActiveBattles[0].ViewerTurn.BattleSightOnly.Clear();
            Assert(Reject()=="","Lost battlefield sight.");
        });
        run("R291 battle discovery explains unknown markers without adding contacts or claiming retreat",()=>{
            var v=FirstRound(3);var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            b.AttackerEmpireIndex=0;b.DefenderEmpireIndex=3;t.OwnGroupRole=t.ViewerRole="Defender";
            b.Report.AttackerEmpireIndex=0;b.Report.DefenderEmpireIndex=3;
            b.Report.Units.RemoveAt(1);b.BattleUnits[1].EmpireIndex=-1;
            b.BattleUnits[1].DefinitionName="DO_NOT_ECHO";
            b.BattleUnits.Add(new(){EmpireIndex=-1,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true});
            t.CanRetreatNow=false;b.DefenderRetreatFailures="Invalid";b.AttackerRetreatFailures="PRIVATE";
            string text=Panel(v,":targets");
            Assert(text.Contains("No opposing unit is confirmed visible") && text.Contains("`unknown:` in VisibleUnits") &&
                text.Contains("Retreat is unavailable now.") && !text.Contains("PRIVATE") && !text.Contains("DO_NOT_ECHO") &&
                !text.Contains(":attacks:") && !text.Contains("Currently visible opposing unit cells"),text);
            foreach(int tile in new[]{1,2})
                Assert(TacticalRules.Select(v,99,88,tile,TacticalRules.Attack)==null &&
                    TacticalRules.Select(v,99,88,tile,TacticalRules.Move)==null,"Unassigned marker treated as a target or open cell.");
            t.CanRetreatNow=null;Assert(!Panel(v,":targets").Contains("Retreat is unavailable now."),"Missing permission treated as false.");
            t.CanRetreatNow=true;b.DefenderRetreatFailures="None";
            Assert(!Panel(v,":targets").Contains("Retreat is unavailable now."),"Current option lost.");
        });
        run("R291 battle discovery preserves manual selectors and catalog limits",()=>{
            var tool=TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition;
            var palette=new DynamicToolPaletteSnapshot{ActiveToolNames=["view_panel"],OpenAiTools=[tool]};
            EmpireTurnToolSession.OnlyManualBattleInput(palette);
            foreach(var (item,instant) in new[]{(tool,true),(palette.OpenAiTools[0],false)}){
                string help=System.Text.Json.JsonSerializer.SerializeToElement(item).GetProperty("function").GetProperty("parameters")
                    .GetProperty("properties").GetProperty("targetId").GetProperty("description").GetString()!;
                Assert(help.Contains("|:instant[:assault|:sortie]")==instant,"Manual preview filtering changed.");
                Assert(help.Length<1450 && help.Contains(":unit:<buId>[:moves|:around|:targets|:<x>:<y>") &&
                    help.Contains("your ContenderRound") && help.Contains("ContenderRoundAcknowledge"),"Battle selector discovery lost.");
            }
            Assert(V065Source("manuals/03_military_movement_and_combat_commander.md").Contains("Append `:moves` for checked moves"),
                "Manual omits movement checks.");
            Assert(System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs.Values.Select(s=>s.OpenAiDefinition).ToList()).Length<=52_000,
                "Tool schema budget exceeded.");
        });
        run("SR37 paged battle moves only confirm current same-seat open-cell move cursors",()=>{
            foreach(int seat in Enumerable.Range(0,4)){
                var v=MoveActor(seat);int reads=0;
                var menu=Show(v,"unit:88",q=>Range(q,1,2));
                Assert(menu.Succeeded && menu.Feedback.Contains("battle:99:unit:88:moves"),"hint "+menu.Feedback);
                var result=Show(v,"unit:88:moves",q=>{
                    reads++;
                    Assert(q.Viewer==seat && q.Unit==88 && q.BattleGuid==99 && q.From==0 && q.To is -1 or 1,"bad actor");
                    return q.To==-1?Range(q,1,2):Move(q);
                });
                Assert(reads==2 && result.Succeeded && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains("(1,0) move_unit | path (1,0)") && result.Feedback.Contains("F332") &&
                    !result.Feedback.Contains("(2,0)") && !result.Feedback.Contains("battle_command") &&
                    result.Feedback.Contains("Confirmed moves 1/1"),"actual "+result.Feedback);
            }
        });
        run("SR37 paged battle moves reject stale rosters and never request unknown targets",()=>{
            for(int i=0;i<19;i++){
                var v=MoveActor();var b=v.Military.ActiveBattles.Single();
                var actor=b.Report.Units[0];int reads=0;
                switch(i){
                    case 0:v.Meta.IsAlive=false;break;
                    case 1:v.Meta.WorldSeed=9;break;
                    case 2:v.Meta.SeatObservationSequence=null;break;
                    case 3:v.Meta.CapturedAtUtc=default;break;
                    case 4:v.UnavailableSections.Add("Military");break;
                    case 5:v.Meta.LoadId="";break;
                    case 6:v.Meta.WorldWidth=0;break;
                    case 7:actor.EmpireIndex=2;break;
                    case 8:actor.IsDead=true;break;
                    case 9:actor.ViewerTurn.IsTurnFinished=true;break;
                    case 10:actor.CanMove=false;break;
                    case 11:b.ViewerTurn.OwnContenderVerified=false;break;
                    case 12:b.Report.RoundCount++;break;
                    case 13:b.BattleState="Deployment";break;
                    case 14:b.Report.Units.Add(actor);break;
                    case 15:v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";break;
                    case 16:case 17:case 18:break;
                }
                var r=Show(v,"unit:88:moves",q=>{
                    reads++;Assert(q.To==-1,"queried an unsafe cell");
                    var reply=i switch{16=>Range(q,1,1),17=>Range(q,0),_=>Range(q,1)};
                    if(i==18)reply.SandboxFrame++;
                    return reply;
                });
                Assert(!r.Succeeded && r.AuditedActions.Count==0 && reads==(i<15?0:1),"bad scope "+i+" / "+reads);
            }
        });
        run("SR37 paged battle moves keep unconfirmed cells distinct from obstacles and attacks",()=>{
            for(int i=0;i<12;i++){
                var v=MoveActor();
                var answer=Show(v,"unit:88:moves",q=>{
                    if(q.To==-1)return Range(q,1);
                    var r=Move(q);
                    switch(i){
                        case 0:return null;
                        case 1:r.SandboxFrame--;break;
                        case 2:r.SandboxFrame++;break;
                        case 3:r.Action=TacticalRules.Attack;break;
                        case 4:r.Succeeded=false;break;
                        case 5:r.Path.Clear();break;
                        case 6:r.Path.Insert(0,3);break;
                        case 7:r.ActorRestriction="private";break;
                        case 8:q.To=2;break;
                        case 9:v.Meta.SandboxFrame++;break;
                        case 10:v.Military.ActiveBattles.Single().Report.Units[0].ViewerTurn.IsTurnFinished=true;break;
                        case 11:v.Meta.SeatObservationSequence++;break;
                    }
                    return r;
                });
                Assert(!answer.Succeeded && answer.AuditedActions.Count==0 && !answer.Feedback.Contains("private") &&
                    !answer.Feedback.Contains("move_unit") && !answer.Feedback.Contains("(3,0)"),"unsupported "+i+" "+answer.Feedback);
            }
        });
        run("SR37 paged battle moves bind each eight-cell batch and never refill a broken page",()=>{
            foreach(int mode in Enumerable.Range(0,7)){
                var v=MoveActor();
                v.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";
                var b=v.Military.ActiveBattles.Single();b.ViewerTurn.VisibleArenaTiles.Add(3);
                for(int i=4;i<=11;i++){
                    v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i,Row=0,TerrainType="Plain",VisibilityState="LiveVisible"});
                    b.ViewerTurn.VisibleArenaTiles.Add(i);
                }
                v.Map.VisibleTileCount=12;v.Map.ExploredTileCount=12;
                int scans=0,calls=0;
                var row=LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:moves",mode switch{0=>"1",1=>"2",2=>"3",3=>"bad",_=>"1"},
                    (q,_)=>{
                        scans++;Assert(q.To==-1,"single-cell fallback");
                        return Task.FromResult<BattleCellResult?>(Range(q,1,3,4,5,6,7,8,9,10,11));
                    },default,null,(batch,_)=>{
                        calls++;
                        Assert(batch.Select(q=>q.To).SequenceEqual(mode==1?new[]{10,11}:new[]{1,3,4,5,6,7,8,9}),"wrong slice");
                        var list=batch.Select(q=>(BattleCellResult?)Move(q)).ToArray();
                        if(mode==4)Array.Reverse(list);
                        if(mode==5)list=list.Skip(1).ToArray();
                        if(mode==6)list[2]=null;
                        return Task.FromResult<BattleCellResult?[]?>(list);
                    }).GetAwaiter().GetResult();
                Assert(row.AuditedActions.Count==0 && scans==(mode==3?0:1) && calls==(mode is 2 or 3?0:1) &&
                    row.Succeeded==(mode is 0 or 1 or 6),"batch "+mode+" "+row.Feedback);
                if(mode==6)Assert(row.Feedback.Contains("(4,0) unconfirmed") && row.Feedback.Contains("Confirmed moves 7/8"),row.Feedback);
            }
        });
        run("SR37 battle action history cannot supply missing current-round movement flags",()=>{
            foreach(int seat in Enumerable.Range(0,4)){
                var v=TacticalView(seat);var b=v.Military.ActiveBattles.Single();
                var u=b.Report.Units[0];var own=b.BattleUnits[0];own.OwnBattleUnitGuid=88;
                own.OwnActionDoneInBattleFlags="HasMoved|HasEndedRound";
                string Card()=>HumankindArena.CliHost.EnginePanelInspector.TryRenderOwnBattleUnitInspection(v,88)??"";
                u.ViewerTurn.OwnRoundActions=new(){EnumType="BattleUnitAction",Names=[],MaskHex="0x0"};
                string start=Card();
                Assert(start.Contains("Battle history (cumulative)=HasMoved|HasEndedRound") &&
                    start.Contains("HasMoved=`False`, HasAttacked=`False`, CanMove=`True`") &&
                    !start.Contains("PriorRoundActionFlags="),"round starts "+start);
                u.CanMove=false;u.ViewerTurn.IsTurnFinished=true;
                u.ViewerTurn.OwnRoundActions=new(){EnumType="BattleUnitAction",Names=["HasMoved","HasEndedRound"],MaskHex="0x10001"};
                Assert(Card().Contains("HasMoved=`True`, HasAttacked=`False`, CanMove=`False`"),"moved");
                u.ViewerTurn.OwnRoundActions=null;
                Assert(Card().Contains("HasMoved=`Unknown`, HasAttacked=`Unknown`, CanMove=`False`"),"no mask");
                var overview=HumankindArena.CliHost.EnginePanelInspector.InspectPanel(v,"military",null);
                Assert(overview.Contains("OwnBattleActionFlags=[bu=88:HasMoved|HasEndedRound] (cumulative across battle rounds."),overview);
            }
        });
        run("SR37 battle action masks distinguish real zero from missing, ambiguous and malformed inputs",()=>{
            var v=TacticalView();var b=v.Military.ActiveBattles.Single();
            var u=b.Report.Units[0];var own=b.BattleUnits[0];own.OwnBattleUnitGuid=88;
            own.OwnActionDoneInBattleFlags="HasMoved";
            string? Card()=>HumankindArena.CliHost.EnginePanelInspector.TryRenderOwnBattleUnitInspection(v,88);
            foreach(var flags in new EngineFlags[]{
                new(){Names=null,MaskHex="0x0"},new(){Names=[],MaskHex="0x1"},new(){Names=["HasMoved"],MaskHex="0x0"},
                new(){Names=["HasMoved","HasMoved"],MaskHex="0x1"},new(){Names=["HasMoved"],MaskHex="0x1",EnumType="Other"},
                new(){Names=["unknownFlag"],MaskHex="0x40"},new(){Names=[],MaskHex=null},
                new(){Names=["HasMoved"],MaskHex=null,EnumType="BattleUnitAction"}}){
                u.ViewerTurn.OwnRoundActions=flags;
                string text=Card()??"";
                Assert(text.Contains("HasMoved=`Unknown`, HasAttacked=`Unknown`") &&
                    text.Contains("OwnRoundActions=unknown") && !text.Contains("unknownFlag"),"unknown "+text);
            }
            b.Report.Units.Add(u);Assert(Card()==null,"ambiguous own report");
            b.Report.Units.RemoveAt(b.Report.Units.Count-1);b.BattleUnits.Add(own);
            Assert(Card()==null,"ambiguous own history");
        });
        run("Cursor11 actor and target lists preserve the returned pair in one read per selection",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            foreach(string key in new[]{"attacks:2:0","unit:88:targets"})
            {
                var v=TacticalView(seat);
                int reads=0;
                var row=Show(v,key,q=>{
                    Assert(q.Viewer==seat && q.To==2 && q.Unit==88 && q.PenultimateTileIndex==null,
                        "Menu changed the selected actor or inserted a route.");
                    reads++;return Pair(q);
                });
                var text=row.Feedback;
                Assert(reads==1 && row.Succeeded && row.AuditedActions.Count==0 &&
                    text.Contains("move_attack") && text.Contains("path (0,0) → (1,0) → (2,0)") &&
                    text.Contains("engine damage 0–1.25") && text.Contains("retaliation 0–2") &&
                    text.Contains("strength own 23.5 / visible 0") && text.Contains("engine approach (1,0)") &&
                    !text.Contains("penultimateTileIndex=") && !text.Contains("own detail") && !text.Contains("battle_command"),text);
            }
        });
        run("Cursor11 explicitly selected melee entries retain the original approach and no private source",()=>
        {
            var v=TacticalView();
            v.Map.ExploredHexTiles[2].Neighbors.Add(new(){TileIndex=1,Column=1,Row=0});
            int reads=0;
            var row=Show(v,"unit:88:2:0:approaches",q=>{reads++;return Pair(q);});
            Assert(reads==1 && row.AuditedActions.Count==0 && row.Succeeded && row.Feedback.Contains("penultimateTileIndex=1") &&
                row.Feedback.Contains("retaliation 0–2") && row.Feedback.Contains("strength own 23.5 / visible 0") &&
                row.Feedback.Contains("path (0,0) → (1,0) → (2,0)"),row.Feedback);
            var wrong=Show(v,"unit:88:2:0:approaches",q=>{
                var a=Pair(q);a.Forecast.ContactCombatStrengthBreakdown[0].OwnLabel="private";return a;});
            Assert(!wrong.Succeeded && !wrong.Feedback.Contains("private") && !wrong.Feedback.Contains("23.5"),
                "Unverified row supplied a statistic.");
        });
        run("Cursor11 distinguish missing exchanges, missing retaliation and real zero without stale reuse",()=>
        {
            var v=TacticalView();
            const string query="unit:88:targets";
            int calls=0;
            ToolProcessOutcome Get(int sample)=>Show(v,query,q=>{
                ++calls;var a=Pair(q,false);
                if(sample==0)a.Forecast=null;
                else if(sample==1)a.Forecast.ResponseMin=a.Forecast.ResponseMax=null;
                else if(sample==2)a.Forecast.ResponseMin=a.Forecast.ResponseMax=0;
                if(sample==3)a.SandboxFrame=331;
                return a;
            });
            var none=Get(0);
            Assert(none.Succeeded && none.Feedback.Contains("no pair estimate") && !none.Feedback.Contains("engine damage"),none.Feedback);
            Assert(Get(1).Feedback.Contains("retaliation unknown") && Get(2).Feedback.Contains("retaliation 0–0"),
                "Missing retaliation became zero or a zero disappeared.");
            Assert(!Get(3).Succeeded && calls==4,"Reused another query's answer.");
            v.Military.ActiveBattles[0].ViewerTurn.VisibleArenaTiles.Remove(2);
            Assert(!Get(4).Feedback.Contains("retaliation") && calls==4,"Read a hidden cell after a phase change.");
        });
        run("Cursor11 precise tiny readings stay nonzero and locale independent in list and detail",()=>
        {
            var v=TacticalView();
            var old=CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture=CultureInfo.InvariantCulture.Clone() as CultureInfo ?? old;
                CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator=",";
                BattleCellResult Reply(BattleCellRequest q)
                {
                    var a=Pair(q,false);a.Forecast.DamageMin=0.0001f;return a;
                }
                var list=Show(v,"unit:88:targets",Reply);
                var detail=Show(v,"unit:88:2:0",Reply);
                Assert(list.Feedback.Contains("0.0001–1.25") && detail.Feedback.Contains("0.0001–1.25") &&
                    list.AuditedActions.Count==0 && detail.AuditedActions.Count==0,"Rounded a raw estimate to zero.");
            }
            finally{CultureInfo.CurrentCulture=old;}
        });
        run("Cursor11 wall strength is distinct and no unit retaliation is invented",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.Report.Units[0].ViewerTurn.IsBreachUnit=true;
            v.Map.ExploredHexTiles[1].DistrictName="visible";
            v.Map.ExploredHexTiles[1].TerritoryIndex=12;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=12,OwnerEmpireIndex=2});
            b.ViewerTurn.VisibleFortifications.Add(new(){EmpireIndex=2,TileIndex=1,HealthRatio=.5f});
            var row=Show(v,"attacks:1:0",q=>new(){Selection=q,Succeeded=true,Action=TacticalRules.Breach,
                SandboxFrame=333,Forecast=new(){OwnBattleUnit=q.Unit,ContactTile=q.To,AttackerTileIndex=q.From,
                    TargetIsFortification=true,OwnStrength=22,ContactStrength=18,DamageMin=0,DamageMax=4}});
            Assert(row.Succeeded && row.Feedback.Contains("strength own 22 / wall 18") &&
                !row.Feedback.Contains("retaliation") && row.AuditedActions.Count==0,row.Feedback);
        });
        run("Cursor11 around reuses only the verified self overlay and never discloses a hidden step",()=>
        {
            var v=TacticalView(1);v.Meta.IsAlive=true;
            v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=true;
            int calls=0;
            ToolProcessOutcome Read(int pos)=>LiveBattleCellPanel.ReadAsync(v,1,127,"battle:99:unit:88:around",null,
                (_,_)=>throw new Exception("Unrequested second cursor."),default,(q,_)=>{
                    calls++;
                    return Task.FromResult<BattleTargetHighlights?>(new(){OriginTileIndex=q.From,CursorFailureFlags="CannotTargetYourself",
                        Tiles=[2],Cursor=new(){Selection=q,SandboxFrame=333,Succeeded=true,Reachable=[pos]}});
                }).GetAwaiter().GetResult();
            var ok=Read(1);
            Assert(ok.Succeeded && calls==1 && ok.AuditedActions.Count==0 &&
                ok.Feedback.Contains("Visible highlighted targets (2,0)") && ok.Feedback.Contains("Visible reachable cells (1,0)") &&
                !ok.Feedback.Contains("battle_command"),ok.Feedback);
            var bad=Read(3);
            Assert(!bad.Succeeded && calls==2 && !bad.Feedback.Contains("(3,0)"),"Exposed stale reachability.");
        });
        run("Cursor11 a lost forecast identity invalidates the offered action on the bridge",()=>
        {
            string route=V065Source("src/HumankindLLMBridge/Orders/TacticalOrders.cs");
            string forecast=V065Source("src/HumankindLLMBridge/Orders/BattleForecast.cs");
            Assert(route.Contains("&& !TryReadForecast(v,input,result,target)"),"Route ignored an invalidated preview.");
            Assert(forecast.Contains("!BattleObservation.Matches(observed,q,target)"),"No private identity check.");
            Assert(forecast.Contains("return BattleObservation.Rejected(\"forecast.changed\")"),"Stale forecast survived.");
            Assert(forecast.Contains("TacticalGuard.SafeAnswer(latest,q,result)"),"Visible path not rechecked.");
            string around=V065Source("src/HumankindLLMBridge/Orders/BattleTargetHighlights.cs");
            Assert(route.Contains("preview:true") && around.Contains("preview:true") &&
                route.Contains("!SamePreviewState(view,fresh,q)") && around.Contains("!SamePreviewState(view,fresh,q)") &&
                forecast.Contains("!SamePreviewState(view,latest,q)") && forecast.Contains("a.AttackCount!=b.AttackCount"),
                "A second action by the same visible unit must invalidate the old cursor.");
            Assert(!forecast.Contains("PostAndWaitOrder("),"Inspection became an order.");
        });
    }
}
