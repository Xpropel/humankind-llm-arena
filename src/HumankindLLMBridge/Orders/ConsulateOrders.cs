using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto SendConsulateChoice(int me,int turn,string id,string kind,Dictionary<string,string> p)
        {
            if (ConsulateFacts.Expansion() != true)
                return Fail(id,kind,"DiplomacyExpansionInactive: "+kind+" requires DiplomacyExpansionPack (DLC6).");
            var v=SnapshotSyncHook.GetEmpireHumanView(me,true,true);
            const string stale="The option is unavailable or has changed. Review the current diplomacy panel.";
            if (v?.Meta.EmpireIndex!=me || v.Meta.Turn!=turn || !p.TryGetValue("review",out var expected) ||
                string.IsNullOrEmpty(expected) || ConsulateBinding.Review(v,kind,p)!=expected)
                return Fail(id,kind,stale);

            bool Live()
            {
                if (!SnapshotSyncHook.MatchesLoad(v.Meta.LoadId))return false;
                return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
                {
                    if (AISnapshots.Game?.Turn!=turn || ConsulateFacts.Expansion()!=true)return false;
                    var actor=FindMajorEmpire(me);
                    if (actor==null || !actor.IsAlive || actor.EmpireIndex!=me)return false;
                    var current=new EmpireCompleteHumanView{Meta=v.Meta,Map=v.Map};
                    var d=current.Diplomacy;
                    d.ExpansionActive=true;
                    d.HasConsulate=actor.HasConsulate;
                    if (v.Diplomacy!=null && v.Diplomacy.KnownMinorFactions!=null)
                        d.KnownMinorFactions.AddRange(v.Diplomacy.KnownMinorFactions);
                    if (kind=="demilitarize_territory")
                    {
                        int region=RequireInt(p,"territoryIndex");
                        var t=v.Map.ExploredTerritories.Find(x=>x.TerritoryIndex==region);
                        if (t==null || !ConsulateBinding.CanSee(v,t))return false;
                        var land=AISnapshots.World?.Territories;
                        if (land==null || region<0 || region>=land.Length || land[region]==null ||
                            land[region].Settlement?.Empire==null || land[region].Settlement.Empire.EmpireIndex!=t.OwnerEmpireIndex)return false;
                        if (WorldL1Pools.TryGetTerritoryInfo(region, out var l1Terr, out _) &&
                            l1Terr.TerritoryIndex==region && l1Terr.EmpireIndex!=t.OwnerEmpireIndex)return false;
                        if (t.OwnerEmpireIndex!=me && (t.AdminCenterTileIndex>=0?
                            !AISnapshots.Game.IsPositionVisibleFor(t.AdminCenterTileIndex,me):
                            v.Map.ExploredHexTiles.Any(h=>h.TerritoryIndex==region && !AISnapshots.Game.IsPositionVisibleFor(h.TileIndex,me))))
                            return false;
                        d.Demilitarization=ConsulateFacts.Zones(current,actor);
                        return ConsulateBinding.Review(current,kind,p)==expected;
                    }
                    int peer=RequireInt(p,"otherEmpireIndex");
                    if (actor.EmbassiesByEmpireIndex==null || peer<0 || peer>=actor.EmbassiesByEmpireIndex.Length)return false;
                    var source=actor.EmbassiesByEmpireIndex[peer];
                    if (source?.Relation==null || !source.IsKnown || source.OwnerEmpireIndex!=me ||
                        source.OtherEmpireIndex!=peer || source.OtherEmpire?.EmpireIndex!=peer || !source.OtherEmpire.IsAlive)return false;
                    var rel=new MajorDiplomaticRelationDto{OtherEmpireIndex=peer,OtherIsAlive=source.OtherEmpire.IsAlive,
                        MyLeverageStock=NativeValue.Price(source.LeverageActionPointStock),
                        MyLeverageStockExact=NativeValue.ExactPrice(source.LeverageActionPointStock)};
                    d.MajorRelations.Add(rel);
                    if (kind=="leverage_action")
                    {
                        DiplomacyRelationFacts.FillViewerEmbassyFacts(rel,source,turn,d.ExpansionActive);
                        if (p.TryGetValue("action",out var button) && button=="LeverageEnforceDemands" &&
                            !CompleteHumanStateExtractor.AppendMajorDemandsForViewer(d.Demands,actor,peer,v,
                            WorldL1Pools.TryGetTerritoryInfo(0, out _, out bool l1TerrReady) || l1TerrReady
                                ? null
                                : Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData))return false;
                    }
                    else
                    {
                        rel.IsFullyKnown=DiplomacyRelationFacts.FullyKnown(source);
                        rel.DiplomaticState=source.CurrentState.ToString();
                        ConsulateFacts.Agreements(current,rel,source);
                    }
                    return ConsulateBinding.Review(current,kind,p)==expected;
                }, out bool ok) && ok;
            }

            Order order;
            if (kind=="consulate_agreement")
                order=new OrderMakeConsulatAgreementAction{OtherEmpireIndex=RequireInt(p,"otherEmpireIndex"),
                    Action=ParseEnumRequired<ConsulatAgreementAction>(RequireString(p,"action")),
                    Agreement=ParseEnumRequired<DiplomaticConsulatAgreement>(RequireString(p,"agreement"))};
            else if (kind=="leverage_action")
                order=new OrderUseLeverageAction{OtherEmpireIndex=checked((byte)RequireInt(p,"otherEmpireIndex")),
                    Action=ParseEnumRequired<DiplomaticConsulatAction>(RequireString(p,"action"))};
            else
                order=new OrderDemilitarizeTerritory{TerritoryIndex=RequireInt(p,"territoryIndex")};
            var sent=PostAndWaitOrder(me,id,kind,order,stillCurrent:Live);

            return sent;
        }
    }
}
