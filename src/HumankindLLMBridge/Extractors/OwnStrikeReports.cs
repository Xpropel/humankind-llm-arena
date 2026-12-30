using System;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ReadOwnStrikeReports(EmpireCompleteHumanView view, int me,
            Amplitude.Mercury.Interop.AI.GameSnapshot game, int size)
        {
            if (me<0 || game==null || game.Turn!=view.Meta.Turn || me!=view.Meta.EmpireIndex)return;
            foreach (var entry in SandboxAccess.ReadPendingReports(me,game.Turn))
            {
                view.Military.ReportAcknowledgements.Add(entry.Row);
                // Use the very same finalized row as the pending key. An affected
                // seat can acknowledge a hidden event without learning its location.
                if (!entry.Aftermath.HasValue || !entry.Row.TileIndex.HasValue ||
                    entry.Row.TileIndex.Value<0 || entry.Row.TileIndex.Value>=size)continue;
                var row=entry.Aftermath.Value;
                try
                {
                    if (!row.IsEmpireConcerned(me)) continue;
                    bool isOwnStrike = row.StrikerEmpireIndex == me;
                    var report = new OwnStrikeReport { SourceReportId=entry.Row.ReportId,Viewer=me,TileIndex=row.TileIndex,
                        AsInitiator=isOwnStrike,Action=row.BombardmentType.ToString() };
                    if (!FieldIdentity.ReportAction(report.Action)) continue;
                    ulong strikerColGuid = (ulong)row.StrikerUnitCollectionInfo.EntityGUID;
                    if (isOwnStrike)
                    {
                        var source = row.StrikerUnitCollectionInfo;
                        if (source.EmpireIndex == me && source.EntityGUID != 0 && source.UnitCount > 0 &&
                            source.Units != null && source.UnitCount <= source.Units.Length)
                        {
                            for (int k=0;k<source.UnitCount;k++)
                            {
                                ulong uid=source.Units[k].EntityGUID;
                                if (uid==0 || report.OwnUnitIds.Contains(uid))break;
                                report.OwnUnitIds.Add(uid);
                            }
                            if (report.OwnUnitIds.Count==source.UnitCount)report.OwnFormation=source.EntityGUID;
                            else report.OwnUnitIds.Clear();
                        }
                        report.OwnAirLosses=row.StrikerDeadAirUnitsFromDogfightCount;
                        report.OwnWarSupportGain=NativeValue.Number(row.StrikerDiplomaticWarSupportGain);
                        report.OwnWarSupportGainExact=NativeValue.Exact(row.StrikerDiplomaticWarSupportGain);
                        report.WasInDogfight=source.EmpireIndex==me ? (bool?)source.WasInDogfight : null;
                        report.OwnHealthLostExact=NativeValue.Exact(row.StrikerTotalHealthLost);
                        report.OwnCombatStrengthLostExact=NativeValue.Exact(row.StrikerTotalCombatStrengthLost);
                        if (FieldIdentity.SafeReport(report,me))view.Military.OwnStrikeReports.Add(report);
                        // FinalizeAftermathInfo always creates an AftermathPerEmpire entry for
                        // StrikerEmpireIndex containing StrikerUnitCollectionInfo and StrikerDiplomaticWarSupportGain.
                        // Emit a second AsInitiator=false row only when genuine self-target collateral occurred.
                        report=new OwnStrikeReport{SourceReportId=entry.Row.ReportId,Viewer=me,TileIndex=row.TileIndex,
                            AsInitiator=false,Action=row.BombardmentType.ToString()};
                    }
                    {
                        if (!row.TryGetIndexOfAftermathPerTargetEmpire(me,out int j) ||
                            j<0 || j>=row.AftermathPerEmpireCount || row.AftermathPerEmpire==null ||
                            j>=row.AftermathPerEmpire.Length) continue;
                        var mine=row.AftermathPerEmpire[j];
                        if (mine.TargetEmpireIndex!=me) continue;
                        if (isOwnStrike && !HasSelfTargetDamage(mine, me, strikerColGuid)) continue;
                        report.OwnAirLosses=mine.TargetDeadAirUnitsFromBombardmentCount+mine.TargetDeadAirUnitsFromDogFightCount;
                        report.OwnLandLosses=mine.TargetDeadLandUnitsCount;
                        report.OwnNavalLosses=mine.TargetDeadNavalUnitsCount;
                        report.OwnDistrictLosses=mine.TargetLostDistrictsCount;
                        if (isOwnStrike)
                        {
                            // Subtract the striker credit unconditionally added by FinalizeAftermathInfo
                            // so genuine self-target rows never double-report StrikerDiplomaticWarSupportGain.
                            decimal? totalWs = NativeValue.Exact(mine.TargetDiplomaticWarSupportGain);
                            decimal? strikerWs = NativeValue.Exact(row.StrikerDiplomaticWarSupportGain);
                            if (totalWs.HasValue && strikerWs.HasValue)
                            {
                                decimal targetOnlyWs = totalWs.Value - strikerWs.Value;
                                report.OwnWarSupportGainExact = targetOnlyWs;
                                report.OwnWarSupportGain = (float)targetOnlyWs;
                            }
                        }
                        else
                        {
                            report.OwnWarSupportGain=NativeValue.Number(mine.TargetDiplomaticWarSupportGain);
                            report.OwnWarSupportGainExact=NativeValue.Exact(mine.TargetDiplomaticWarSupportGain);
                        }
                        if (mine.Collections!=null && mine.CollectionCount>=0 && mine.CollectionCount<=mine.Collections.Length)
                        {
                            bool dogfight=false;
                            bool matched=mine.CollectionCount==0;
                            int nonStrikerCount=0;
                            for (int c=0;c<mine.CollectionCount;c++)
                            {
                                var col=mine.Collections[c];
                                if (isOwnStrike && strikerColGuid!=0UL && (ulong)col.EntityGUID==strikerColGuid) continue;
                                nonStrikerCount++;
                                if (col.EmpireIndex!=me)continue;
                                matched=true;
                                if (col.WasInDogfight){dogfight=true;break;}
                            }
                            if (isOwnStrike && nonStrikerCount==0) matched=true;
                            if (matched)report.WasInDogfight=dogfight;
                        }
                        decimal? hpBefore=NativeValue.Exact(mine.TargetHealthBefore);
                        decimal? hpAfter=NativeValue.Exact(mine.TargetHealthAfter);
                        if (hpBefore.HasValue && hpAfter.HasValue)
                            report.OwnHealthLostExact=hpBefore.Value-hpAfter.Value;
                        report.OwnCombatStrengthLostExact=NativeValue.Exact(mine.TargetLostCombatStrength);
                        report.OwnLostCitiesCount=mine.TargetLostCitiesCount>=0 ? (int?)mine.TargetLostCitiesCount : null;
                        report.OwnLostTerritoriesCount=mine.TargetLostTerritoriesCount>=0 ? (int?)mine.TargetLostTerritoriesCount : null;
                        report.OwnLostTradeRoadsCount=mine.TargetLostTradeRoadsCount>=0 ? (int?)mine.TargetLostTradeRoadsCount : null;
                    }
                    if (FieldIdentity.SafeReport(report,me)) view.Military.OwnStrikeReports.Add(report);
                }
                catch { CaptureDiagnostics.Unavailable(); /* A transitioning report is not evidence. */ }
            }
        }

        private static bool HasSelfTargetDamage(
            Amplitude.Mercury.Interop.BombardmentAftermathEmpireInfo mine,
            int me,
            ulong strikerCollectionGuid)
        {
            if ((NativeValue.Present(mine.TargetHealthBefore) && mine.TargetHealthBefore.Raw > 0) ||
                (NativeValue.Present(mine.TargetLostCombatStrength) && mine.TargetLostCombatStrength.Raw > 0) ||
                mine.TargetDeadLandUnitsCount > 0 ||
                mine.TargetDeadNavalUnitsCount > 0 ||
                mine.TargetDeadAirUnitsFromDogFightCount > 0 ||
                mine.TargetDeadAirUnitsFromBombardmentCount > 0 ||
                mine.TargetLostDistrictsCount > 0 ||
                mine.TargetLostCitiesCount > 0 ||
                mine.TargetLostTerritoriesCount > 0 ||
                mine.TargetLostTradeRoadsCount > 0 ||
                mine.DistrictCount > 0)
            {
                return true;
            }

            if (mine.Collections != null && mine.CollectionCount > 0 && mine.CollectionCount <= mine.Collections.Length)
            {
                for (int c = 0; c < mine.CollectionCount; c++)
                {
                    var col = mine.Collections[c];
                    if (col.EmpireIndex != me) continue;
                    ulong colGuid = (ulong)col.EntityGUID;
                    if (colGuid != 0UL && colGuid != strikerCollectionGuid)
                        return true;
                }
            }

            return false;
        }
    }
}
