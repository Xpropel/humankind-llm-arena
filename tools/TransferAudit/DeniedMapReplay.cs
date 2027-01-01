using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

// Reconstruct only an input-visible, unoccupied, non-adjacent move whose ordinary
// path was withheld. No conclusion about a blocker, permission, traversal or combat.
internal sealed partial class Trial
{
    const string DeniedMapIntro=" Current map observations: ";
    const string DeniedMapStop=" maxTurns sets the search horizon. Border flags alone do not explain this result. ";
    static string DeniedRange(string id)=>DeniedMapStop+
        $"Read-only movement check for this turn: view_panel(tab=\"military\", targetId=\"range:{id}:1\"). Visible stops alone cannot confirm a route or attack.";

    // Do not let an entirely stripped selector fall back to the looser historical
    // live-map prefix when these inputs should have generated a selector.
    static bool ReviewedMapDenial(J v,J actor,int tile,J args,J p,string text)
    {
        if(HasPlainMoveGuide(text) && (text.Contains(DeniedMapIntro,StringComparison.Ordinal) ||
            text.Contains(DeniedMapStop,StringComparison.Ordinal)))return true;
        if(v.At("Meta.BridgeVersion").Value()!="0.6.20" || !WholeObject(args,4) || !WholeObject(p,3) ||
           actor.S("State")!="Idle" || !actor.P("OwnCondition").B("OwnRosterVerified") ||
           actor.P("IsRetreating").ValueKind!=JsonValueKind.False || actor.P("GoToDestinationTileIndex").Known() ||
           actor.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False)return false;
        var m=v.P("Map");
        var ends=m.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile || x.I("TileIndex")==actor.I("TileIndex")).ToArray();
        if(ends.Length!=2 || ends.Any(x=>x.S("VisibilityState")!="LiveVisible") ||
           ends.Count(x=>x.I("TileIndex")==tile && x.P("VisibleArmyGuid").D()==0)!=1 ||
           !ends.Any(x=>x.I("TileIndex")==actor.I("TileIndex") && x.P("VisibleArmyGuid").Value()==actor.P("ArmyGuid").Value()))return false;
        return ends.Any(hex=>m.List("ExploredTerritories").Any(t=>
            t.I("TerritoryIndex")==hex.I("TerritoryIndex") && t.I("OwnerEmpireIndex")>=0 &&
            t.I("OwnerEmpireIndex")!=v.P("Meta").I("EmpireIndex") && v.P("Diplomacy").List("MajorRelations")
                .Any(r=>r.I("OtherEmpireIndex")==t.I("OwnerEmpireIndex") && r.P("ViewerAccess").Known())));
    }

    static bool RefusedMapFacts(J v,J actor,J origin,J dest,bool modern,out string detail)
    {
        detail="";
        int seat=v.P("Meta").I("EmpireIndex"),tile=dest.I("TileIndex"),from=origin.I("TileIndex");
        var map=v.P("Map");var army=v.P("Military");var diplomacy=v.P("Diplomacy");var condition=actor.P("OwnCondition");
        var foreign=army.List("VisibleForeignArmies").ToArray();
        if(!HasRows(map,"ExploredTerritories") || !HasRows(diplomacy,"MajorRelations") ||
           !HasRows(army,"ActiveBattles") || !HasRows(origin,"Neighbors") ||
           !IsReadyFlag(actor,"IsTrespassing") || !IsReadyFlag(condition,"CanTrespass") ||
           !IsReadyFlag(condition,"TrespassingDemilitarized") || !IsReadyFlag(dest,"IsWater") ||
           !IsReadyFlag(actor,"CanMoveOnWater") || dest.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number ||
           dest.P("VisibleArmyGuid").GetRawText()!="0" ||
           dest.P("NodeFlags").ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(dest.S("NodeFlags")) ||
           foreign.Any(z=>z.I("TileIndex")==tile) ||
           origin.I("TerritoryIndex")<0 || dest.I("TerritoryIndex")<0 ||
           new[]{origin,dest}.Any(x=>x.P("DistrictName").ValueKind is not (JsonValueKind.Null or JsonValueKind.String)))return false;

        // The narrow replay excludes any adjacent note. Don't guess at masked
        // contacts or re-use a later map when a neighbouring cell could contribute.
        var edges=origin.List("Neighbors").ToArray();
        if(edges.Length==0 || edges.Any(n=>n.P("TileIndex").D()==null || n.I("TileIndex")==tile ||
           n.I("TileIndex")==from || n.I("TileIndex")>=0 && foreign.Any(x=>x.I("TileIndex")==n.I("TileIndex"))))return false;
        var destination=new List<string>();var actorNotes=new List<string>();var source=new List<string>();
        string id=actor.P("ArmyGuid").Value(),name=dest.S("DistrictName");
        if(new[]{"ClimbWall","CannotClimbFortification","CannotCrossHostileFortifications"}.Any(
           s=>dest.S("NodeFlags").Contains(s,StringComparison.OrdinalIgnoreCase)))return false;
        if(!HasRows(v,"Settlements") || v.List("Settlements").Any(s=>!HasRows(s,"Districts")) ||
           name!="" && !name.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c)))return false;
        var local=v.List("Settlements").SelectMany(s=>s.List("Districts")).Where(d=>d.I("TileIndex")==tile).Take(2).ToArray();
        var fort=army.List("ActiveBattles").Where(b=>b.P("ViewerTurn").List("VisibleFortifications").Any(f=>f.I("TileIndex")==tile)).ToArray();
        var defence=new List<string>();
        if(name!="")defence.Add("visible district: "+name);
        if(local is [var site]){
            if(site.I("Column")!=dest.I("Column") || site.I("Row")!=dest.I("Row") ||
               !IsReadyFlag(site,"IsFortified") || name!="" && site.S("DefinitionName")!=name)return false;
            defence.Add($"native IsFortified={site.B("IsFortified")}");
        }else if(local.Length!=0)return false;
        else if(fort is [var wall]){
            if(wall.P("IsFinished").ValueKind!=JsonValueKind.False || wall.At("ViewerTurn.EmpireIndex").D()!=seat ||
               wall.P("ViewerTurn").List("VisibleFortifications").Count(x=>x.I("TileIndex")==tile)!=1)return false;
            defence.Add("visible battle fortification present");
        }else if(fort.Length!=0)return false;
        else if(name!="")
            defence.Add("district wall/fortification state not exposed here"+
                (modern?". A district alone does not confirm a combat target. battle_preview is read-only. attack requests combat":
                    " (ordinary movement may reject walled or main-borough tiles; check attack or battle_preview if hostile)"));
        if(defence.Count>0)destination.Add(string.Join("; ",defence));
        if(dest.B("IsWater") && !actor.B("CanMoveOnWater"))
            destination.Add($"destination is Water and armyId={id} reports CanMoveOnWater=False");
        else if(!dest.B("IsWater") && actor.S("SpawnType")=="Maritime")
            destination.Add($"destination is Land and armyId={id} reports SpawnType=Maritime");

        bool arena=false;
        foreach(var b in army.List("ActiveBattles")){
            var q=b.P("ViewerTurn");string bid=b.P("BattleGuid").Value();
            if(!IsReadyFlag(b,"IsFinished") || b.P("BattleGuid").ValueKind!=JsonValueKind.Number)return false;
            if(b.B("IsFinished") || bid=="0" && q.ValueKind==JsonValueKind.Null)continue;
            if(!PositiveId(bid) || q.I("EmpireIndex")!=seat || b.S("BattleState")=="" || q.S("BattleState")!=b.S("BattleState") ||
               !HasRows(q,"VisibleArenaTiles") || q.List("VisibleArenaTiles").Any(t=>t.D()==null))return false;
            int inside=q.List("VisibleArenaTiles").Count(t=>t.D()==tile);
            if(inside==0)continue;
            if(arena || inside!=1 || !HasRows(q,"VisibleReinforcementEdges") ||
               q.List("VisibleReinforcementEdges").Any(t=>t.D()==null))return false;
            int edgeHits=q.List("VisibleReinforcementEdges").Count(t=>t.D()==tile);
            if(edgeHits>1)return false;
            arena=true;
            string edgeSuffix=edgeHits==1
                ? $" (listed reinforcement perimeter edge of battleId={bid}; map_route may report this edge blocked. Admission is checked separately. If this edge returned PlayerPathUnavailable, do not repeat move_reinforce without a new route. Use army_upkeep(op=reinforce) only if DirectJoin=true)"
                : $" (interior arena tile of battleId={bid}, not a listed reinforcement edge)";
            destination.Add($"destination ({dest.I("Column")},{dest.I("Row")}) is inside a visible active battle arena{edgeSuffix}");
        }

        bool closedBorder=false;
        bool Access(J cell,bool initial,List<string> notes){
            int territory=cell.I("TerritoryIndex");
            if(map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==territory).Take(2).ToArray() is not [var land])return false;
            if(land.P("OwnerEmpireIndex").ValueKind==JsonValueKind.Null)return true;
            if(land.P("OwnerEmpireIndex").ValueKind!=JsonValueKind.Number ||
               !land.P("OwnerEmpireIndex").TryGetInt32(out int owner) || owner< -1)return false;
            if(owner==seat || owner==-1)return true;
            if(owner>=v.P("Meta").I("NumberOfMajorEmpires") ||
               diplomacy.List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==owner).Take(2).ToArray() is not [var peer])return false;
            var access=peer.P("ViewerAccess");
            if(access.I("ViewerEmpireIndex")!=seat || access.I("PartnerEmpireIndex")!=owner ||
               !IsReadyFlag(access,"CanCrossTerritory") || !IsReadyFlag(access,"CanCrossCity"))return false;
            bool can=access.B("CanCrossTerritory");
            string role=initial?"Origin":"Destination";
            string caveat=can?"":initial?
                " (diplomatic border state only; engine checks destination territory and own IsTrespassing/CanTrespass flags — no exit-trap rule)":
                " (diplomatic border state only; own IsTrespassing/CanTrespass flags and EmpireDetectionBits apply for Expansionist trespass)";
            notes.Add($"{role} territory E{owner} ViewerAccess.CanCrossTerritory={can}{caveat}");
            if(!string.IsNullOrWhiteSpace(cell.S("DistrictName")))notes.Add($"{role} ViewerAccess.CanCrossCity={access.B("CanCrossCity")}");
            if(!initial)closedBorder=!can;
            return true;
        }
        var units=actor.List("Units").ToArray();
        if(units.Length>0 && units.All(u=>u.P("MovementRatio").D()==0))
            actorNotes.Add($"armyId={id} reports 0 remaining movement this turn");
        if(origin.I("TerritoryIndex")!=dest.I("TerritoryIndex") && !Access(origin,true,source) ||
           !Access(dest,false,destination))return false;
        if(source.Count>0 || closedBorder)
            actorNotes.Add($"own trespass flags: IsTrespassing={actor.B("IsTrespassing")}, "+
                $"CanTrespass={condition.B("CanTrespass")}, TrespassingDemilitarized={condition.B("TrespassingDemilitarized")}");
        if(destination.Count==0 && actorNotes.Count==0 && source.Count==0)return false;
        if(destination.Count>0)destination[0]="[Destination] "+destination[0];
        if(actorNotes.Count>0)actorNotes[0]="[Actor] "+actorNotes[0];
        if(source.Count>0)source[0]="[Origin context] "+source[0];
        detail=DeniedMapIntro+string.Join("; ",destination.Concat(actorNotes).Concat(source))+".";
        return true;
    }
}
