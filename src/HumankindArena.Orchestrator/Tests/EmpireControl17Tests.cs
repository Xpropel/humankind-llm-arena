using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunEmpireControl17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Occupied()
        {
            var v=TacticalView(3);
            v.Meta.Turn=356;v.Meta.IsAlive=true;v.Meta.EliminationCountdown=4;v.Meta.IsEliminationCountdownActive=true;
            v.Military.ActiveBattles.Clear();
            v.Economy.CityCountingTowardCap=9;
            v.Economy.CityCounts=new(){ViewerEmpireIndex=3,Turn=356,SandboxFrame=v.Meta.SandboxFrame,
                ArmyCount=0,SettlementCount=0,CityCount=0,OccupiedCityCount=2,CapturedCityCount=0};
            v.Map.VisibleOccupiedCities=[new(){SettlementGuid=923,TerritoryIndex=6,CenterTileIndex=0,IsCaptured=true,
                    OriginalEmpireIndex=3,ControllerEmpireIndex=0}];
            v.Map.ExploredHexTiles[0].TerritoryIndex=6;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=6,SettlementGuid=923,SettlementCenterTileIndex=0,
                OwnerEmpireIndex=0,SettlementName="Amber",SettlementStatus="City",Claimed=true,IsOwnedByCity=true});
            return v;
        }
        static ToolProcessOutcome Open(EmpireCompleteHumanView v,string tab,string? selector=null,int seat=3,int turn=356)
        {
            var ctx=new ToolSessionContext(turn,seat,new ArenaMatchConfig(),null!,null!,null!);
            var args=new Dictionary<string,string>{{"tab",tab}};
            if (selector!=null)args["targetId"]=selector;
            return new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="inspect",Name="view_panel"},
                TurnToolCatalog.AllSpecs["view_panel"],args,v,default).GetAwaiter().GetResult();
        }

        Run("R317 empire army counts distinguish only complete, disjoint own squadron rosters",()=>
        {
            const string note="Army counts exclude air squadrons. See view_panel(tab=\"military\",targetId=\"air\").";
            static EmpireCompleteHumanView Air()
            {
                var v=Occupied();
                v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireGuid=71;v.Meta.SeatObservationSequence=9;
                v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(1);
                v.Meta.IsEliminationCountdownActive=false;
                v.Economy.CityCounts.ArmyCount=1;
                v.Military.OwnArmyCount=1;v.Military.OwnArmiesTotalCount=1;
                v.Military.OwnArmies=[new(){ArmyGuid=81,OwnerEmpireIndex=3,TileIndex=1,Column=1,Row=0,
                    OwnCondition=new(){OwnRosterVerified=true},UnitsTotalCount=1,Units=[new(){UnitGuid=811}]}];
                v.Military.OwnSquadrons=[new(){SquadronGuid=82,OwnerEmpireIndex=3,TileIndex=1,Column=1,Row=0,
                    OwnRosterVerified=true,UnitCount=2,Units=[new(){UnitGuid=821},new(){UnitGuid=822}]}];
                return v;
            }
            var v=Air();var panel=Open(v,"empire");
            var lines=panel.Feedback.Replace("\r\n","\n").Split('\n');
            const string expected="- ControlledSettlements=0 | ControlledCities=0 (excludes captured cities) | OwnArmies=1";
            Assert(panel.Succeeded && panel.AuditedActions.Count==0 && lines.Count(x=>x.Contains("OwnArmies="))==1 &&
                lines.Contains(expected) && lines.Count(x=>x=="- "+note)==1 &&
                Array.IndexOf(lines,expected)<Array.IndexOf(lines,"- "+note) && !Open(v,"economy").Feedback.Contains(note),
                "The scope note obscured the original signed count or escaped the empire panel.");
            foreach(var edit in new Action<EmpireCompleteHumanView>[] {
                x=>x.Meta.BridgeVersion="0.6.19",x=>x.Meta.SeatObservationSequence=null,
                x=>x.Meta.EmpireGuid=ulong.MaxValue,x=>x.Military.OwnArmies[0].ArmyGuid=ulong.MaxValue,
                x=>x.Military.OwnSquadrons[0].SquadronGuid=ulong.MaxValue,
                x=>x.Military.OwnArmies[0].Units[0].UnitGuid=ulong.MaxValue,
                x=>x.Military.OwnSquadrons[0].Units[0].UnitGuid=ulong.MaxValue,
                x=>x.Economy.CityCounts.ArmyCount=2,x=>x.Economy.CityCounts.SandboxFrame++,
                x=>x.Military.OwnArmyCount=2,x=>x.Military.OwnArmiesTotalCount=-1,
                x=>x.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false,
                x=>x.Military.OwnSquadrons.Clear(),x=>x.Military.OwnSquadrons[0].OwnRosterVerified=null,
                x=>x.Military.OwnSquadrons[0].OwnerEmpireIndex=2,x=>x.Military.OwnSquadrons[0].Column++,
                x=>x.Military.OwnSquadrons[0].SquadronGuid=81,x=>x.Military.OwnSquadrons[0].UnitCount=1,
                x=>x.Military.OwnSquadrons[0].Units[0].UnitGuid=811,x=>x.UnavailableSections.Add("Domain9.Military") })
            {
                var other=Air();edit(other);
                Assert(!EnginePanelInspector.InspectPanel(other,"empire",null).Contains(note),
                    "An incomplete or foreign roster supplied the army scope note.");
            }
        });

        Run("T356 empire and both city index paths show the same live elimination warning and visible loss",()=>
        {
            var v=Occupied();
            PlayerViewBoundary.Check(v,3,v.Meta.GameId,356);
            foreach (var panel in new[]{Open(v,"empire"),Open(v,"cities"),Open(v,"cities","index"),
                Open(v,"cities","full"),Open(v,"economy")})
            {
                string text=panel.Feedback;
                Assert(panel.Succeeded && panel.AuditedActions.Count==0 && text.Contains("EliminationCountdown = 4") &&
                    text.Contains("ControlledSettlements=0") && text.Contains("ControlledCities=0") && text.Contains("OwnArmies=0") &&
                    text.Contains("occupation=2") && text.Contains("confirmed visible center=1") &&
                    text.Contains("Amber") && text.Contains("(0,0)") && text.Contains("original E3 | occupied by E0") &&
                    !text.Contains("cityId=923") && !text.Contains("WarOccupiedCitiesStillCounted"),text);
            }
            Assert(!Open(v,"cities","923").Succeeded && !Open(v,"cities","923:queue").Succeeded &&
                !Open(v,"cities","index",seat:2).Succeeded && !Open(v,"empire",turn:357).Succeeded,
                "An observation became a city action or crossed the session.");
            string prompt=Batch2Prompt(v);
            Assert(prompt.Contains("EliminationCountdown = 4") && prompt.Contains("OwnArmies=0") &&
                !prompt.Contains("yields are genuinely 0.0/t"),"The summary diverged from the panels.");
        });

        Run("Elimination follows the native countdown including active zero, inactive minus one and missing UI",()=>
        {
            var v=Occupied();v.Meta.EliminationCountdown=0;
            Assert(Open(v,"empire").Feedback.Contains("[ELIMINATION COUNTDOWN ACTIVE]") &&
                Open(v,"cities").Feedback.Contains("EliminationCountdown = 0"),"Zero silently disabled the countdown.");
            v.Meta.EliminationCountdown=-1;v.Meta.IsEliminationCountdownActive=false;
            Assert(!Open(v,"cities").Feedback.Contains("COUNTDOWN ACTIVE") &&
                Open(v,"empire").Feedback.Contains("EliminationCountdown = inactive"),"Inactive timer.");
            v.Meta.IsAlive=false;
            Assert(Open(v,"empire").Feedback.Contains("[EMPIRE ELIMINATED]") &&
                Open(v,"cities").Feedback.Contains("EliminationCountdown = inactive") &&
                !Batch2Prompt(v).Contains("EliminationCountdown=0"),"Elimination fabricated countdown zero.");
            v.Meta.IsAlive=true;v.Meta.EliminationCountdown=null;v.Economy.CityCounts=null;
            v.Map.VisibleOccupiedCities=null;
            var missing=Open(v,"cities").Feedback;
            Assert(missing.Contains("EliminationCountdown = unknown") && missing.Contains("OwnArmies=unknown") &&
                missing.Contains("ControlledSettlements=unknown") && !missing.Contains("occupation=9") &&
                !missing.Contains("Amber") && !missing.Contains("[0 Controlled Settlements]"),missing);
        });

        Run("A count survives a hex-free read without reusing hidden map detail",()=>
        {
            var full=Occupied();
            var compact=Occupied();
            compact.Economy=full.Economy;
            compact.Map=new MapVisionState{HexTilesIncluded=false};
            Assert(CityControlVisibility.Safe(compact) && CityControlVisibility.Safe(full) &&
                full.Map.VisibleOccupiedCities.Count==1 && compact.Map.VisibleOccupiedCities==null &&
                compact.Economy.CityCounts.OccupiedCityCount==2,"Lost counts or mutated the full snapshot.");
            Assert(Open(compact,"empire").Feedback.Contains("VisibleOccupiedCenterTiles=unknown") &&
                Open(full,"empire").Feedback.Contains("VisibleOccupiedCenterTiles=[0]"),
                "Lightweight and visible center readings became indistinguishable.");
            compact.Map.VisibleOccupiedCities=[];
            Assert(!CityControlVisibility.Safe(compact),"No map was mistaken for zero visible cities.");
            full.Economy.CityCounts=null!;
            Assert(!CityControlVisibility.Safe(full),"City locations were usable without a count observation.");
        });
        Run("Occupied centers need the current frame, visible center, original seat and known controlling major",()=>
        {
            void Reject(Action<EmpireCompleteHumanView,EmpireCityCountsDto,OccupiedCityObservationDto> change)
            {
                var v=Occupied();var c=v.Economy.CityCounts;
                change(v,c,v.Map.VisibleOccupiedCities.Single());
                Assert(!CityControlVisibility.Safe(v) && !Open(v,"cities").Succeeded &&
                    !EnginePanelInspector.SettlementIndex(v).Contains("Amber"),"A stale or hidden city was identified.");
                try { PlayerViewBoundary.Check(v,3,v.Meta.GameId,356);throw new Exception("Unsafe observation accepted."); }
                catch(InvalidDataException) { }
            }
            Reject((_,c,_)=>c.ViewerEmpireIndex=0);
            Reject((_,c,_)=>c.SandboxFrame++);
            Reject((_,c,_)=>c.Turn--);
            Reject((_,c,_)=>c.ArmyCount=-1);
            Reject((_,c,_)=>c.OccupiedCityCount=0);
            Reject((v,_,r)=>v.Map.VisibleOccupiedCities.Add(r));
            Reject((_,_,r)=>r.SettlementGuid=924);
            Reject((_,_,r)=>r.OriginalEmpireIndex=0);
            Reject((_,_,r)=>r.ControllerEmpireIndex=3);
            Reject((_,_,r)=>r.CenterTileIndex=1);
            Reject((_,_,r)=>r.IsCaptured=false);
            Reject((_,_,r)=>r.IsCaptured=null);
            Reject((v,_,_)=>v.Meta.KnownFameStandings.RemoveAll(x=>x.EmpireIndex==0));
            Reject((v,_,_)=>v.Map.HexTilesIncluded=false);
            Reject((v,_,_)=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged");
            Reject((v,_,_)=>v.Map.ExploredHexTiles[0].VisibilityState="Detected");
            Reject((v,_,_)=>v.Map.ExploredHexTiles[0].Column=1);
            Reject((v,_,_)=>v.Map.ExploredHexTiles[0].TerritoryIndex=7);
            Reject((v,_,_)=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=2);
            Reject((v,_,_)=>v.Map.ExploredTerritories[0].SettlementStatus="Camp");
            Reject((v,_,_)=>v.Settlements.Add(new(){SettlementGuid=923,TileIndex=0}));
        });

        Run("Occupation, home control, foreign captures and annexation are distinct observations",()=>
        {
            var v=Occupied();var c=v.Economy.CityCounts;
            v.Map.VisibleOccupiedCities.Clear();
            var unseen=Open(v,"cities").Feedback;
            Assert(unseen.Contains("occupation=2") && unseen.Contains("VisibleOccupiedCenterTiles=[]") && unseen.Contains("confirmed visible center=0") && !unseen.Contains("Amber"),
                "City positions inferred from a counter.");
            c.OccupiedCityCount=0;c.CityCount=1;c.CapturedCityCount=1;c.SettlementCount=2;c.ArmyCount=4;
            v.Meta.EliminationCountdown=-1;v.Meta.IsEliminationCountdownActive=false;
            v.Settlements.Add(new(){SettlementGuid=18,Status="City",TileIndex=1,OriginalEmpireIndex=0,CityFlags="Captured"});
            var captured=Open(v,"cities").Feedback;
            Assert(captured.Contains("ControlledCities=1") && captured.Contains("ControlledSettlements=2") &&
                captured.Contains("OwnArmies=4") && captured.Contains("Foreign cities captured by you=1") &&
                captured.Contains("Captured city") && !captured.Contains("Amber") &&
                !captured.Contains("COUNTDOWN ACTIVE"),captured);
            v.Settlements[0].CityFlags="None";c.CapturedCityCount=0;c.CityCount=2;
            var annexed=Open(v,"cities").Feedback;
            Assert(!annexed.Contains("Captured city") && !annexed.Contains("occupied by E") &&
                annexed.Contains("ControlledCities=2"),"A past original owner was treated as current occupation.");
        });
    }
}
