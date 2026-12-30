using System.Text.Json;
using HumankindArena.Contracts;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    [Flags]
    private enum DiagnosticTestFlags : ulong
    {
        None=0,
        NotEnoughMovement=1,
        TargetIsADecoy=2,
        InvisibleArmy=4,
        CannotBombardAnAmbush=8,
        OwnStatus=1UL<<63
    }

    private static void RunSeatDiagnostic17Tests(Action<string,Action> Run)
    {
        const string root="src/HumankindLLMBridge/";
        Run("A rejected ticket and its later validation are distinct even with no mask or an unsigned high bit",()=>
        {
            var reads=new List<OrderValidationReading>
            {
                new(){Source="bool",Accepted=false},
                new(){Source="own unit",OwnUnitId=107,Masks=[NativeFlags.Read(DiagnosticTestFlags.OwnStatus)]},
                new(){Source="zero",Masks=[NativeFlags.Read(DiagnosticTestFlags.None)]}
            };
            var ticket=new GameActionResultDto {ActionId="unchanged",OrderResponse="Invalid",PostOrderResponse="Invalid",
                ValidationStatus="Rechecked",ValidationFrame=742,ValidationReadings=reads};
            var copy=JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(ticket))!;
            var evidence=copy.ValidationReadings;
            Assert(!copy.Succeeded && copy.OrderResponse=="Invalid" && copy.PostOrderResponse=="Invalid" &&
                copy.ValidationFrame==742 && copy.EngineFailureFlags==null && evidence[0].Accepted==false &&
                evidence[0].Masks==null && evidence[1].Accepted==null && evidence[1].OwnUnitId==107 &&
                evidence[1].Masks.Single().MaskHex=="0x8000000000000000" && evidence[2].Masks.Single().MaskHex=="0x0",
                "An absent mask became zero, a native bit was truncated, or a verdict changed the ticket.");
            foreach (var hidden in new[]{DiagnosticTestFlags.TargetIsADecoy,DiagnosticTestFlags.InvisibleArmy,
                DiagnosticTestFlags.CannotBombardAnAmbush})
                Assert(NativeFlags.Read(hidden|DiagnosticTestFlags.OwnStatus)==null,
                    "An identity-bearing flag leaked through the raw mask.");
        });

        Run("Rejection diagnostics repeat only current, actor-bound reads and cannot submit orders or probe new targets",()=>
        {
            var core=V065Code(root+"Orders/OrderExecutorCore.cs").Replace(" ","");
            var main=V065Code(root+"SandboxOrderDiagnostics.cs").Replace(" ","");
            var field=V065Code(root+"SandboxOrderDiagnostics.Field.cs").Replace(" ","");
            var dip=V065Code(root+"SandboxOrderDiagnostics.Diplomacy.cs").Replace(" ","");
            int run=main.IndexOf("MainThreadWork.TryRun(",StringComparison.Ordinal);
            int read=main.IndexOf("ReadReviewed(readings,seat,order,stillCurrent)",StringComparison.Ordinal);
            int stable=main.IndexOf("command.Current()&&AISnapshots.Game.SandboxFrame==start",StringComparison.Ordinal);
            Assert(core.Contains("EnrichFailureOnMainThread(dto,empireIndex,order,command,stillCurrent)") &&
                run>=0 && read>run && stable>read && field.Contains("if(stillCurrent==null||seat<0)return") &&
                field.Contains("if(stillCurrent())ReadReviewedDiplomacy") &&
                field.Contains("TryOwnCollection(seat,id,origin.ToTileIndex(),true,outvarunits)") &&
                field.Contains("selection.Any(uid=>!units.ContainsKey(uid))"),
                "A diagnostic could run outside the original selection or read another formation.");
            foreach(string unsafeRead in new[]{"PostAndTrackOrder","PostAndWaitOrder","PostAndTrackRequest",
                "ValidateOrderFlyTo_ValidateDestination","_TargetsPart","GetStealingTradeTargetFailureFlags",
                "GetInfiltrableDistrictAt","BombardmentHelper","OtherEmbassy","EngineFailureFlags.Clear"})
                Assert(!field.Contains(unsafeRead) && !dip.Contains(unsafeRead),"Unsafe failure enrichment "+unsafeRead);
            foreach (string name in new[]{"FillBombardFailures_ArmyPart","FillBombardFailuresPerUnit",
                "FillAirStrikeFailures_SquadronPart","FillNuclearFailuresPerUnit","FillMissileStrikeFailuresPerUnit",
                "FillAirPatrolFailuresPerUnit","FillFlyFailuresPerUnit","GetCommonArmyInfiltrationFailureFlags",
                "GetStealingTradeFailureFlags","FillUseAirportArmyFailures","OrderFlyTo_ValidateUnitTransfer"})
                Assert(field.Contains(name),"Missing native actor check "+name);
            Assert(dip.Contains("embassy.IsKnown&&embassy.OwnerEmpireIndex==seat") &&
                dip.Contains("embassy.OtherEmpireIndex==other") &&
                dip.Contains("x.Receives==true&&x.Row.EmpireToFill==seat") && dip.Contains("active.Length!=1") &&
                dip.Contains("draft.SurrenderTerritories[region].TerritoryIndex!=region") &&
                dip.Contains("position>=draft.IncludedDemands.Length") && dip.Contains("GetConsulatAgreementFailureFlags") &&
                dip.Contains("ComputeLeverageActionInfos") && dip.Contains("GetDemilitarizeTerritoryActionInfos"),
                "A nonparticipant or ambiguous term could acquire a diplomatic result.");
        });
    }
}
