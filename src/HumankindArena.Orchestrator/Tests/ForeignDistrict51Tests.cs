using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunForeignDistrict51Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame()
        {
            var v=LateMapExample();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Map.ExploredHexTiles[0].DistrictName="Railway";
            v.LateSocietyEconomy.ExploredTransitLinks[0].TransitKind="Trainline";
            return v;
        }
        run("Foreign51: exact foreign card remains bound to a visible definition and an existing train endpoint",()=>
        {
            var v=Frame();
            var scope=new LateMapVisibility(v);
            var row=v.LateWarTelemetry.DistrictCombatDetails[0];
            bool Valid()=>LateMapVisibility.Scoped(v);
            Assert(Valid() && scope.ForeignDefinition(3,33,1,"Railway") &&
                !scope.ForeignDefinition(3,33,2,"Railway") && !scope.ForeignDefinition(3,33,1,"Other") &&
                scope.Endpoint("Trainline",6,3),"Train station proof was lost or detached.");
            row.FortificationBonusDisplay="6.3";row.FortificationBonusDisplaySource="FixedPointExtension.Format";
            Assert(Valid(),"Authentic display rejected.");
            var b=new StringBuilder();
            LateWarTelemetryPanels.AppendFullLateWarSubView(b,v,v.LateWarTelemetry,"fortifications");
            Assert(b.ToString().Contains("Terrain tooltip FortBonus=6.3 (FixedPointExtension.Format)") &&
                !b.ToString().Contains("District "+(char)96+"33"+(char)96) && b.ToString().Contains("Provides rail"),
                "Public display missing or private identity shown. "+b);
            row.HasTrainStation=null;Assert(!Valid(),"Missing endpoint retained the rail link.");
            row.HasTrainStation=true;v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(!Valid() && !scope.ForeignDefinition(3,33,1,"Railway"),"A foreign contact survived fog.");
        });
        run("Foreign51: an unavailable field never reaches foreign map detail or names a hidden modifier",()=>
        {
            foreach(Action<DistrictCombatDetailDto> inject in new Action<DistrictCombatDetailDto>[] {
                d=>d.FortificationBonusExact=6.329m,d=>d.FortificationHealthRatioExact=1,
                d=>d.FortificationHealthRegenExact=0,d=>d.AntiAirCombatStrengthExact=3,
                d=>d.BombardmentDamageMultiplierExact=1,d=>d.IsHolySite=false,d=>d.InactiveFlags="Hidden",
                d=>d.DistrictStatus="Damaged",d=>d.FortificationBonusDisplay="6.343",
                d=>d.FortificationBonusDisplaySource="Other",d=>d.FortificationBonusDisplay="6.2\nExtra" })
            {
                var v=Frame();var row=v.LateWarTelemetry.DistrictCombatDetails[0];
                row.FortificationBonusDisplay="0";row.FortificationBonusDisplaySource="FixedPointExtension.Format";
                Assert(LateMapVisibility.Scoped(v),"A displayed zero was suppressed.");
                inject(row);
                Assert(!LateMapVisibility.Scoped(v),"A raw or malformed field passed the client boundary.");
                var sb=new StringBuilder();
                LateWarTelemetryPanels.AppendFullLateWarSubView(sb,v,v.LateWarTelemetry,"fortifications");
                Assert(!sb.ToString().Contains("FortBonus="),"Unverified district in the full table.");
            }
            var e=Frame();var own=e.LateWarTelemetry.DistrictCombatDetails[1];
            own.FortificationBonusExact=6.329m;own.AntiAirCombatStrengthExact=32;
            Assert(LateMapVisibility.Scoped(e),"An own measurement was lost.");
            own.FortificationHealthRegenExact=0;Assert(!LateMapVisibility.Scoped(e),"Substituted wall recovery.");
        });
        run("Foreign51: compact summaries do not manufacture default numeric multipliers",()=>
        {
            var data=new LateWarTelemetryDto { DistrictCombatDetails=Enumerable.Range(1,6)
                .Select(i=>new DistrictCombatDetailDto { DistrictGuid=(ulong)i, TileIndex=i,IsOwnedByViewer=true }).ToList() };
            var b=new StringBuilder();
            LateWarTelemetryPanels.AppendCompactLateWarDetails(b,null,data);
            Assert(b.ToString().Contains("6 rows without highlighted readings") &&
                !b.ToString().Contains("BombardMult=1") && !b.ToString().Contains("unfortified"),
                "Unknown fields were described as a known baseline.");
        });
    }
}
