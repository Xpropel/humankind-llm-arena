using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Existing player frames only. The receiver of a split is never chosen
// from a tile occupant or a newly appeared army without its exact members.
internal sealed record TransferArmyReading(ulong ArmyGuid,int TileIndex,int UnitsTotalCount,
    bool? OwnRosterVerified,ulong[] Members);

internal sealed record ArmyTransferObservation(TransferArmyReading? Source,TransferArmyReading? Receiver,
    bool? ReceiverListedAtInput)
{
    internal static bool Handles(string action)=>action is "split_army" or "transfer_units";

    private static TransferArmyReading? Read(EmpireCompleteHumanView view,ulong id)
    {
        var a=FieldIdentity.Army(view,id);
        var roster=FormationRoster.Select(view,false,id);
        if (a==null || roster==null || a.UnitsTotalCount!=roster.Units.Length || view.Meta.WorldWidth<=0 ||
            a.Column!=roster.Tile%view.Meta.WorldWidth || a.Row!=roster.Tile/view.Meta.WorldWidth ||
            roster.Units.Any(u=>!ViewerUnitFacts.TryLocate(view,u,out var current,out _) || current!=a) ||
            view.Military.OwnSquadrons?.Any(s=>s!=null && (s.SquadronGuid==id ||
                s.Units?.Any(u=>u?.UnitGuid is ulong key && roster.Units.Contains(key))==true))==true)return null;
        // Preserve the player's actual roster order, including zero tile coordinates.
        return new(id,roster.Tile,a.UnitsTotalCount,a.OwnCondition?.OwnRosterVerified,
            a.Units.Select(u=>u.UnitGuid!.Value).ToArray());
    }

    private static bool Current(EmpireCompleteHumanView v)=>
        v?.Meta is {IsAlive:true,WorldSeed:null,EmpireIndex:>=0,SandboxFrame:>=0} &&
        PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion) && v.UnavailableSections is {Count:0} &&
        v.Military?.OwnArmies?.All(a=>a!=null && a.OwnerEmpireIndex==v.Meta.EmpireIndex && a.ArmyGuid!=0)==true;

    private static bool LiveCell(EmpireCompleteHumanView v,int tile)=>
        v.Map?.HexTilesIncluded==true && v.Map.ExploredHexTiles?.All(h=>h!=null)==true &&
        v.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)==1 && FieldIdentity.Visible(v,tile)!=null;

    internal static ArmyTransferObservation? Select(EmpireCompleteHumanView v,GameActionCommandDto cmd,EmpireCompleteHumanView first)
    {
        if (!Handles(cmd.ActionType) || !Current(first) || !Current(v) || !PlayerViewBoundary.SameFrameScope(first,v) ||
            first.Meta.BridgeVersion!=v.Meta.BridgeVersion || first.Meta.NumberOfMajorEmpires!=v.Meta.NumberOfMajorEmpires ||
            v.Meta.EmpireIndex>=v.Meta.NumberOfMajorEmpires ||
            !ReferenceEquals(first,v) && v.Meta.SandboxFrame<=first.Meta.SandboxFrame ||
            cmd.Parameters is not {Count:3} p || !FieldOperationRules.TryUnits(p.GetValueOrDefault("unitGuids"),out var units))
            return null;
        bool split=cmd.ActionType=="split_army";
        bool Id(string key,out ulong value)=>ulong.TryParse(p.GetValueOrDefault(key),
            NumberStyles.None,CultureInfo.InvariantCulture,out value) && value!=0;
        if(!Id(split?"armyGuid":"sourceArmyGuid",out var source) || Read(first,source) is not {} original ||
            !units.All(original.Members.Contains))return null;
        var current=Read(v,source);
        if(current==null && v.Military.OwnArmies.Any(a=>a.ArmyGuid==source))return null;
        if(!split)
        {
            if(!Id("targetArmyGuid",out var target) || source==target || Read(first,target)==null ||
                Read(v,target) is not {} fixedReceiver)return null;
            return new(current,fixedReceiver,true);
        }
        if(!int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            !LiveCell(first,tile))return null;
        if (ReferenceEquals(first,v) || !LiveCell(v,tile) ||
            !ViewerUnitFacts.TryLocate(v,units[0],out var match,out _) ||
            match.ArmyGuid==source || match.TileIndex!=tile || Read(v,match.ArmyGuid) is not {} receiver ||
            !units.All(receiver.Members.Contains))return new(current,null,null);
        return new(current,receiver,first.Military.OwnArmies.Any(a=>a.ArmyGuid==receiver.ArmyGuid));
    }
}
