using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Only the player's own roster and the new operation can locate this army.
    // A zero in the map field carries no evidence of arrival or of an empty hex.
    static bool RosterAtDistrict(ActionWitness w,string id,int tile,J first,J last,J src,J dst,J op)
    {
        int territory=first.I("TerritoryIndex"),peer=op.I("TargetEmpireIndex");
        string district=first.P("VisibleDistrictGuid").Value();
        // A basic harbour is a non-centre district. An explicit false flag is
        // insufficient without the exact district, two visible water cells and
        // no reported reward values. Keep every roster check.
        bool harbour=op.S("DistrictDefinitionName")=="Extension_Base_Harbour";
        if(harbour && (first.P("IsWater").ValueKind!=JsonValueKind.True ||
            last.P("IsWater").ValueKind!=JsonValueKind.True ||
            new[]{"Science","Food","Money","Fame","Influence","Population"}
                .Any(k=>op.P(k+"RewardReceivedExact").ValueKind!=JsonValueKind.Null)))return false;
        if(!UniqueKeys(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
            !PositiveId(district) || !PositiveId(id) || id==district ||
            territory<0 || peer<0 || peer==w.Seat || w.Primary.S("PathResultStatus")!="Success" ||
            op.S("TargetType")!="District" ||
            op.P("IsAdministrativeCenter").ValueKind!=(harbour?JsonValueKind.False:JsonValueKind.True) ||
            op.I("RemainingTurns")<=0 || op.I("RemainingTurns")!=op.I("InitialDuration") ||
            op.P("TurnCompleted").ValueKind!=JsonValueKind.Null || op.P("ArmyGuid").Value()!=id ||
            op.I("ArmyEmpireIndex")!=w.Seat || op.I("TileIndex")!=tile || op.S("DistrictDefinitionName")=="" ||
            w.Args.S("cursor")!="Ransack" || w.Primary.S("OrderType")!="OrderGoToAndRansack" ||
            w.Before.At("Meta.WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return false;
        if(src.I("TileIndex")==tile || src.S("State")!="Idle" || dst.I("TileIndex")!=tile ||
            dst.S("State")!="Ransacking" || src.P("ArmyGuid").Value()!=id || dst.P("ArmyGuid").Value()!=id ||
            !UniqueKeys(src) || !UniqueKeys(dst) || !UniqueKeys(op))return false;
        foreach(var cell in new[]{first,last}){
            if(!UniqueKeys(cell) || cell.I("TileIndex")!=tile || cell.I("TerritoryIndex")!=territory ||
                cell.S("VisibilityState")!="LiveVisible" || cell.P("VisibleDistrictGuid").Value()!=district ||
                cell.S("DistrictName")!=op.S("DistrictDefinitionName") ||
                cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number ||
                !cell.P("VisibleArmyGuid").TryGetUInt64(out ulong n) || n!=0)return false;
        }
        int majors=w.Before.P("Meta").I("NumberOfMajorEmpires");
        if(majors<=w.Seat || majors<=peer || !PositiveId(w.Before.At("Meta.EmpireGuid").Value()))return false;
        foreach(bool second in new[]{false,true}){
            var v=second?w.After:w.Before;var meta=v.P("Meta");var force=v.P("Military");
            var map=v.P("Map");var actor=second?dst:src;
            if(meta.I("NumberOfMajorEmpires")!=majors || meta.P("EmpireGuid").Value()!=w.Before.At("Meta.EmpireGuid").Value() ||
                meta.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
                meta.P("WorldWrap").ValueKind!=w.Before.At("Meta.WorldWrap").ValueKind ||
                meta.S("BridgeVersion")!="0.6.20" || meta.I("EmpireIndex")!=w.Seat || !meta.B("IsAlive") ||
                actor.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False ||
                actor.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True ||
                !HasRows(force,"VisibleForeignArmies") || !HasRows(force,"ActiveRansacks") ||
                force.List("VisibleForeignArmies").Any(r=>r.I("TileIndex")==tile) ||
                map.List("ExploredHexTiles").Count(c=>c.P("VisibleDistrictGuid").Value()==district)!=1 ||
                map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==territory).ToArray() is not [var area] ||
                !UniqueKeys(area) || area.I("OwnerEmpireIndex")!=peer)return false;
            var occupants=force.List("OwnArmies").Where(z=>z.I("TileIndex")==tile).ToArray();
            var operations=force.List("ActiveRansacks").Where(z=>z.I("TileIndex")==tile).ToArray();
            if(!second && (occupants.Length!=0 || operations.Length!=0) ||
                second && (occupants.Length!=1 || occupants[0].P("ArmyGuid").Value()!=id ||
                    operations.Length!=1 || operations[0].P("ArmyGuid").Value()!=id))return false;
        }
        return true;
    }
}
