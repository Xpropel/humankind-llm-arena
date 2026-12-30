using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampRejectionChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView Snapshot(bool after)
        {
            var v=FieldView(3);var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;
            m.GameId="game";m.LoadId="load";m.EmpireIndex=3;m.NumberOfMajorEmpires=4;m.IsAlive=true;m.Turn=7;
            m.SandboxFrame=after?1153:1152;m.SeatObservationSequence=after?355:354;m.WorldWidth=76;m.WorldHeight=48;
            v.UnavailableSections.Clear();
            var actor=FieldIdentity.Army(v,33)!;actor.ArmyGuid=696;actor.Column=49;actor.Row=15;actor.TileIndex=1189;
            actor.TerritoryIndex=45;actor.OwnerEmpireIndex=3;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=1189,Column=49,Row=15,TerritoryIndex=45,VisibilityState="LiveVisible"},
                new(){TileIndex=1037,Column=49,Row=13,TerritoryIndex=43,VisibilityState="LiveVisible"}];
            v.Economy.FixedPointScale=1000;v.Economy.InfluenceStockExact=16;v.Economy.InfluenceStockRaw=16000;
            v.Economy.InfluenceStock=16;v.Economy.MoneyStockExact=10;v.Economy.MoneyStock=10;v.Economy.MoneyStockRaw=10000;
            return v;
        }
        GameActionCommandDto Command()=>new(){ActionId="a",ActionType="goto_and_settle",
            Parameters=new(){["armyGuid"]="696",["maxTurns"]="1",["tileIndex"]="1037",["convertIntoCity"]="false"}};
        GameActionResultDto Ticket(string reason="NotEnoughInfluence")=>new(){ActionId="a",ActionType="goto_and_settle",
            OrderType="OrderGoToAndSettle",OrderResponse="Invalid",PostOrderResponse="Invalid",PostOrderResponseValue=2,
            PathResultStatus="Success",ValidationStatus="Rechecked",ValidationFrame=1153,EngineFailureFlags=[reason],
            ValidationReadings=[new(){Source="ArmyActionHelper.FillCreateCampFailures",
                Masks=[new(){EnumType="ArmyActionFailureFlags_Part1",
                    MaskHex=reason=="TrespassingStatus"?"0x2000000000000":"0x8000000000000",Names=[reason]},
                    new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex="0x0",Names=[]}],
                CampPrice=reason=="TrespassingStatus"?null:new(){GameId="game",LoadId="load",Viewer=3,Turn=7,Frame=1153,Tile=1037,ArmyGuid=696,
                    InstantInfluenceCostExact=reason=="NotEnoughInfluence"?19:null,
                    InstantMoneyCostExact=reason=="NotEnoughMoney"?10.125m:null}}]};
        string Detail(GameActionResultDto ticket,EmpireCompleteHumanView? view=null)=>
            SimulationOrderToolHandler.CampRejectionDetail(Command(),ticket,Snapshot(false),view??Snapshot(true),false);
        string AtSite(string currency="NotEnoughInfluence",Action<EmpireCompleteHumanView>? change=null,
            Action<GameActionResultDto>? revise=null)
        {
            var before=Snapshot(false);
            var after=Snapshot(true);
            var instant=DateTimeOffset.UnixEpoch.AddHours(8);
            before.Meta.CapturedAtUtc=instant;
            after.Meta.CapturedAtUtc=instant.AddMilliseconds(100);
            after.Meta.SandboxFrame=before.Meta.SandboxFrame;
            foreach(var view in new[]{before,after})
            {
                view.Economy.InfluenceStockRaw=14375;
                view.Economy.InfluenceStockExact=14.375m;
                view.Economy.InfluenceStock=14.375f;
            }
            var cmd=Command();
            cmd.ActionType="found_outpost";
            cmd.Parameters.Remove("maxTurns");
            cmd.Parameters["tileIndex"]="1189";
            var ticket=Ticket(currency);
            ticket.ActionType=cmd.ActionType;
            ticket.OrderType="OrderArmySettle";
            ticket.PathResultStatus=null;
            ticket.ValidationFrame=before.Meta.SandboxFrame;
            var price=ticket.ValidationReadings[0].CampPrice!;
            price.Frame=before.Meta.SandboxFrame;
            price.Tile=1189;
            change?.Invoke(after);
            revise?.Invoke(ticket);
            return SimulationOrderToolHandler.CampRejectionDetail(cmd,ticket,before,after,false);
        }
        // Exercise the actual translator, ticket parser, visibility boundary, failure refresh
        // and sequential dispatch gate. The in-memory HTTP handler has no external transport.
        void Pipeline(string variant)
        {
            const int seat=3, turn=7, frame=42;
            const string tool="found_outpost", action="synthetic-camp";
            const string site="ERROR [Invalid] Settlement response=Invalid, post=Invalid. Rechecked camp site (1,0) at F42. "+
                "ArmyActionHelper.FillCreateCampFailures flags=NotEnoughInfluence.";
            const string quote=" Camp site quote Influence=19 at this recheck. This is not a debit.";
            const string advice=" Check view_panel(tab=\"military\",targetId=\"actions:army:33\") for the current tile. No alternate order was sent.";
            const string wallet=" Same-frame check F42. Influence balance 14.375, shortfall 4.625. Recheck the site and price before retrying.";
            const string post="POST /api/v1/empires/3/actions";
            const string read="GET /api/v1/empires/3/human-view?includeHexes=true&fresh=true";

            EmpireCompleteHumanView View(int observation,int tick,decimal balance)
            {
                var v=TacticalView(seat);
                var m=v.Meta;
                m.BridgeVersion=ArenaRelease.Current;m.IsAlive=true;m.EmpireGuid=71;
                m.Turn=turn;m.SandboxFrame=tick;m.SeatObservationSequence=observation;
                m.ObservationSequence=100+observation;
                m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(1).AddMilliseconds(100*observation);
                v.Military.ActiveBattles.Clear();
                v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
                v.Military.OwnArmies.Add(new(){ArmyGuid=33,OwnerEmpireIndex=seat,TileIndex=1,Column=1,Row=0,
                    TerritoryIndex=5,State="Idle",IsLocked=false,UnitsTotalCount=1,
                    OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false},
                    Units=[new(){UnitGuid=34,DefinitionName="Scout",HealthRatio=1}]});
                var cell=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1);
                cell.VisibleArmyGuid=33;cell.TerritoryIndex=5;
                v.Economy.FixedPointScale=1000;
                v.Economy.MoneyStockRaw=10000;v.Economy.MoneyStockExact=10;v.Economy.MoneyStock=10;
                v.Economy.InfluenceStockRaw=(int)(1000*balance);
                v.Economy.InfluenceStockExact=balance;v.Economy.InfluenceStock=(float)balance;
                PlayerViewBoundary.Check(v,seat,m.GameId,turn);
                return v;
            }

            bool advanced=variant=="advanced", missing=variant=="missing", crossed=variant=="crossed";
            bool changedLoad=variant=="other-load";
            var before=View(1,frame,14.375m);
            var after=View(variant=="gap"?3:2,advanced?frame+1:frame,variant=="changed"?15m:14.375m);
            if(changedLoad)after.Meta.LoadId="other-synthetic-load";
            var ticket=Ticket();
            ticket.ActionId=crossed?"other-action":action;ticket.ActionType=tool;
            ticket.OrderType="OrderArmySettle";ticket.PathResultStatus=null;
            ticket.ValidationFrame=after.Meta.SandboxFrame;
            ticket.Message="Untrusted rejection text";
            var price=ticket.ValidationReadings.Single().CampPrice!;
            price.GameId=before.Meta.GameId;price.LoadId=before.Meta.LoadId;price.Viewer=seat;price.Turn=turn;
            price.Frame=after.Meta.SandboxFrame;
            price.ArmyGuid=variant=="wrong-quote"?34UL:33UL;price.Tile=1;

            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=seat,Turn=turn,TotalCommands=1,SucceededCount=0,Results=[ticket]});
            if(missing)wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(after);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,
                PluginVersion=before.Meta.BridgeVersion,Turn=turn,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(turn);
            var ctx=new ToolSessionContext(turn,seat,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!);
            var call=new LlmToolCall{Id=action,Name=tool,
                ArgumentsJson="""{"armyId":"33","mode":"direct","convertIntoCity":false,"x":1,"y":0}"""};
            var args=TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson);
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],args,before,default)
                .GetAwaiter().GetResult();
            Assert(!outcome.Succeeded && wire.Requests.SequenceEqual(new[]{post,read}) && wire.Replies.Count==0 &&
                (changedLoad || ctx.LastRefreshFailed==missing) && ctx.NeedsFreshViewBeforeNextMutation == !advanced,
                "Unexpected dispatch, refresh or next-order permission: "+variant);
            var (cmd,result)=outcome.AuditedActions.Single();
            Assert(cmd.ActionId==action && cmd.ActionType==tool && cmd.Parameters.Count==3 &&
                cmd.Parameters["armyGuid"]=="33" && cmd.Parameters["tileIndex"]=="1" && cmd.Parameters["convertIntoCity"]=="false" &&
                result.ActionId==action && result.ActionType==tool && !result.Succeeded &&
                OrderAudit.VerifiedActions([result])==0,"A camp rejection lost its binding or earned credit: "+variant);
            if(crossed)
            {
                Assert(OrderAudit.Kind(result)==OrderAudit.Pending && result.OrderResponse=="NoResponse" &&
                    outcome.ErrorCode=="PendingOrUnverified" && outcome.Feedback.Contains("Do not resubmit.") &&
                    !outcome.Feedback.Contains("Influence") && !outcome.Feedback.Contains("shortfall"),
                    "A crossed ticket supplied a refusal, quote or wallet.");
            }
            else
            {
                Assert(result.OrderType=="OrderArmySettle" && result.OutcomeKind==OrderOutcomeKind.Failed &&
                    result.OrderResponse=="Invalid" && result.PostOrderResponse=="Invalid" && result.PostOrderResponseValue==2 &&
                    result.ValidationFrame==after.Meta.SandboxFrame && result.ValidationStatus=="Rechecked" &&
                    result.EngineFailureFlags is ["NotEnoughInfluence"] && OrderAudit.Kind(result)==OrderAudit.Rejected &&
                    outcome.ErrorCode=="Invalid" && !outcome.Feedback.Contains(ticket.Message) && result.Message==ticket.Message,
                    "The recheck replaced the native ticket or exposed raw diagnostics: "+variant);
                string expected=variant switch
                {
                    "bound"=>site+quote+advice+wallet,
                    "wrong-quote"=>site+advice,
                    "gap" or "changed" or "missing" or "other-load"=>site+quote+advice,
                    "advanced"=>site.Replace("F42","F43")+quote+advice+
                        " At F43 site (1,0) required 19 Influence, balance 14.375, shortfall 4.625 (unchanged since F42)."+
                        " Recheck price and eligibility before retrying.",
                    _=>throw new ArgumentOutOfRangeException(nameof(variant))
                };
                Assert(outcome.Feedback==expected,"Unexpected camp receipt: "+variant);
            }

            bool observed=true;
            var finalized=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,before,outcome,ref observed);
            Assert(observed==advanced && ctx.NeedsFreshViewBeforeNextMutation == !advanced &&
                finalized.Outcome.Feedback==outcome.Feedback && finalized.Outcome.ErrorCode==outcome.ErrorCode &&
                ReferenceEquals(finalized.NextView,before)==(missing || changedLoad) &&
                finalized.NextView.Meta.LoadId==before.Meta.LoadId &&
                finalized.NextView.Meta.SeatObservationSequence==(missing || changedLoad?1:after.Meta.SeatObservationSequence) &&
                finalized.NextView.Map.HexTilesIncluded,"The session reused a stale observation or rewrote the refusal: "+variant);
            if(variant!="bound")return;

            // A failed read must still stop the next mutation. A later successful read
            // can clear the gate, but must not resubmit the order or rewrite its receipt.
            wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            var held=ctx.RefreshViewAfterMutationAsync(finalized.NextView,true,false,default,0).GetAwaiter().GetResult();
            Assert(ReferenceEquals(held,finalized.NextView) && ctx.LastRefreshFailed &&
                ctx.NeedsFreshViewBeforeNextMutation,"The failed follow-up read opened the mutation gate.");
            wire.Add(View(3,frame+1,20m));
            var fresh=ctx.RefreshViewAfterMutationAsync(held,true,false,default,0).GetAwaiter().GetResult();
            Assert(!ReferenceEquals(fresh,held) && fresh.Meta.SeatObservationSequence==3 &&
                !ctx.LastRefreshFailed && !ctx.NeedsFreshViewBeforeNextMutation &&
                wire.Requests.SequenceEqual(new[]{post,read,read,read}) && wire.Replies.Count==0 &&
                outcome.Feedback==site+quote+advice+wallet && OrderAudit.Kind(result)==OrderAudit.Rejected,
                "A later wallet replaced the old rejection or triggered a second POST.");
        }
        run("R294 camp pipeline keeps a same-frame refusal and requires a fresh read before another order",()=>
            Pipeline("bound"));
        run("R294 camp pipeline keeps the original site feedback when the wallet or quote is unbound",()=>
        {
            foreach(var variant in new[]{"gap","changed","wrong-quote","missing","other-load"})Pipeline(variant);
        });
        run("R294 camp pipeline never borrows another action's ticket",()=>Pipeline("crossed"));
        run("R294 camp pipeline preserves the later-frame balance and normal next-order gate",()=>Pipeline("advanced"));

        run("R294 direct camp rejection can report a same-frame balance and exact shortfall",()=>
        {
            string result=AtSite();
            Assert(result.Contains("Same-frame check F1152. Influence balance 14.375, shortfall 4.625.") &&
                !result.Contains("unchanged") && !result.Contains("since") && !result.Contains("Money"),result);
            string money=AtSite("NotEnoughMoney");
            Assert(money.Contains("Money balance 10, shortfall 0.125.") && !money.Contains("Influence"),money);
        });
        run("R294 same-frame camp checks require two adjacent consistent reads at the owned site",()=>
        {
            foreach(var corrupt in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.CapturedAtUtc=default,v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(8),
                v=>v.Meta.SeatObservationSequence=354,v=>v.Meta.SeatObservationSequence=356,
                v=>v.Meta.LoadId="other",v=>v.Meta.Turn++,v=>v.Meta.WorldWidth++,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                v=>FieldIdentity.Army(v,696)!.OwnerEmpireIndex=1,
                v=>FieldIdentity.Army(v,696)!.TerritoryIndex=43,
                v=>v.Economy.InfluenceStockRaw=14374,v=>v.Economy.InfluenceStockExact=null,
                v=>{v.Economy.InfluenceStockExact=15;v.Economy.InfluenceStockRaw=15000;v.Economy.InfluenceStock=15;}
            })Assert(AtSite(change:corrupt)=="","Ambiguous site or wallet.");
        });
        run("R294 same-frame camp checks reject unrelated or unresolved validation evidence",()=>
        {
            foreach(var corrupt in new Action<GameActionResultDto>[]{
                t=>t.IsTimeout=true,t=>t.Succeeded=true,t=>t.ActionId="other",t=>t.PostOrderResponseValue=1,
                t=>t.ValidationFrame=1151,t=>t.ValidationReadings[0].CampPrice!.Frame=1153,
                t=>t.ValidationReadings[0].CampPrice!.Tile=1037,t=>t.ValidationReadings[0].CampPrice!.ArmyGuid=22,
                t=>t.ValidationReadings[0].CampPrice!.InstantInfluenceCostExact=14.375m,
                t=>t.ValidationReadings[0].CampPrice=null,t=>t.EngineFailureFlags=["Other"]
            })Assert(AtSite(revise:corrupt)=="","Unbound cost or ticket.");
        });
        run("SR37 camp rejection compares the native price to the correct stock at the recheck",()=>
        {
            var old=Snapshot(false);var current=Snapshot(true);
            string outcome=Detail(Ticket(),current);
            Assert(outcome.Contains("F1153 site (49,13) required 19 Influence, balance 16, shortfall 3 (unchanged since F1152)") &&
                !outcome.Contains("Money"),"Mixed wallets or target.");
            Assert(Detail(Ticket("NotEnoughMoney")).Contains("10.125 Money, balance 10, shortfall 0.125"),"Lost precision.");
            current.Economy.InfluenceStockRaw=17000;current.Economy.InfluenceStockExact=17;current.Economy.InfluenceStock=17;
            Assert(Detail(Ticket(),current).Contains("shortfall 2 (observed 16 -> 17 since F1152)"),"New balance not shown.");
            Assert(SimulationOrderToolHandler.CampRejectionDetail(Command(),Ticket(),old,current,true)=="" &&
                SimulationOrderToolHandler.CampRejectionDetail(Command(),Ticket(),old,null,false)=="","Invented a wallet refresh.");
            string crossing=Detail(Ticket("TrespassingStatus"));
            Assert(crossing.Contains("army 696 remained at (49,15) in territory 45") &&
                crossing.Contains("site (49,13) is in territory 43") && !crossing.Contains("shortfall"),"Origin and destination combined.");
        });
        run("SR37 camp rejection withholds stale quotes, inconsistent quantities and information behind fog",()=>
        {
            foreach(var corrupt in new Action<GameActionResultDto>[] {
                t=>t.ActionId="another",t=>t.Succeeded=true,t=>t.IsTimeout=true,t=>t.OrderType="OrderArmyConvertToCity",
                t=>t.EngineFailureFlags=["Other"],t=>t.ValidationReadings[0].Masks[0].Names=["Other"],
                t=>t.ValidationReadings[0].CampPrice.Tile=1189,t=>t.ValidationReadings[0].CampPrice.Viewer=0,
                t=>t.ValidationReadings[0].CampPrice.LoadId="copy",t=>t.ValidationReadings[0].CampPrice.Frame=1152,
                t=>t.ValidationReadings[0].CampPrice.InstantInfluenceCostExact=15,
                t=>t.ValidationReadings[0].CampPrice.InstantMoneyCostExact=0,t=>t.ValidationFrame=1154})
            {var t=Ticket();corrupt(t);Assert(Detail(t)=="","Unbound camp cost.");}
            foreach(var corrupt in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.EmpireIndex=2,v=>v.Meta.GameId="new",v=>v.Meta.Turn=8,v=>v.Meta.SandboxFrame=1154,
                v=>v.Meta.SeatObservationSequence=354,v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",
                v=>v.Map.ExploredHexTiles[1].TerritoryIndex=44,v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]),
                v=>v.Economy.InfluenceStock=9,v=>v.Economy.InfluenceStockExact=18,v=>v.Economy.InfluenceStockRaw=null,
                v=>v.Economy.FixedPointScale=0,v=>FieldIdentity.Army(v,696)!.TileIndex=1037})
            {var v=Snapshot(true);corrupt(v);Assert(Detail(Ticket(),v)=="","Stale stock or unseen target.");}
        });
    }
}
