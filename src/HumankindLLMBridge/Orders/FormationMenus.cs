using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        internal static List<EngineFlags> PlayerFlags(ArmyActionFailureFlags flags)
        {
            var p1=NativeFlags.Read(flags.FirstFailureFlags);
            var p2=NativeFlags.Read(flags.SecondFailureFlags);
            return p1==null || p2==null ? null : new List<EngineFlags>{ p1,p2 };
        }
        internal static List<EngineFlags> PlayerFlags(SquadronActionFailureFlags flags)
        {
            var part=NativeFlags.Read(flags);
            return part==null ? null : new List<EngineFlags>{part};
        }

        private static void CheckHiddenForeignInfiltrationTargetsInReach(
            int viewer,
            FormationSelection q,
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView current,
            out bool hiddenArmyInReach,
            out bool hiddenDistrictInReach)
        {
            hiddenArmyInReach = true;
            hiddenDistrictInReach = true;
            if (q == null || before?.Meta == null || current?.Meta == null ||
                !FormationMenuChecks.TryComputeInfiltrationReach(before, q, out int reachBefore) ||
                !FormationMenuChecks.TryComputeInfiltrationReach(current, q, out int reachCurrent))
                return;

            int maxReach = reachBefore > reachCurrent ? reachBefore : reachCurrent;
            int width = current.Meta.WorldWidth;
            bool wrap = current.Meta.WorldWrap;
            if (width <= 0 || current.Meta.WorldHeight <= 0)
                return;

            bool checkedArmy = false;
            bool checkedDistrict = false;
            bool ok = CityRead.Locked(() =>
            {
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game?.MajorEmpires == null || game.VisibilityMap == null || world?.Tiles == null)
                    return false;
                int tileCount = world.Tiles.Length;
                int visLen = game.VisibilityMap.Length;

                for (int e = 0; e < game.MajorEmpires.Length; e++)
                {
                    var emp = game.MajorEmpires[e];
                    if (emp == null || !emp.IsAlive || emp.EmpireIndex == viewer || emp.EmpireIndex < 0)
                        continue;
                    if (FormationMenuChecks.BlocksInfiltrationActions(before, emp.EmpireIndex) &&
                        FormationMenuChecks.BlocksInfiltrationActions(current, emp.EmpireIndex))
                        continue;

                    if (!checkedArmy && emp.Armies != null)
                    {
                        for (int i = 0; i < emp.Armies.Length; i++)
                        {
                            var army = emp.Armies[i];
                            if (army == null || army.IsLocked) continue;
                            int tile = army.TileIndex;
                            if (tile < 0 || tile >= tileCount) continue;
                            if (EmpirePreviewChecks.HexTileDistance(q.Tile, tile, width, wrap) > maxReach) continue;
                            if (tile >= visLen || !game.IsPositionVisibleFor(tile, viewer) ||
                                CompleteHumanStateExtractor.IsArmyInvisibleToViewer(army, viewer))
                            {
                                checkedArmy = true;
                                break;
                            }
                        }
                    }

                    if (!checkedDistrict && emp.Settlements != null)
                    {
                        for (int s = 0; s < emp.Settlements.Length; s++)
                        {
                            var st = emp.Settlements[s];
                            if (st == null) continue;
                            int stTile = st.TileIndex;
                            if (stTile >= 0 && stTile < tileCount &&
                                EmpirePreviewChecks.HexTileDistance(q.Tile, stTile, width, wrap) <= maxReach &&
                                (stTile >= visLen || !game.IsPositionVisibleFor(stTile, viewer)))
                            {
                                checkedDistrict = true;
                                break;
                            }
                            if (st.Districts == null) continue;
                            for (int d = 0; d < st.Districts.Length; d++)
                            {
                                int dTile = st.Districts[d].TileIndex;
                                if (dTile < 0 || dTile >= tileCount) continue;
                                if (EmpirePreviewChecks.HexTileDistance(q.Tile, dTile, width, wrap) > maxReach) continue;
                                if (dTile >= visLen || !game.IsPositionVisibleFor(dTile, viewer))
                                {
                                    checkedDistrict = true;
                                    break;
                                }
                            }
                            if (checkedDistrict) break;
                        }
                    }

                    if (checkedArmy && checkedDistrict) break;
                }
                return true;
            });

            if (ok)
            {
                hiddenArmyInReach = checkedArmy;
                hiddenDistrictInReach = checkedDistrict;
            }
        }

        internal static FormationMenu InspectFormation(int viewer,FormationSelection q)
        {
            var none=new FormationMenu();
            if (q==null || viewer<0 || viewer!=q.Viewer || q.GameId!=SandboxAccess.GameId ||
                !SnapshotSyncHook.MatchesLoad(q.LoadId)) return none;
            var before=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (!q.Matches(before))return none;
            bool OriginalsPresent()=>CompleteHumanStateExtractor.TryOwnCollection(viewer,q.Formation,q.Tile,q.Air,
                out var roster) && roster.Count==q.Units.Length && q.Units.All(roster.ContainsKey);
            var request=new RequestArmyAction();
            if (q.Air) request.SquadronGuid=new SimulationEntityGUID(q.Formation);
            else request.ArmyGuid=new SimulationEntityGUID(q.Formation);
            if (!PlayerRequest.Read(request,q.Turn,q.LoadId,OriginalsPresent))return none;
            var site=SandboxOrderDiagnostics.CurrentSettlementSite(q,before);
            var current=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (!q.Matches(current) || current.Meta.SandboxFrame<before.Meta.SandboxFrame)return none;
            var result=new FormationMenu {Selection=q,Frame=current.Meta.SandboxFrame};
            ulong[] OwnUnits(SimulationEntityGUID[] ids,int count)
            {
                if (count<0 || count>(ids?.Length??0))return null;
                var own=new ulong[count];
                for (int i=0;i<count;i++)
                {
                    own[i]=ids[i];
                    if (own[i]==0 || !q.Units.Contains(own[i]))return null;
                }
                return own.Distinct().Count()==own.Length ? own : null;
            }

            List<FormationTarget> VisibleTargets(int count,SimulationEntityGUID[] ids,int[] positions,
                int flagsLength, Func<int,List<EngineFlags>> flags)
            {
                if (count<0 || count>(positions?.Length??0) || ids!=null && count>ids.Length)return null;
                var visible=new List<FormationTarget>();
                for (int i=0;i<count;i++)
                {
                    ulong? entity=ids!=null && i<ids.Length && (ulong)ids[i]!=0 ? (ulong)ids[i] : (ulong?)null;
                    var t=new FormationTarget{Tile=positions[i],Entity=entity};
                    if (!FormationMenuChecks.Visible(before,t) || !FormationMenuChecks.Visible(current,t))continue;
                    if (i<flagsLength)
                    {
                        t.FailureFlags=flags(i);
                        // Coordinates alone never establish a hidden contact or a concealed failure
                        // when a populated failure-flags slot was redacted as sensitive.
                        if (!entity.HasValue && t.FailureFlags==null)continue;
                    }
                    visible.Add(t);
                }
                return visible;
            }

            void Add(FormationButton b)
            {
                if (b.FailureFlags!=null)b.OwnRestrictions=b.FailureFlags.SelectMany(p=>p.Names).Distinct().ToArray();
                else b.Ready=null;
                result.Buttons.Add(b);
            }
            if (q.Air)
            {
                if (request.SquadronGuid!=q.Formation || request.SquadronActions==null)return none;
                foreach (var a in request.SquadronActions)
                {
                    Add(new FormationButton
                    {
                        Name=a.SquadronAction.ToString(),ActionValue=(int)a.SquadronAction,Ready=a.IsValid,
                        Money=NativeValue.Price(a.InstantMoneyCost),MoneyExact=NativeValue.ExactPrice(a.InstantMoneyCost),
                        FailureFlags=PlayerFlags(a.FailureFlags),AvailableUnits=OwnUnits(a.AvailableUnits,a.AvailableUnitsCount),
                        Targets=VisibleTargets(a.ValidTargetsCount,a.ValidTargets,a.ValidPositions,
                            a.TargetsFailureFlags != null ? a.TargetsFailureFlags.Length : 0, i=>PlayerFlags(a.TargetsFailureFlags[i]))
                    });
                }
            }
            else
            {
                if (request.ArmyGuid!=q.Formation || request.ArmyActions==null)return none;
                bool hasVisibleForeignArmy = FormationMenuChecks.HasVisibleForeignArmy(before) &&
                    FormationMenuChecks.HasVisibleForeignArmy(current) &&
                    FormationMenuChecks.HasVisibleForeignMajorArmyInReach(before, q) &&
                    FormationMenuChecks.HasVisibleForeignMajorArmyInReach(current, q);
                bool hasVisibleForeignDistrict =
                    FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(before, q) &&
                    FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(current, q);
                bool hiddenArmyInReach = false;
                bool hiddenDistrictInReach = false;
                if (hasVisibleForeignArmy || hasVisibleForeignDistrict)
                {
                    CheckHiddenForeignInfiltrationTargetsInReach(
                        viewer, q, before, current, out hiddenArmyInReach, out hiddenDistrictInReach);
                }
                foreach (var a in request.ArmyActions)
                {
                    bool isArmyInfiltration =
                        a.ArmyAction == Amplitude.Mercury.Data.Simulation.ArmyActionType.TrackArmy ||
                        a.ArmyAction == Amplitude.Mercury.Data.Simulation.ArmyActionType.DisorganizeArmy;
                    bool isDistrictInfiltration =
                        a.ArmyAction == Amplitude.Mercury.Data.Simulation.ArmyActionType.WatchCity ||
                        a.ArmyAction == Amplitude.Mercury.Data.Simulation.ArmyActionType.ManipulateCity ||
                        a.ArmyAction == Amplitude.Mercury.Data.Simulation.ArmyActionType.ExploitDistrict ||
                        a.ArmyAction == Amplitude.Mercury.Data.Simulation.ArmyActionType.DisruptDistrict;
                    bool withholdArmySensor = isArmyInfiltration && (!hasVisibleForeignArmy || hiddenArmyInReach);
                    bool withholdDistrictSensor = isDistrictInfiltration && (!hasVisibleForeignDistrict || hiddenDistrictInReach);
                    bool withholdForeignSensor = withholdArmySensor || withholdDistrictSensor;
                    var visibleTargets = withholdForeignSensor
                        ? new List<FormationTarget>()
                        : VisibleTargets(a.TargetsCount, a.TargetsGUIDs, a.TargetsPositions,
                            a.TargetsFailureFlags != null ? a.TargetsFailureFlags.Length : 0, i => PlayerFlags(a.TargetsFailureFlags[i]));
                    bool? ready = withholdForeignSensor ? (bool?)null : (bool?)a.IsValid;
                    if ((isArmyInfiltration || isDistrictInfiltration) && !withholdForeignSensor && a.TargetsCount > 0)
                    {
                        if (visibleTargets == null || visibleTargets.Count != a.TargetsCount)
                        {
                            withholdForeignSensor = true;
                            visibleTargets = new List<FormationTarget>();
                            ready = null;
                        }
                        else
                        {
                            ready = a.IsValid && FormationMenuChecks.HasValidVisibleTarget(visibleTargets);
                        }
                    }
                    var u=a.ActionUnlockInfo;
                    Add(new FormationButton
                    {
                        Name=a.ArmyAction.ToString(),ActionValue=(int)a.ArmyAction,
                        Ready=ready,
                        Money=NativeValue.Price(a.InstantMoneyCost),MoneyExact=NativeValue.ExactPrice(a.InstantMoneyCost),
                        Influence=NativeValue.Price(a.InstantCultureCost),InfluenceExact=NativeValue.ExactPrice(a.InstantCultureCost),
                        UnitCost=NativeValue.Price(a.InstantUnitCost),UnitCostExact=NativeValue.ExactPrice(a.InstantUnitCost),
                        Duration=a.ActionEffectDuration,
                        FailureFlags=withholdForeignSensor ? null : PlayerFlags(a.FailureFlags),
                        NeedUnlock=u.NeedToBeUnlocked,
                        UnlockAction=u.NeedToBeUnlocked ? u.ActionType.ToString() : null,
                        UnlockType=u.NeedToBeUnlocked ? u.UnlockedByDatatableElementType?.Name : null,
                        UnlockName=u.NeedToBeUnlocked ? u.UnlockedByDatatableElementName.ToString() : null,
                        UnlockSubElement=u.NeedToBeUnlocked ? u.UnlockedBySubElementName.ToString() : null,
                        AvailableUnits=OwnUnits(a.AvailableUnitsGUIDs,a.AvailableUnitsCount),
                        Targets=visibleTargets
                    });
                }
            }
            if (site!=null)
            {
                if (!SettlementSiteScope.HasCampButton(result))site.CampPrice=null;
                result.CurrentSettlementSite=site;
                if (!SettlementSiteScope.Bound(result,current))result.CurrentSettlementSite=null;
            }
            return result.Safe(q) && result.InView(before) && result.InView(current)?result:none;
        }
    }
}
