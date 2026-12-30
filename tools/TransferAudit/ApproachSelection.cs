using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A player can target a visible army by ID. Coordinates, when supplied,
    // must be complete and match the command, map, roster and submitted tile.
    static int SelectedArmyCell(J view,J arg,J p,int viewer)
    {
        int width=view.P("Meta").I("WorldWidth"),height=view.P("Meta").I("WorldHeight");
        string id=p.S("targetGuid");
        if(viewer<0 || view.P("Meta").I("EmpireIndex")!=viewer || width<=0 || height<=0 ||
            (long)width*height>int.MaxValue || !PositiveId(id) || arg.P("targetId").Value()!=id ||
            !view.P("Map").B("HexTilesIncluded") || arg.S("mode")!="move")return -1;
        var contacts=view.P("Military").List("VisibleForeignArmies").Where(c=>c.P("ArmyGuid").Value()==id).ToArray();
        if(contacts is not [var opponent] || opponent.I("OwnerEmpireIndex")<0 || opponent.I("OwnerEmpireIndex")==viewer ||
            opponent.B("IsInvisible") || view.P("Military").List("OwnArmies").Any(x=>x.P("ArmyGuid").Value()==id))return -1;
        int tile=opponent.I("TileIndex");
        if(tile<0 || tile>=(long)width*height || opponent.I("Column")!=tile%width || opponent.I("Row")!=tile/width)return -1;
        bool Has(J row,string property)=>row.P(property).ValueKind!=JsonValueKind.Undefined;
        if(Has(arg,"x") || Has(arg,"y") || Has(p,"tileIndex")){
            if(arg.I("x")!=tile%width || arg.I("y")!=tile/width || p.S("tileIndex")!=tile.ToString())return -1;
        }
        var map=view.P("Map").List("ExploredHexTiles").Where(r=>r.I("TileIndex")==tile || r.P("VisibleArmyGuid").Value()==id).ToArray();
        if(map is not [var h] || h.S("VisibilityState")!="LiveVisible" || h.I("Column")!=tile%width ||
            h.I("Row")!=tile/width || h.P("VisibleArmyGuid").Value()!=id)return -1;
        return tile;
    }

    static string ApproachPath(J ticket)=>ticket.P("PathResultStatus").ValueKind switch{
        JsonValueKind.Undefined or JsonValueKind.Null=>"NotReported",
        JsonValueKind.String when ticket.S("PathResultStatus")==""=>"NotReported",
        JsonValueKind.String when ticket.S("PathResultStatus")=="Success"=>"Match",
        _=>"Mismatch"
    };

    static bool ApproachOptions(J arg,J p){
        if(arg.I("maxTurns")<1 || arg.I("maxTurns").ToString()!=p.S("maxTurns") ||
            arg.P("useInstantResolve").ValueKind!=JsonValueKind.Undefined || p.P("useInstantResolve").ValueKind!=JsonValueKind.Undefined)return false;
        bool Missing(J v,string key)=>v.P(key).ValueKind==JsonValueKind.Undefined;
        const string via="forcedPenultimateTile";
        if((!Missing(arg,via) || !Missing(p,via)) && (arg.I(via)<0 || arg.I(via).ToString()!=p.S(via)))return false;
        foreach(var key in new[]{"acceptFriendlyAtDestination","acceptHostileAtDestination","oneStepBeforeDestinationMustBeStoppable",
            "lastTransitionShouldNotEmbarkOrDisembark","acceptDirectTransition"}){
            if(Missing(arg,key) && Missing(p,key))continue;
            if(arg.P(key).ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !bool.TryParse(p.S(key),out var value) || value!=arg.B(key))return false;
        }
        return true;
    }
}
