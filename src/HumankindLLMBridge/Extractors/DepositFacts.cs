using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Interop.AI.Data;
using Amplitude.Mercury.Interop.AI.Entities;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    // Only visible, revealed deposits of the selected empire's own settlement.
    internal static partial class CompleteHumanStateExtractor
    {
        internal static void PopulateDepositDevelopmentOptions(
            SettlementCompleteState dto,
            AISettlement settlement,
            AIEmpire viewerEmpire,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap)
        {
            if (dto == null || settlement?.Territories == null || viewerEmpire == null) return;
            if (worldSnap?.Tiles == null) return;

            var gameSnap = AISnapshots.Game;
            int viewer = viewerEmpire.EmpireIndex;
            if (gameSnap == null || viewer < 0 || settlement.Empire?.EmpireIndex != viewer) return;
            var seenDepositTiles = new HashSet<int>();

            for (int t = 0; t < settlement.Territories.Length; t++)
            {
                var territory = settlement.Territories[t];
                if (territory?.ResourceDeposits == null) continue;

                for (int d = 0; d < territory.ResourceDeposits.Length; d++)
                {
                    var deposit = territory.ResourceDeposits[d];
                    if (deposit.TileIndex < 0 || deposit.TileIndex >= worldSnap.Tiles.Length) continue;
                    if (!IsVisibleCityPlacement(gameSnap, worldSnap, viewer, dto.SettlementGuid,
                        deposit.TileIndex, out int index) ||
                        ((int)territory.TerritoryIndex >= 0 && index != (int)territory.TerritoryIndex)) continue;
                    string rawResourceName = deposit.Resource.ToString();
                    if (!HasResourceAppearedForEmpire(viewerEmpire, rawResourceName)) continue;

                    if (!seenDepositTiles.Add(deposit.TileIndex)) continue;
                    int globalDepositIndex = SeatDeposit(worldSnap,viewerEmpire,deposit.TileIndex,gameSnap.IsPositionVisibleFor(deposit.TileIndex,viewer));
                    if (globalDepositIndex<0 || worldSnap.ResourceDeposits[globalDepositIndex].Resource!=deposit.Resource)continue;

                    var option = BuildDepositDevelopmentOption(
                        dto, settlement, viewerEmpire, worldSnap, deposit, globalDepositIndex);
                    if (option != null) dto.DepositDevelopmentOptions.Add(option);
                }
            }
        }

        private static DepositDevelopmentOptionDto BuildDepositDevelopmentOption(
            SettlementCompleteState settlementDto,
            AISettlement settlement,
            AIEmpire viewerEmpire,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            ResourceDeposit deposit,
            int globalDepositIndex)
        {
            bool known=TryGetResourceDataFlags(deposit.Resource,out bool strategic,out bool luxury);
            string raw=deposit.Resource.ToString();
            var position=worldSnap.Tiles[deposit.TileIndex].WorldPosition;
            var row=new DepositDevelopmentOptionDto
            {
                DepositIndex=globalDepositIndex,
                TileIndex=deposit.TileIndex,
                Column=position.Column,
                Row=position.Row,
                TerritoryIndex=worldSnap.TileInfo[deposit.TileIndex].TerritoryIndex,
                ResourceName=raw,
                NormalizedResourceId=NormalizeInternalResourceId(deposit.Resource),
                LocalizedResourceName=LocalizationResolver.LocalizeKey(raw,raw),
                IsStrategic=known?(bool?)strategic:null
            };
            if (SandboxLegalityAccess.TryGetResourceExtractionUnlocked(viewerEmpire.EmpireIndex,deposit.Resource,out var unlocked))
                row.ExtractionUnlocked=unlocked;
            if (!SandboxLegalityAccess.TryGetExtractorDefinitionName(deposit.Resource,known&&luxury,out var name))
            {
                return row;
            }
            row.ExtractorDefinitionName=name;
            row.ExtractorLocalizedName=LocalizationResolver.LocalizeConstructible(new StaticString(name));
            row.AlreadyExtracted=ReadVisibleExtractor(row.TileIndex,viewerEmpire.EmpireIndex,settlementDto.SettlementGuid);
            int selected = -1;
            int? provider = null;
            var options = settlement.AvailableConstructions;
            if (options != null)
            {
                int count = 0;
                for (int i = 0; i < options.Length; i++)
                {
                    if (options[i].ConstructibleDefinition == null ||
                        options[i].ConstructibleDefinition.Name.ToString() != name) continue;
                    selected = i;
                    count++;
                }
                row.CatalogMatchCount = count;
                row.IsInSettlementCatalog = count > 0;
                if (count == 1) provider = options[selected].ProviderEmpireIndex;
            }
            SandboxLegalityAccess.ReadDepositPurchases(viewerEmpire.EmpireIndex, settlementDto.SettlementGuid,
                row, provider, out bool conflict);
            if (!conflict && provider.HasValue)
            {
                var ac = options[selected];
                row.IsAvailable = ac.IsAvailable;
                row.FailureFlags = NativeFlags.Describe(ac.FailureFlags);
                row.FullFailureFlags = NativeFlags.Describe(ac.FullFailureFlags);
                row.FailureMask = NativeFlags.Read(ac.FailureFlags);
                row.FullFailureMask = NativeFlags.Read(ac.FullFailureFlags);
                row.InfluenceInstantCost = row.InfluenceInstantCost ?? NativeValue.Price(ac.InfluenceInstantCost);
                row.InfluenceBuyoutCost = row.InfluenceBuyoutCost ?? NativeValue.Price(ac.BuyoutWithInfluenceCost);
                row.MoneyInstantCost = row.MoneyInstantCost ?? NativeValue.Price(ac.MoneyInstantCost);
                row.MoneyBuyoutCost = row.MoneyBuyoutCost ?? NativeValue.Price(ac.BuyoutWithMoneyCost);
            }
            if (row.CanBuyWithMoney.HasValue || row.CanBuyWithInfluence.HasValue || row.CanBuyWithPopulation.HasValue)
            {
                var definition = provider.HasValue && !conflict ? options[selected].ConstructibleDefinition : null;
                SandboxLegalityAccess.BindDepositChannels(viewerEmpire.EmpireIndex, settlementDto.SettlementGuid,
                    row, definition, conflict);
            }
            return row;
        }
    }
}
