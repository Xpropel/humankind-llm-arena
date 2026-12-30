using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Stationary attacks use an independently visible origin and contact.
    // Never promote a remembered strategic hex to combat sight, or the reverse.
    static bool AtOriginContact(J view,SimulationWitness s,J seat,J battle,J contact,J actor,ContactHistory c,bool after)
    {
        var turn=battle.P("ViewerTurn");var map=view.P("Map");
        decimal own=after?c.ActorAfter:c.ActorBefore,enemy=after?c.After:c.Before;
        if(c.From!=c.Origin || c.From==c.Target || s.Viewer!=c.Viewer || s.Width!=c.Width ||
           s.Width<=0 || s.Height<=0 || (long)s.Width*s.Height>int.MaxValue ||
           seat.I("Seat")!=c.Viewer || !seat.B("IsAlive") || !turn.B("RequireManualBattles") ||
           !HasRows(turn,"BattleSightOnly") || !HasRows(turn,"VisibleArenaTiles") ||
           contact.I("EmpireIndex")!=c.Peer || !contact.B("IsVisibleToViewer") ||
           !FieldFalse(contact,"IsDead") || !FieldFalse(contact,"BattleSightOnly") ||
           contact.P("CombatHealthRatio").D()!=enemy ||
           actor.I("TileIndex")!=c.From || actor.P("HealthRatio").D()!=own)return false;
        var origin=battle.List("BattleUnits").Where(r=>r.I("TileIndex")==c.From ||
            r.P("OwnBattleUnitGuid").Value()==c.Actor).Take(2).ToArray();
        if(after && c.ActorDied){
            // Require the explicit own death line and no conflicting live cursor.
            // Both cells still have to pass all current visibility checks below.
            if(actor.S("BattleUnitState")!="Dead" || !actor.B("IsDead") || own!=0 || origin.Length!=0)return false;
        }else if(actor.S("BattleUnitState")!="Deployed" || origin is not [var badge] ||
           !UniqueKeys(badge) || badge.I("EmpireIndex")!=c.Viewer || badge.S("State")!="Deployed" ||
           badge.I("TileIndex")!=c.From || badge.I("Column")!=c.From%s.Width || badge.I("Row")!=c.From/s.Width ||
           !badge.B("IsVisibleToViewer") || !FieldFalse(badge,"IsDead") || !FieldFalse(badge,"BattleSightOnly") ||
           JoinedNumber(badge.P("OwnBattleUnitGuid"))!=c.Actor || badge.P("CombatHealthRatio").D()!=own)return false;

        foreach(int tile in new[]{c.From,c.Target}){
            if(tile<0 || tile>=(long)s.Width*s.Height || turn.List("VisibleArenaTiles").Count(pos=>pos.D()==tile)!=1 ||
               turn.List("BattleSightOnly").Any(pos=>pos.D()==tile) ||
               map.List("ExploredHexTiles").Where(t=>t.I("TileIndex")==tile).Take(2).ToArray() is not [var hex] ||
               !UniqueKeys(hex) || hex.I("Column")!=tile%s.Width || hex.I("Row")!=tile/s.Width ||
               hex.S("VisibilityState")!="LiveVisible")return false;
            foreach(string field in new[]{"ExploredMask","VisibleMask"}){
                var mask=seat.P(field);
                if(mask.ValueKind!=JsonValueKind.String || !mask.TryGetBytesFromBase64(out var bytes) ||
                   bytes.Length!=((long)s.Width*s.Height+7)/8 || (bytes[tile>>3]&(1<<(tile&7)))==0)return false;
            }
        }
        return true;
    }
}
