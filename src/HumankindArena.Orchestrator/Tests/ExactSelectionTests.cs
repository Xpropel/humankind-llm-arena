using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunExactSelectionTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Roster()
        {
            var v=FieldView(2);
            v.EraAndCulture.CurrentEraIndex=6;
            v.Economy.MoneyStock=60;
            var a=v.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
            a.UnitsTotalCount=a.Units.Count;
            a.CanHealNow=false;
            a.HealFailureFlags="InsufficientMoney";
            a.HealCostKnown=true;a.HealCost=153;
            a.HasUpgradeRightHere=true;a.CanUpgradeAnyNow=true;
            a.UpgradeReadyUnitCount=2;a.UpgradeCandidateUnitCount=2;
            foreach(var u in a.Units)
            {
                bool low=u.UnitGuid==32;
                u.HealthRatio=low?0.873f:0.746f;
                u.HealCostKnown=true;u.HealCost=low?51:102;u.HealCostExact=low?51m:102m;
                u.HealResourcesMet=true;
                u.CanHealNow=low;
                u.HealFailureFlags=low?"":"InsufficientMoney";
                u.CanUpgradeNow=u.HasUpgrade=u.HasUpgradeRightHere=true;
                u.UpgradeDefinitionName="Next"+u.UnitGuid;u.UpgradeCost=45;u.UpgradeCostExact=45m;
                u.UpgradeResourcesMet=true;
            }
            return v;
        }
        static (string? Error,GameActionCommandDto? Command) Upkeep(EmpireCompleteHumanView v,string op,string? ids)
        {
            Dictionary<string,string> args=new(){{"armyId","33"},{"op",op}};
            if (ids!=null)args["units"]=ids;
            return SimulationOrderToolHandler.TranslateToBridgeCommand("pick","army_upkeep",args,v);
        }
        static bool Applied(EmpireCompleteHumanView a,EmpireCompleteHumanView z,GameActionCommandDto cmd,string order)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,new(){OrderType=order,OrderResponse="Valid",Succeeded=true},a,z)
                .Outcome==OrderOutcomeKind.Applied;
        Run("T299 healing one unit costs 51 even though the entire army costs 153. No stale or foreign IDs.",()=>
        {
            var v=Roster();
            var selected=Upkeep(v,"heal","32");
            Assert(Upkeep(v,"heal",null).Command==null && selected.Command?.Parameters["unitGuids"]=="32" &&
                SimulationOrderToolHandler.ValidateHealUnitsPreflight(v,selected.Command.Parameters)==null,
                "The affordable 51-Money order inherited the 153-Money army diagnosis.");
            var panel=EnginePanelInspector.InspectPanel(v,"military","unit:32");
            Assert(panel.Contains("HealCost=51 Money") && !panel.Contains("HealCost=153"),
                "A unit quote was replaced by an army amount.");
            foreach (string bad in new[]{"31","32,32","32,99","32,","bad","","31,32"})
                Assert(Upkeep(v,"heal",bad).Command==null,"Invalid selection was accepted.");
            var z=Roster();z.Meta.SandboxFrame++;z.Economy.MoneyStock=9;
            var units=z.Military.OwnArmies.Single(x=>x.ArmyGuid==33).Units;
            units[0].HealthRatio=1;
            Assert(!Applied(v,z,selected.Command!,"OrderHealUnits"),"Another unit's heal or a treasury drop verified.");
            units[1].HealthRatio=1;
            Assert(Applied(v,z,selected.Command!,"OrderHealUnits"),"Exact health receipt lost.");
            v.Economy.MoneyStock=50.999f;
            var unit=v.Military.OwnArmies.Single().Units[1];
            unit.CanHealNow=false;
            unit.HealFailureFlags="InsufficientMoney";
            Assert(Upkeep(v,"heal","32").Error?.Contains("51")==true,"Native denial was ignored.");
        });
        Run("Explicit upgrades never replace an unaffordable selection with a cheaper group",()=>
        {
            var v=Roster();
            foreach(string bad in new[]{"32,99","32,32","foo","32,"})
                Assert(Upkeep(v,"upgrade",bad).Command==null,"Invalid upgrade silently changed.");
            var group=Upkeep(v,"upgrade","32,31").Command;
            Assert(group?.Parameters["unitGuids"]=="32,31" && group.Parameters["upgradeNames"]=="Next32,Next31" &&
                SimulationOrderToolHandler.ValidateUpgradeUnitsPreflight(v,group.Parameters)==null,
                "The host changed or split the group before native price validation.");
            var cmd=Upkeep(v,"upgrade","32").Command!;
            var z=Roster();z.Meta.SandboxFrame++;z.Economy.MoneyStock=15;
            var units=z.Military.OwnArmies.Single(x=>x.ArmyGuid==33).Units;
            units[0].DefinitionName="Next31";
            Assert(!Applied(v,z,cmd,"OrderUpgradeUnits") && !Applied(v,z,group!,"OrderUpgradeUnits"),
                "Only one member of a group changed.");
            units[1].DefinitionName="Next32";
            Assert(Applied(v,z,cmd,"OrderUpgradeUnits") && Applied(v,z,group!,"OrderUpgradeUnits"),"Precise upgrade blocked.");
            v.Military.OwnArmies.Single().Units[0].CanUpgradeNow=false;
            Assert(Upkeep(v,"upgrade","31,32").Command==null && Upkeep(v,"upgrade","32").Command!=null,
                "A denied selection shrank to the affordable member.");
        });
        Run("Unit care preserves explicit zero, an unreadable quote and exact prices above float precision",()=>
        {
            var v=Roster();
            var army=v.Military.OwnArmies.Single();
            var u=army.Units[1];
            v.Economy.MoneyStock=-2;
            v.EraAndCulture.CurrentEraIndex=0;
            u.HealCost=0;
            u.HealCostExact=0;
            u.UpgradeCost=0;
            u.UpgradeCostExact=0;
            string Panel()=>EnginePanelInspector.InspectPanel(v,"military","unit:32");
            Assert(Upkeep(v,"heal","32").Command!=null && Panel().Contains("HealCost=0 Money") &&
                Panel().Contains("UpgradeCost=0 Money"),"A zero-price native acceptance was blocked or hidden.");
            u.HealCostExact=null;
            u.HealCost=null;
            u.HealCostKnown=false;
            u.CanHealNow=null;
            Assert(Panel().Contains("HealCost=Unknown") && Panel().Contains("HealSelection=Unknown") &&
                !Panel().Contains("HealCost=0"),"A missing quote became free.");
            u.UpgradeCost=16777.216f;
            u.UpgradeCostExact=16777.217m;
            Assert(Panel().Contains("UpgradeCost=16777.217 Money"),"The exact per-unit price was rounded to a float.");
            u.UpgradeCost=0;
            u.UpgradeCostExact=0;
            u.UpgradeResourcesMet=false;
            Assert(Upkeep(v,"upgrade","32").Command==null && Panel().Contains("Missing required resources"),
                "A missing upgrade prerequisite was ignored.");
            u.HealResourcesMet=false;
            Assert(Upkeep(v,"heal","32").Command==null,"An unreadable price obscured a known resource restriction.");
        });
        Run("Maintenance refuses partial selection and reports which requested member is still unverified",()=>
        {
            var b=Roster();
            var a=b.Military.OwnArmies.Single();
            a.Units[0].CanHealNow=true;
            a.Units[0].HealFailureFlags="None";
            a.Units[0].HealResourcesMet=false;
            Assert(Upkeep(b,"heal","32,31").Command==null,"A knowingly skipped member reached the game.");
            a.Units[0].HealResourcesMet=true;
            var cmd=Upkeep(b,"heal","32,31").Command!;
            Assert(cmd.Parameters["unitGuids"]=="32,31" && cmd.ActionType=="heal_units",
                "A valid group lost its order or a member.");
            var after=Roster();
            after.Meta.SandboxFrame++;
            var changed=after.Military.OwnArmies.Single();
            changed.Units[1].HealthRatio=1;
            var partial=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,
                new(){OrderType="OrderHealUnits",OrderResponse="Valid",Succeeded=true},b,after);
            Assert(partial.Outcome==OrderOutcomeKind.PendingOrUnverified && partial.Feedback.Contains("32 HP") &&
                partial.Feedback.Contains("Unconfirmed unit IDs 31"),"A partial result lost track of the selected units.");
            changed.Units[0].HealthRatio=1;
            Assert(Applied(b,after,cmd,"OrderHealUnits") && !Applied(b,after,cmd,"OrderUpgradeUnits"),"Wrong order binding.");
            changed.Units[1].UnitGuid=null;
            Assert(!Applied(b,after,cmd,"OrderHealUnits"),"A missing member remained verified.");
            var echo=SimulationOrderToolHandler.FormatHealFailureEcho(new(){["entityGuid"]="33",["unitGuids"]="32"},b);
            Assert(echo.Contains("51 Money") && !echo.Contains("153") && !echo.Contains("102"),
                "A one-unit diagnostic quoted the formation or another member.");
        });
        Run("Upgrade names stay paired to the selected units and never substitute targets or another owner's roster",()=>
        {
            var v=Roster();
            var army=v.Military.OwnArmies.Single();
            GameActionCommandDto? Act(string op,string names)=>SimulationOrderToolHandler.TranslateToBridgeCommand(
                "explicit","army_upkeep",new(){{"armyId","33"},{"op",op},{"units","32,31"},{"upgradeNames",names}},v).Cmd;
            Assert(Act("upgrade","Next32,Next31")?.Parameters["unitGuids"]=="32,31","The original ID order changed.");
            foreach (var bad in new[]{"Next31,Next32","Next32","Next32,","Next32,Next31,", "", "next32,Next31"})
                Assert(Act("upgrade",bad)==null, "An incompatible target list was ignored.");
            Assert(Act("heal","Next32,Next31")==null && Act("disband","Next32,Next31")==null,
                "An upgrade request became a different operation.");
            army.Units[1].HealthRatio=0;
            Assert(Upkeep(v,"upgrade","32").Command==null && Upkeep(v,"heal","32").Command==null,"A dead member became eligible.");
            army.Units[1].HealthRatio=.9f;
            army.OwnerEmpireIndex=1;
            Assert(Upkeep(v,"heal","32").Command==null && Upkeep(v,"upgrade","32").Command==null &&
                Upkeep(v,"disband","32").Command==null,"Another player's roster was used.");
            army.OwnerEmpireIndex=v.Meta.EmpireIndex;
            v.Military.OwnArmies.Add(new(){ArmyGuid=47,OwnerEmpireIndex=v.Meta.EmpireIndex,Units={new(){UnitGuid=32}}});
            Assert(Upkeep(v,"heal","32").Command==null && Upkeep(v,"upgrade","32").Command==null &&
                Upkeep(v,"disband","32").Command==null,"The host chose between duplicate unit identities.");
        });
        Run("Narrative choices require a real option on that exact event",()=>
        {
            var v=FieldView(2);
            v.EventsAndNotifications.PendingNarrativeEvents=[new(){EventGuid=33,Choices=[
                new(){ChoiceIndex=0,IsAvailable=true},new(){ChoiceIndex=1},new(){ChoiceIndex=2,IsAvailable=true}]}];
            GameActionCommandDto? Pick(string id,string option)=>SimulationOrderToolHandler.TranslateToBridgeCommand(
                "test","resolve_event",new(){{"eventId",id},{"choice",option}},v).Cmd;
            Assert(Pick("33","2")!=null && Pick("34","0")==null && Pick("bad","0")==null && Pick("33","1")==null &&
                Pick("33","")==null && Pick("33","65536")==null,"An event or decision was substituted.");
        });
        Run("Osmosis 19: T201 E2 has a valid civic response despite an Undefined raw acceptance mask",()=>
        {
            const string civic="Civics_Army01",choice="Civics_Army01_Choice02";
            string Token(int slot,string load,string terms)=>PlayerEventIdentity.Offer(2,201,slot,0,1820,
                "CivicsShakedown",civic,choice,load,terms);
            var v=FieldView(2);
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=201;v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=2,IsSelf=true},new(){EmpireIndex=0}];
            v.Settlements=[new(){SettlementGuid=1820,Status="City",MainTerritoryIndex=40}];
            var offer=new CulturalOsmosisDto{Receiver=2,SettlementGuid=1820,TerritoryIndex=40,InfluencerEmpireIndex=0,
                PlayerEventId=Token(1,"a","cost0"),IsChoice=true,OsmosisType="CivicsShakedown",ItemName=civic,
                CivicChoiceName=choice,AcceptFailureFlags="Undefined",DiscardFailureFlags="None",
                AcceptMoneyCostExact=0,DiscardInfluenceCostExact=0,CivicsPublicOrderPenaltyExact=-50,
                PurchaseOrderValid=true,DiscardOrderValid=true};
            v.CultureAndCivics.ActiveOsmosisEvents=[offer];v.CultureAndCivics.OsmosisListComplete=true;
            GameActionCommandDto? Pick(string id,string action)=>SimulationOrderToolHandler.TranslateToBridgeCommand(
                "popup","resolve_event",new(){{"eventId",id},{"choice",action}},v).Cmd;
            var id=offer.PlayerEventId;
            Assert(PlayerEventIdentity.Opaque(id) && id==Token(1,"a","cost0") && id!=Token(1,"b","cost0") &&
                id!=Token(1,"a","cost3") && id!=Token(2,"a","cost0") && Pick("osmosis:1","purchase")==null,
                "A public index, different price, load or allocation selected the popup.");
            string panel=EnginePanelInspector.InspectPanel(v,"events",null);
            var cmd=Pick(id,"purchase");
            Assert(cmd!=null && cmd.Parameters.Count==2 && !cmd.Parameters.ContainsKey("eventIndex") &&
                Pick(id,"discard")?.Parameters.Count==2 && panel.Contains("purchase=available (native flag Undefined)") &&
                panel.Contains("-50") && !panel.Contains("eventIndex"),"The two real choices were lost. "+panel);
            var ticket=new GameActionResultDto{ActionId="popup",ActionType="resolve_osmosis_event",Succeeded=true,
                OrderType="OrderPurchaseCulturalOsmosisEvent",OrderResponse="Valid",PostOrderResponse="Valid"};
            var after=System.Text.Json.JsonSerializer.Deserialize<EmpireCompleteHumanView>(
                System.Text.Json.JsonSerializer.Serialize(v))!;
            after.Meta.SandboxFrame++;
            bool Proven()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd!,ticket,v,after).Outcome==OrderOutcomeKind.Applied;
            after.CultureAndCivics.ActiveOsmosisEvents.Single().PlayerEventId=Token(1,"a","cost3");
            Assert(!Proven(),"A changed selector alone confirmed a popup.");
            after.CultureAndCivics.ActiveOsmosisEvents.Clear();
            Assert(Proven(),"Matching acceptance and consumed offer did not confirm.");
            ticket.PostOrderResponse="Invalid";Assert(!Proven(),"Invalid engine receipt.");ticket.PostOrderResponse="Valid";
            var group=new Dictionary<int,EmpireCompleteHumanView>{{2,v}};
            string first=ScenarioPlan.Fingerprint(group);
            offer.PlayerEventId=Token(7,"b","cost0");
            Assert(first==ScenarioPlan.Fingerprint(group),"Private slot or load token changed the experiment.");
            offer.PurchaseOrderValid=false;
            Assert(first!=ScenarioPlan.Fingerprint(group) && Pick(offer.PlayerEventId,"purchase")==null,
                "A native refusal was ignored.");
            offer.PurchaseOrderValid=null;offer.AcceptFailureFlags="None";
            Assert(Pick(offer.PlayerEventId,"purchase")==null,"A missing live validator became a grant.");
            offer.PoolAllocationIndex=1;
            Assert(!PlayerEventIdentity.Scoped(v) && Pick(offer.PlayerEventId,"discard")==null,"Native slot escaped.");
            offer.PoolAllocationIndex=null;offer.Receiver=3;
            Assert(!PlayerEventIdentity.Scoped(v) && Pick(offer.PlayerEventId,"discard")==null,"Foreign receiver escaped.");
            offer.Receiver=2;v.CultureAndCivics.ActiveOsmosisEvents.Add(offer);
            Assert(!PlayerEventIdentity.Scoped(v) && Pick(offer.PlayerEventId,"discard")==null,"Duplicate popup accepted.");
        });

        Run("Cultural popup identity persists across list shifts and cannot select another event",()=>
        {
            var v=FieldView(2);
            CulturalOsmosisDto Offer(int slot)=>new(){PoolAllocationIndex=slot,Receiver=2,InfluencerEmpireIndex=1,ItemName="A",CivicChoiceName="B",
                OsmosisType="CivicsShakedown",AcceptFailureFlags="ActionLocked",DiscardFailureFlags="None",
                PlayerEventId=PlayerEventIdentity.Offer(2,v.Meta.Turn,slot,1,100,"CivicsShakedown","A","B")};
            var one=Offer(2);var two=Offer(5);
            v.CultureAndCivics.ActiveOsmosisEvents=[one,two];
            GameActionCommandDto? Pick(string id,string action="discard")=>SimulationOrderToolHandler.TranslateToBridgeCommand(
                "event","resolve_event",new(){{"eventId",id},{"choice",action}},v).Cmd;
            Assert(Pick(one.PlayerEventId,"purchase")==null && Pick(two.PlayerEventId,"unknown")==null,"Invalid decision.");
            one.Receiver=null;one.Details="Item=A";
            Assert(Pick(one.PlayerEventId)==null,"Legacy description authorized a missing receiver.");
            one.Receiver=2;one.Details=null;
            Assert(Pick(one.PlayerEventId)!=null,"Valid popup lost.");
            v.CultureAndCivics.ActiveOsmosisEvents.RemoveAt(0);
            Assert(Pick(one.PlayerEventId)==null && Pick(two.PlayerEventId)?.Parameters["eventIndex"]=="5" &&
                Pick("osmosis:0")==null && Pick("osmosis:5")==null,"A list index selected the wrong event.");
        });
        Run("Founding an outpost cannot silently change the requested actor or coordinates",()=>
        {
            var v=FieldView(2);
            var q=new GameActionCommandDto{ActionType="found_outpost",Parameters=new(){{"armyGuid","33"},{"tileIndex","1"},{"convertIntoCity","false"}}};
            var (work,_)=CommandPreFlightSanitizer.SanitizeBatch(v,[q]);
            Assert(work.Count==0 && q.Parameters["tileIndex"]=="1","Direct founding acted on a different tile.");
            q.ActionType="goto_and_settle";q.Parameters["maxTurns"]="42";
            var (moving,_why)=CommandPreFlightSanitizer.SanitizeBatch(v,[q]);
            Assert(moving.Count==1 && moving[0].Parameters["tileIndex"]=="1" && moving[0].Parameters["maxTurns"]=="42","Combined movement changed.");
            q.Parameters["armyGuid"]="8888";var (unknown,_)=CommandPreFlightSanitizer.SanitizeBatch(v,[q]);
            Assert(unknown.Count==0,"Another army chosen.");
        });
    }
}
