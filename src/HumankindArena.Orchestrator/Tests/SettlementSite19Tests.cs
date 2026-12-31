using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using System.Globalization;
using System.Text.Json;
using SiteOrders=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlementSite19Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Site(int seat=0)
        {
            var v=FieldView(seat);
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=2;
            var army=FieldIdentity.Army(v,33);
            army.Column=army.Row=army.TileIndex=0;army.TerritoryIndex=37;
            army.Units[0].MovementRatio=0;
            v.Map.ExploredHexTiles[0].ResourceDepositName="Resource01";
            v.Map.ExploredHexTiles[0].TerritoryIndex=37;
            v.Economy.Resources=[new(){Name="Strategic01",MapResourceName="Resource01",HasAppeared=true,IsDiscovered=true}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=37,SettleInfluenceCost=100,OwnerEmpireIndex=-1}];
            return v;
        }
        static List<EngineFlags> Flags(string? flag=null)=>[
            new(){EnumType="ArmyActionFailureFlags_Part1",MaskHex=flag==null?"0x0":"0x100000000000000",
                Names=flag==null?[]:[flag]},
            new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex="0x0",Names=[]}];
        static GameActionCommandDto? Select(EmpireCompleteHumanView v,int x,string mode,bool city)
        {
            var args=new Dictionary<string,string>{{"armyId","33"},{"x",x.ToString()},{"y","0"},
                {"convertIntoCity",city?"true":"false"},{"mode",mode}};
            if (mode=="move")args["maxTurns"]="1";
            return SimulationOrderToolHandler.TranslateToBridgeCommand("target", "found_outpost",args,v).Cmd;
        }
        RememberedApproachTests(Run, Site, Select);
        NextSiteTests(Run, Site, Select);
        Run("Site19 P08 direct and moving settlement preserve actor, target, mode and city selection",()=>
        {
            foreach(bool city in new[]{false,true})
            {
                var v=Site(city?3:0);
                var here=Select(v,0,"direct",city);
                var there=Select(v,1,"move",city);
                Assert(here?.ActionType=="found_outpost" && here.Parameters["tileIndex"]=="0" &&
                    there?.ActionType=="goto_and_settle" && there.Parameters["tileIndex"]=="1" &&
                    there.Parameters["maxTurns"]=="1" && here.Parameters["armyGuid"]=="33" &&
                    here.Parameters["convertIntoCity"]==(city?"true":"false") &&
                    SimulationOrderToolHandler.ValidateAgainstLiveState(here,v)==null &&
                    SimulationOrderToolHandler.ValidateAgainstLiveState(there,v)==null,
                    "A visible deposit, zero movement or a camp quote was substituted for a native validator.");
                Assert(Select(v,1,"direct",city)==null && Select(v,0,"automatic",city)==null,
                    "An invalid direct order turned into a move.");
                v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(there!,v)?.Contains("SettlementSiteUnavailable")==true,
                    "A stale target was usable for blind probing.");
                v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(here!,v)!=null &&
                    !SettlementSiteScope.Deposit(v,0),"A fogged target exposed a deposit.");
                Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("found_outpost",v).IsAvailable,
                    "Camp costs disabled the city's independent action.");
            }
        });
        Run("T44 remembered sites require the explicit whole-army cursor with an exact fresh origin and roster",()=>{
            for(int s=0;s<4;s++)
            foreach(var city in new[]{false,true})
            {
                var v=Site(s);v.Meta.BridgeVersion="0.6.20";
                var a=FieldIdentity.Army(v,33)!;
                a.OwnCondition=new(){OwnRosterVerified=true};
                var x=v.Map.ExploredHexTiles[1];
                x.VisibilityState="ExploredFogged";
                var c=Select(v,1,"move",city);
                Assert(c!=null && c.ActionType=="goto_and_settle" && c.Parameters["siteSight"]==x.VisibilityState &&
                    c.Parameters["convertIntoCity"]==(city?"true":"false") && SettlementCursorBinding.Bound(v,c.Parameters) &&
                    SimulationOrderToolHandler.ValidateAgainstLiveState(c,v)==null,"No native cursor selection for E"+s);
                bool Valid()=>SimulationOrderToolHandler.ValidateAgainstLiveState(c!,v)==null;
                var p=c!.Parameters;
                foreach(string name in new[]{"forcedPenultimateTile","acceptFriendlyAtDestination","acceptHostileAtDestination",
                    "oneStepBeforeDestinationMustBeStoppable","lastTransitionShouldNotEmbarkOrDisembark","acceptDirectTransition"})
                {
                    string val=name=="forcedPenultimateTile"?"0":"false";
                    p[name]=val;Assert(!Valid(),"An endpoint option reached an unseen site.");p.Remove(name);
                    var m=SimulationOrderToolHandler.TranslateToBridgeCommand("intent","found_outpost",
                        new(){{"armyId","33"},{"x","1"},{"y","0"},{"convertIntoCity","false"},{"mode","move"},{"maxTurns","1"},{name,val}},v);
                    Assert(m.Cmd==null && m.Error?.Contains("omit all other route options, even false flags")==true,
                        "The input layer ignored or misdescribed "+name);
                }
                a.OwnCondition.OwnRosterVerified=null;Assert(!Valid(),"Unverified roster.");a.OwnCondition.OwnRosterVerified=true;
                a.Units[0].UnitGuid=555;Assert(!Valid(),"Stale roster.");a.Units[0].UnitGuid=31;
                v.Meta.SandboxFrame--;Assert(!Valid(),"Request from a future frame.");v.Meta.SandboxFrame++;
                x.VisibilityState="LiveVisible";Assert(!Valid(),"Implicit upgrade to visible details.");
                x.VisibilityState="Unknown";Assert(!Valid(),"Unexplored site.");
                x.VisibilityState="ExploredFogged";x.Column=0;Assert(!Valid(),"Coordinate mismatch.");x.Column=1;
                v.Map.ExploredHexTiles.Add(x);Assert(!Valid(),"Duplicate target.");v.Map.ExploredHexTiles.RemoveAt(v.Map.ExploredHexTiles.Count-1);
                Assert(Valid(),"The original source must still work.");
                p["siteSight"]="other";Assert(!Valid(),"Invalid visibility binding.");
                p["siteSight"]="ExploredFogged";p["observedRoster"]="31,31";Assert(!Valid(),"Ambiguous source.");
            }
            Assert(TurnToolCatalog.AllSpecs["found_outpost"].Cardinality==ToolCardinalityKind.RepeatableEditable,
                "T46 one army cannot select a subsequent site after a completed operation.");
        });
        Run("A remembered site discloses no placement flags, economy quote or route oracle, even on a stale reply",()=>{
            var v=Site();v.Meta.BridgeVersion="0.6.20";
            FieldIdentity.Army(v,33)!.OwnCondition=new(){OwnRosterVerified=true};
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            var cmd=Select(v,1,"move",false)!;
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderGoToAndSettle",
                ValidationStatus="Rechecked",ValidationFrame=v.Meta.SandboxFrame,PathResultStatus="Success",
                PostOrderResponse="Invalid",OrderResponse="Invalid",Message="private data",ValidationReadings=[
                    new(){Source="ArmyActionHelper.FillCreateCampFailures",Masks=Flags("TileIsOccupied")}]};
            string safe=SimulationOrderToolHandler.SiteRejection(cmd,ticket,v)!;
            Assert(!safe.Contains("private") && !safe.Contains("TileIsOccupied") && !safe.Contains("Success") &&
                !safe.Contains("Invalid") && SimulationOrderToolHandler.SiteFailure(cmd,ticket,v)=="","Hidden diagnostic.");
            ticket.PathResultStatus="Fail";ticket.ValidationReadings.Clear();ticket.OrderResponse="SettlementCursorUnconfirmed";
            Assert(SimulationOrderToolHandler.SiteRejection(cmd,ticket,v)==safe,"Different fog failure.");
        });
        Run("SR37 claimed army territory does not exclude another site on the frontier",()=>{
            var v=Site();v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            v.Meta.SeatObservationSequence=73;v.Meta.GameId="game";v.Meta.LoadId="load";
            v.Map.HexTilesIncluded=true;v.Map.ExploredTerritories[0].Claimed=true;
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=0;
            var army=FieldIdentity.Army(v,33)!;army.OwnCondition=new(){OwnRosterVerified=true};
            const string flag="NoValidAdjacentTerritoryToClaim";
            var q=FormationRoster.Select(v,false,33)!;
            var flags=Flags();flags[1].MaskHex="0x20";flags[1].Names=[flag];
            var button=new FormationButton{Name="CreateCamp",Ready=false,OwnRestrictions=[flag],FailureFlags=flags};
            var menu=new FormationMenu{Selection=q,Frame=q.FromFrame,Buttons=[button]};
            var outcome=LiveFormationPanel.ReadAsync(v,0,2,"actions:army:33",null,(_,_)=>Task.FromResult<FormationMenu?>(menu),
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(outcome.Succeeded && outcome.Feedback.Contains(flag+" | Check from claimed Terr#37 at (0,0)") &&
                outcome.Feedback.Contains("No other site was tested.") && outcome.Feedback.Contains("mode=move with maxTurns only to order") &&
                !outcome.Feedback.Contains("separate check with mode=move") &&
                !outcome.Feedback.Contains("EntryCoord="),"Scope missing: "+outcome.Feedback);
            string Tip()=>LiveFormationPanel.CampButtonScope(v,army,button,menu.Frame);
            menu.Frame++;Assert(Tip()=="","Stale menu");menu.Frame--;
            button.Name="FoundCity";Assert(Tip()=="","Wrong button");button.Name="CreateCamp";
            button.Ready=true;Assert(Tip()=="","Open button");button.Ready=false;
            flags[1].MaskHex="0x21";Assert(Tip()=="","Combined flags");flags[1].MaskHex="0x20";
            v.Map.ExploredTerritories[0].Claimed=false;Assert(Tip()=="","Unclaimed case");v.Map.ExploredTerritories[0].Claimed=true;
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";Assert(Tip()=="","Not visible");
        });
        Run("R294 founding identifies a real remote order and keeps the ordinary visible route options",()=>{
            var spec=TurnToolCatalog.AllSpecs["found_outpost"];
            string schema=JsonSerializer.Serialize(spec.OpenAiDefinition);
            Assert(schema.Contains("checks only the army") && schema.Contains("real move-and-found order") &&
                schema.Contains("Under fog omit all other route options") && schema.Contains("A route alone does not confirm founding.") &&
                spec.RequiredParameters.SequenceEqual(new[]{"armyId","mode","convertIntoCity","x","y"}) &&
                spec.ParameterNames.Count==12,"Lost a selector or confused a site order with a quote.");
            var v=Site();v.Meta.BridgeVersion="0.6.20";
            var args=new Dictionary<string,string>{{"armyId","33"},{"x","1"},{"y","0"},{"mode","move"},
                {"maxTurns","2"},{"convertIntoCity","false"},{"acceptDirectTransition","false"}};
            var visible=SiteOrders.TranslateToBridgeCommand("test","found_outpost",args,v).Cmd;
            Assert(visible?.Parameters["acceptDirectTransition"]=="false" && !visible.Parameters.ContainsKey("siteSight") &&
                SiteOrders.ValidateAgainstLiveState(visible,v)==null,"A visible route lost its explicit option.");
        });

        static (LlmToolCall Call,EmpireCompleteHumanView Input,ToolProcessOutcome Outcome) Cursor(
            int tile=1,bool city=false,ulong army=33,int maxTurns=1)
        {
            var v=Site();var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.EmpireGuid=7;m.SeatObservationSequence=5;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            var own=FieldIdentity.Army(v,33)!;
            own.ArmyGuid=army;own.UnitsTotalCount=own.Units.Count;own.OwnCondition=new(){OwnRosterVerified=true};
            int x=tile%m.WorldWidth,y=tile/m.WorldWidth;
            if(tile!=1)v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=x,Row=y,VisibilityState="ExploredFogged"});
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            v.Map.ExploredTileCount=v.Map.ExploredHexTiles.Count;v.Map.VisibleTileCount=2;
            var call=new LlmToolCall{Id="cursor",Name="found_outpost",ArgumentsJson=JsonSerializer.Serialize(new{
                armyId=army.ToString(CultureInfo.InvariantCulture),x,y,mode="move",maxTurns,convertIntoCity=city})};
            var args=TurnToolCatalog.ParseArgumentsToStringMap(call.Name,call.ArgumentsJson);
            var cmd=SiteOrders.TranslateToBridgeCommand(call.Id,call.Name,args,v).Cmd!;
            const string code="SettlementCursorUnconfirmed";
            var reply=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderResponse=code,
                Message=code+". No order sent. Refresh the relevant player panel before deciding."};
            var key=ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[call.Name],args);
            string raw=$"ERROR [{code}] "+SiteOrders.SiteRejection(cmd,reply,v);
            return (call,v,new ToolProcessOutcome(false,raw,[(cmd,reply)],v,code,key));
        }
        Run("R294 a bound fog refusal keeps the selected tile in both summaries and the original signed text",()=>{
            var ctx=new ToolSessionContext(2,0,null!,null!,null!,null!);
            foreach(var (tile,city,id,limit) in new[]{(1,false,33UL,1),(17,true,33UL,4),(17,false,ulong.MaxValue,int.MaxValue)}){
                var (call,v,o)=Cursor(tile,city,id,limit);
                var proof=ToolDeliveryProof.Capture(o.Feedback,0,2,v,o.UpdatedView,call.Name,call.ArgumentsJson,action:call.Id)!;
                string brief=SiteOrders.SiteRejectionBrief(call,v,o,0,2);
                string site=$"tileIndex={tile} ({tile%12},{tile/12}) maxTurns={limit}. No order sent.";
                Assert(brief.StartsWith(site,StringComparison.Ordinal) && brief.Length<=220 &&
                    (id==33?brief.Contains("Check military orders.") && brief.Contains("map_hex"):brief.EndsWith("Recheck sight.")),
                    "An input coordinate, turn limit or the no-post status was lost.");
                ctx.RecordToolOutcomeForRejectionFeedback(call.Name,o.TargetKey,false,o.ErrorCode,brief);
                string visible=ctx.CollectTopUnrecoverableRejections().Last();
                Assert(visible.Length<=180 && visible.EndsWith(brief,StringComparison.Ordinal) && visible.Contains(site),
                    "A previous target was retained or clipped.");
                Assert(proof.HasFullBody(o.Feedback) && !proof.HasFullBody(brief) &&
                    OrderAudit.Kind(o.AuditedActions.Single().Res)==OrderAudit.Rejected &&
                    OrderAudit.VerifiedActions(o.AuditedActions.Select(a=>a.Res))==0,"Changed the receipt or outcome.");
                v.Map.ExploredHexTiles.Single(h=>h.TileIndex==tile).DistrictName="Hidden";
                Assert(SiteOrders.SiteRejectionBrief(call,v,o,0,2)==brief,"A hidden district affected the notice.");
                if(tile!=1)continue;
                var later=Cursor(17).Input;
                later.Meta.SandboxFrame++;later.Meta.SeatObservationSequence++;later.Meta.CapturedAtUtc=later.Meta.CapturedAtUtc.AddSeconds(1);
                later.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
                var refreshed=o with{UpdatedView=later};
                Assert(SiteOrders.SiteRejectionBrief(call,v,refreshed,0,2)==brief,"A later map replaced the bound input.");
                later.Meta.LoadId="other";
                Assert(SiteOrders.SiteRejectionBrief(call,v,refreshed,0,2)==o.Feedback,"Cross-load reminder.");
                const string full="ERROR [SettlementCursorUnconfirmed] The move-and-found order was not confirmed. "+
                    "No route or site details are available under fog. Check the selected army's current orders before choosing a new action. "+
                    "Input F332, army 33 at (0,0), selected site (1,0), maxTurns=1. No alternative order was issued. "+
                    "A separate move alone cannot establish an outpost.";
                var next=Batch2BaseView(0);next.Meta.Turn=3;next.Meta.BridgeVersion="0.6.20";
                string prompt=TurnPromptAssembler.Assemble(next,new ManualRepository(),
                    previousTurnRejections:ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
                Assert(o.Feedback==full && prompt.Split(visible,StringSplitOptions.None).Length==2,"Receipt drift or missing reminder.");
            }
        });
        Run("R294 unrelated, alerted, unbound or potentially submitted settlement results keep the original summary",()=>{
            foreach(string mode in new[]{"seat","turn","tool","call","command","ticket","pair","scope","pre","post","body",
                "option","duplicate","x","army","city","limit","flag","roster","count","frame","sight","no-map","version",
                "other","message","timeout","pending","posted","value","type","flags","path","success"}){
                var (call,v,o)=Cursor();
                var (cmd,r)=o.AuditedActions.Single();
                switch(mode){
                    case "tool":call.Name="move_army";break;
                    case "call":call.Id="different";break;
                    case "command":cmd.ActionId="other";break;
                    case "ticket":r.ActionId="other";break;
                    case "pair":o.AuditedActions.Add((cmd,r));break;
                    case "scope":o=o with{TargetKey="found_outpost:44"};break;
                    case "pre":o=o.PrependReadAlert("Prior alert");break;
                    case "post":o=o.AppendTurnAlert("Later alert");break;
                    case "body":o=o with{Feedback=o.Feedback+" extra"};break;
                    case "option":call.ArgumentsJson=call.ArgumentsJson[..^1]+",\"acceptDirectTransition\":false}";break;
                    case "duplicate":call.ArgumentsJson=call.ArgumentsJson[..^1]+",\"x\":1}";break;
                    case "x":call.ArgumentsJson=call.ArgumentsJson.Replace("\"x\":1","\"x\":2");break;
                    case "army":call.ArgumentsJson=call.ArgumentsJson.Replace("\"33\"","\"34\"");break;
                    case "city":call.ArgumentsJson=call.ArgumentsJson.Replace("false","true");break;
                    case "limit":call.ArgumentsJson=call.ArgumentsJson.Replace("\"maxTurns\":1","\"maxTurns\":2");break;
                    case "flag":cmd.Parameters["siteSight"]="LiveVisible";break;
                    case "roster":cmd.Parameters["observedRoster"]="31";break;
                    case "count":FieldIdentity.Army(v,33)!.UnitsTotalCount++;break;
                    case "frame":v.Meta.SandboxFrame++;break;
                    case "sight":v.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";break;
                    case "no-map":v.Map.HexTilesIncluded=false;break;
                    case "version":v.Meta.BridgeVersion="0.6.19";break;
                    case "other":r.OrderResponse="Invalid";break;
                    case "message":r.Message="No order sent.";break;
                    case "timeout":r.IsTimeout=true;break;
                    case "pending":r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                    case "posted":r.PostOrderResponse="Invalid";break;
                    case "value":r.PostOrderResponseValue=0;break;
                    case "type":r.OrderType="OrderGoToAndSettle";break;
                    case "flags":r.ValidationStatus="Rechecked";break;
                    case "path":r.PathResultStatus="Fail";break;
                    case "success":r.Succeeded=true;break;
                }
                Assert(SiteOrders.SiteRejectionBrief(call,v,o,mode=="seat"?1:0,mode=="turn"?3:2)==o.Feedback,mode);
            }
        });
        Run("Camp selection distinguishes a withheld check from an empty failure list and a separate city reading",()=>
        {
            var v=Site();
            var q=FormationRoster.Select(v,false,33);
            var site=new CurrentSettlementSiteDto{Frame=q.FromFrame,Tile=q.Tile,FoundCity=Flags()};
            var menu=new FormationMenu{Selection=q,Frame=q.FromFrame,CurrentSettlementSite=site,Buttons=[
                new(){Name="CreateCamp",Ready=true,FailureFlags=Flags(),InfluenceExact=10}]};
            string Read()=>LiveFormationPanel.ReadAsync(v,0,2,"actions:army:33",null,
                (_,_)=>Task.FromResult<FormationMenu?>(menu),CancellationToken.None).GetAwaiter().GetResult().Feedback;
            var text=Read();
            Assert(text.Contains("CreateCamp (convertIntoCity=false): unavailable") &&
                text.Contains("Camp eligibility here is unknown") && text.Contains("FoundCity (convertIntoCity=true): None") &&
                text.Contains("general check passed") && !text.Contains("Camp site quote Influence=") &&
                !text.Contains("NoPOIAllowed") && !text.Contains("TileIsOccupied"),"Unknown camp placement was upgraded or explained.");
            site.CreateCamp=Flags();
            text=Read();
            Assert(text.Contains("CreateCamp (convertIntoCity=false): None") && !text.Contains("eligibility here is unknown") &&
                text.Contains("Camp site quote unavailable."),"Missing price was mistaken for missing flags.");
            site.CreateCamp=Flags("NotEnoughInfluence");
            Assert(!Read().Contains("eligibility here is unknown"),"A disclosed reason was obscured.");
            menu.CurrentSettlementSite=null;
            Assert(Read().Contains("No current camp site reading."),"Button alone implied site approval.");
            menu.Buttons.Clear();
            Assert(!Read().Contains("No current camp site reading."),"Missing army button was invented.");
        });
        Run("Camp rejection refers to the exact visible input and never invents a site reason",()=>
        {
            var v=Site();
            foreach(var mode in new[]{"direct","move"})
            {
                int x=mode=="direct"?0:1;
                var cmd=Select(v,x,mode,false)!;
                var ticket=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,
                    OrderType=mode=="direct"?"OrderArmySettle":"OrderGoToAndSettle",OrderResponse="Invalid",
                    PostOrderResponse="Invalid",ValidationStatus="Unavailable",Message="TileIsOccupied NoPOIAllowed"};
                string Read()=>SimulationOrderToolHandler.SiteRejection(cmd,ticket,v)!;
                var text=Read();
                Assert(text.Contains($"Input F{v.Meta.SandboxFrame} selected ({x},0) for army 33") &&
                    text.Contains("actions:army:33") && !text.Contains("TileIsOccupied") && !text.Contains("NoPOIAllowed"),
                    "The target or the failure boundary was lost.");
                ticket.IsTimeout=true;Assert(!Read().Contains("selected ("),"A timeout became a known rejection.");
                ticket.IsTimeout=false;ticket.ActionId="other";
                Assert(!Read().Contains("selected ("),"Another command supplied a target.");
                ticket.ActionId=cmd.ActionId;ticket.PostOrderResponse=null;
                Assert(!Read().Contains("selected ("),"A local refusal was presented as a posted order.");
                ticket.PostOrderResponse="Invalid";cmd.Parameters["convertIntoCity"]="true";
                Assert(!Read().Contains("selected ("),"A city order inherited a camp decision.");
                cmd.Parameters["convertIntoCity"]="false";
                var hex=v.Map.ExploredHexTiles.Single(t=>t.TileIndex==x);
                hex.VisibilityState="ExploredFogged";
                Assert(!Read().Contains("selected ("),"A hidden target was reconstructed.");
                hex.VisibilityState="LiveVisible";
            }
        });
        Run("Site19 two native masks stay scoped to the selected army on its own current tile",()=>
        {
            var v=Site();
            var q=FormationRoster.Select(v,false,33);
            var site=new CurrentSettlementSiteDto{Frame=q.FromFrame,Tile=q.Tile,CreateCamp=Flags("NoPOIAllowed"),FoundCity=Flags()};
            var menu=new FormationMenu{Selection=q,Frame=q.FromFrame,CurrentSettlementSite=site};
            string Panel()=>LiveFormationPanel.ReadAsync(v,0,2,"actions:army:33",null,
                (_,_)=>Task.FromResult<FormationMenu?>(menu),CancellationToken.None).GetAwaiter().GetResult().Feedback;
            string panel=Panel();
            Assert(menu.Safe(q) && menu.InView(v) && panel.Contains("CreateCamp (convertIntoCity=false): NoPOIAllowed") &&
                panel.Contains("FoundCity (convertIntoCity=true): None"),"Swapped or invented checks. "+panel);
            v.Economy.Resources[0].IsDiscovered=false;
            Assert(!menu.InView(v) && !Panel().Contains("NoPOIAllowed"),"An undiscovered deposit became a hint.");
            v.Economy.Resources[0].IsDiscovered=true;
            site.Tile=1;Assert(!menu.Safe(q),"The reply could inspect another tile.");
            site.Tile=0;site.Frame--;Assert(!menu.Safe(q),"Old frame was accepted.");
            site.Frame=q.FromFrame;site.FoundCity=null;site.CreateCamp=Flags("TileIsOccupied");
            Assert(!menu.Safe(q),"A hidden unit was exposed through a site mask.");
            site.CreateCamp=Flags("NoPOIAllowed");site.CreateCamp.RemoveAt(1);
            Assert(!menu.Safe(q),"Partial masks became a complete verdict.");
        });
        Run("Panels11 failed camp checks show only the positive cost channel substituted by the native marker",()=>
        {
            CampPlacementPriceDto New()=>new(){GameId="g",LoadId="l",Viewer=1,Turn=2,Frame=3,ArmyGuid=4,Tile=5,
                InstantMoneyCostExact=0,InstantInfluenceCostExact=0,InstantUnitCostExact=0};
            foreach(var key in new[]{"NotEnoughMoney","NotEnoughInfluence","NotEnoughUnits","TargetNotVisible",
                "PositionNotValid","IsRented","NoMilitaryUnits","IsLesserEmpire","TerrainNotValid"})
                Assert(!SettlementSiteScope.ObservedCampChannels(New(),Flags(key)),"Unwritten zero survived "+key);
            foreach(var key in new[]{"NotEnoughMoney","NotEnoughInfluence","NotEnoughUnits"})
            {
                var p=New();
                p.InstantMoneyCostExact=7;p.InstantInfluenceCostExact=11;p.InstantUnitCostExact=2;
                Assert(SettlementSiteScope.ObservedCampChannels(p,Flags(key)) &&
                    p.InstantMoneyCostExact.HasValue==(key=="NotEnoughMoney") &&
                    p.InstantInfluenceCostExact.HasValue==(key=="NotEnoughInfluence") &&
                    p.InstantUnitCostExact.HasValue==(key=="NotEnoughUnits"),"Unexpected failed channel "+key);
            }
            var mixed=Flags("NotEnoughMoney");mixed[0].Names=["NotEnoughMoney","TargetNotVisible"];
            var quote=New();quote.InstantMoneyCostExact=9;
            Assert(!SettlementSiteScope.ObservedCampChannels(quote,mixed),"Mixed failures exposed an unverifiable cost.");
            Assert(SettlementSiteScope.ObservedCampChannels(New(),Flags()),"Successful native zero dropped.");
        });
        Run("Panels11 direct camp quote and generic button readings remain separate across a new price",()=>
        {
            var v=Site();
            var q=FormationRoster.Select(v,false,33)!;
            var price=new CampPlacementPriceDto{GameId=q.GameId,LoadId=q.LoadId,Turn=q.Turn,Viewer=q.Viewer,
                Frame=q.FromFrame,ArmyGuid=q.Formation,Tile=q.Tile,InstantInfluenceCostExact=13.375m};
            var site=new CurrentSettlementSiteDto{Frame=q.FromFrame,Tile=q.Tile,CampPrice=price,
                CreateCamp=Flags("NotEnoughInfluence"),FoundCity=Flags()};
            var menu=new FormationMenu{Selection=q,Frame=q.FromFrame,CurrentSettlementSite=site,Buttons=[
                new(){Name="CreateCamp",Ready=true,FailureFlags=Flags(),MoneyExact=0,InfluenceExact=0,UnitCostExact=0},
                new(){Name="FoundCity",Ready=true,InfluenceExact=0}]};
            ToolProcessOutcome Panel()=>LiveFormationPanel.ReadAsync(v,0,2,"actions:army:33",null,
                (_,_)=>Task.FromResult<FormationMenu?>(menu),CancellationToken.None).GetAwaiter().GetResult();
            var text=Panel().Feedback;
            Assert(text.Contains("Camp site quote Influence=13.375.") && !text.Contains("Camp site quote Money=") &&
                text.Contains("CreateCamp | general check passed") && text.Contains("GeneralInfluence=0") &&
                text.Contains("CreateCamp (convertIntoCity=false): NotEnoughInfluence") &&
                text.Contains("FoundCity (convertIntoCity=true): None") && !text.Contains("CreateCamp | passed"),
                "The general zero was confused with the site price.");
            menu.Buttons[0].Ready=false;Assert(!Panel().Succeeded,"A disabled general button unlocked a site quote.");
            menu.Buttons[0].Ready=true;
            price.InstantMoneyCostExact=0;Assert(!Panel().Succeeded,"An initialization zero appeared in a failed quote.");
            price.InstantInfluenceCostExact=0;price.InstantMoneyCostExact=5.125m;price.InstantUnitCostExact=1;
            site.CreateCamp=Flags();
            Assert(Panel().Feedback.Contains("Camp site quote Money=5.125 | Influence=0 | UnitCost=1"),
                "The money or unit channel was silently remapped.");
            price.InstantMoneyCostExact=0;price.InstantUnitCostExact=0;
            Assert(Panel().Feedback.Contains("Camp site quote Money=0 | Influence=0 | UnitCost=0"),
                "A measured zero was dropped.");
            price.InstantMoneyCostExact=null;
            Assert(!Panel().Succeeded,"Incomplete money output was filled.");
            site.CampPrice=null;
            Assert(Panel().Succeeded && Panel().Feedback.Contains("site quote unavailable"),
                "A legacy valid mask became an invented price or a hard failure.");
        });
        Run("Panels11 rejected camp price is bound to seat, load, frame, exact destination and order kind",()=>
        {
            var v=Site();
            var cmd=Select(v,0,"direct",false)!;
            var q=FormationRoster.Select(v,false,33)!;
            var price=new CampPlacementPriceDto{GameId=q.GameId,LoadId=q.LoadId,Turn=q.Turn,Viewer=q.Viewer,
                Frame=q.FromFrame,ArmyGuid=q.Formation,Tile=0,InstantInfluenceCostExact=9.125m};
            var fact=new OrderValidationReading{Source="ArmyActionHelper.FillCreateCampFailures",
                Masks=Flags("NotEnoughInfluence"),CampPrice=price};
            var ticket=new GameActionResultDto{OrderType="OrderArmySettle",ActionType=cmd.ActionType,
                ActionId=cmd.ActionId,ValidationStatus="Rechecked",ValidationFrame=q.FromFrame,ValidationReadings=[fact]};
            string Read()=>SimulationOrderToolHandler.SiteRejection(cmd,ticket,v)!;
            bool Shown()=>Read().Contains("Influence=9.125");
            Assert(Shown() && Read().Contains("NotEnoughInfluence") && Read().Contains("recheck") && !Read().Contains("100"),
                "A territory estimate displaced the native rejection price.");
            price.Tile=1; Assert(!Shown(),"A different site leaked through."); price.Tile=0;
            price.Frame++; Assert(!Shown(),"Price and flags refer to different frames.");price.Frame=q.FromFrame;
            price.ArmyGuid=42; Assert(!Shown(),"A different formation supplied the price.");price.ArmyGuid=q.Formation;
            price.Viewer=1; Assert(!Shown(),"A different seat supplied the price.");price.Viewer=q.Viewer;
            price.LoadId="different"; Assert(!Shown(),"A previous load supplied the price.");price.LoadId=q.LoadId;
            price.GameId="different"; Assert(!Shown(),"A previous game supplied the price.");price.GameId=q.GameId;
            price.Turn++; Assert(!Shown(),"A different turn supplied the price.");price.Turn=q.Turn;
            price.InstantMoneyCostExact=-1;Assert(!Shown(),"A negative cost survived.");price.InstantMoneyCostExact=null;
            ticket.Succeeded=true;Assert(!Shown(),"A successful ticket was reinterpreted as a quote.");ticket.Succeeded=false;
            cmd=Select(v,0,"direct",true)!;ticket.OrderType="OrderArmyConvertToCity";ticket.ActionId=cmd.ActionId;
            fact.Source="ArmyActionHelper.FillFoundCityFailures";
            Assert(!Shown(),"City conversion reused camp outputs.");
            cmd=Select(v,1,"move",false)!;ticket.OrderType="OrderGoToAndSettle";ticket.ActionId=cmd.ActionId;
            ticket.ActionType=cmd.ActionType;fact.Source="ArmyActionHelper.FillCreateCampFailures";
            Assert(!Shown(),"The source camp quote migrated to a different endpoint.");
            price.Tile=1;
            Assert(Shown(),"Current visible destination price disappeared.");
            v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1).VisibilityState="ExploredFogged";
            Assert(!Shown(),"An unobserved endpoint became a price oracle.");
        });
        Run("P11 moving settlement separates a visible complete path from the rejected order and unavailable recheck",()=>
        {
            var v=Site(2);
            var cmd=Select(v,1,"move",false)!;
            var ticket=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderType="OrderGoToAndSettle",
                OrderResponse="Invalid",PostOrderResponse="Invalid",PathResultStatus="Success",ValidationStatus="Unavailable",
                EngineFailureFlags=["TileIsOccupied"],Message="NoPOIAllowed SecretResource"};
            string Read()=>SimulationOrderToolHandler.SiteRejection(cmd,ticket,v)!;
            string line=Read();
            Assert(line.Contains("Player path to (1,0) with maxTurns=1 returned Success.") &&
                line.Contains("combined order was rejected") && line.Contains("No verified site reason") &&
                !line.Contains("TileIsOccupied") && !line.Contains("SecretResource") && !line.Contains("NoPOIAllowed"),
                "The route was lost or the missing site reading guessed.");
            ticket.ActionId="another";Assert(!Read().Contains("Player path"),"Foreign path accepted.");ticket.ActionId=cmd.ActionId;
            ticket.IsTimeout=true;Assert(!Read().Contains("Player path"),"Timeout treated as rejection.");ticket.IsTimeout=false;
            ticket.PostOrderResponse=null;Assert(!Read().Contains("Player path"),"Posting evidence missing.");
            ticket.OrderType="";ticket.PathResultStatus="Fail";
            Assert(Read().Contains("returned Fail.") && Read().Contains("No settlement order was posted."),"Unposted path lost.");
            ticket.PathResultStatus=null;Assert(!Read().Contains("Player path"),"Unobserved route inferred.");
            ticket.PathResultStatus="TileIsOccupied";Assert(!Read().Contains("TileIsOccupied"),"A terrain probe was echoed.");
            ticket.PathResultStatus="Fail";v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1).VisibilityState="ExploredFogged";
            Assert(!Read().Contains("Player path"),"Fogged position disclosed.");
            cmd=Select(v,0,"direct",false)!;ticket.ActionId=cmd.ActionId;ticket.ActionType=cmd.ActionType;
            Assert(!Read().Contains("Player path"),"Stationary settlement borrowed a route.");
        });
        Run("Site19 no fixed radius, guessed next turn, city cost or hidden resource in settlement failures",()=>
        {
            var v=Site();
            var cmd=Select(v,0,"direct",false)!;
            var ticket=new GameActionResultDto{OrderType="OrderArmySettle",ActionType=cmd.ActionType,
                ActionId=cmd.ActionId,ValidationStatus="Rechecked",ValidationFrame=v.Meta.SandboxFrame,
                ValidationReadings=[new(){Source="ArmyActionHelper.FillCreateCampFailures",Masks=Flags("NoPOIAllowed")}]};
            string Detail()=>SimulationOrderToolHandler.SiteFailure(cmd,ticket,v);
            Assert(Detail().Contains("Strategic01") && !Detail().Contains("7-hex") &&
                SimulationOrderToolHandler.FormatFoundOutpostFailureDiagnostics(cmd,"Native",v)=="Native",
                "A verified resource was lost or an unsupported explanation returned.");
            v.Economy.Resources[0].HasAppeared=false;
            ticket.Message="NoPOIAllowed Strategic01";
            ticket.EngineFailureFlags=["NoPOIAllowed"];
            var redacted=SimulationOrderToolHandler.SiteRejection(cmd,ticket,v);
            Assert(Detail()=="" && redacted!=null && !redacted.Contains("NoPOIAllowed") &&
                !redacted.Contains("Strategic01"),"An unrevealed resource was inferred.");
            v.Economy.Resources[0].HasAppeared=true;
            ticket.ValidationFrame--;Assert(Detail()=="","Old check was attached to a new submission.");
            ticket.ValidationFrame=v.Meta.SandboxFrame;ticket.ActionId="other";
            Assert(Detail()=="","Foreign ticket was accepted.");
            ticket.ActionId=cmd.ActionId;ticket.OrderType="OrderArmyConvertToCity";
            Assert(Detail()=="","A camp check was reused for a city.");
        });
    }
}
