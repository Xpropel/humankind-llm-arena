using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

// Synthetic contract inputs exercise the same pure selectors as the native readers.
// No game, save, model, native snapshot or privileged observer endpoint is accessed.
public static partial class SR33CounterfactualFowTests
{
    private sealed record Projection(byte[] Source, EmpireCompleteHumanView View);
    private sealed record Trial(Projection A, Projection B, Projection Control, string[] ForbiddenTokens);
    private static readonly JsonSerializerOptions ProbeOptions = new() { IncludeFields = true, MaxDepth = 128 };
    private static byte[] Encode<T>(T row) => JsonSerializer.SerializeToUtf8Bytes(row, ProbeOptions);
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static Trial Project<T>(Func<bool, bool, T> source, Func<T, EmpireCompleteHumanView> read, params string[] forbidden)
    {
        // Hash the actual rows BEFORE a selector or in-place sanitizer touches them.
        // B differs from A only under fog. C retains B's hidden rows and changes a public input.
        T a = source(false, false), b = source(true, false), control = source(true, true);
        var rawA = Encode(a);
        var rawB = Encode(b);
        var rawControl = Encode(control);
        if (rawA.SequenceEqual(rawB) || rawA.SequenceEqual(rawControl) || rawB.SequenceEqual(rawControl))
            throw new InvalidDataException("Counterfactual sources collapsed before projection.");
        return new(new(rawA, read(a)), new(rawB, read(b)), new(rawControl, read(control)), forbidden);
    }

    private sealed record EmbassyRow(int Slot, int Owner, bool Known, MajorDiplomaticRelationDto Relation);
    private static Trial ForeignWar(int viewer, int peer, int left, int right)
    {
        EmbassyRow[] Source(bool hidden, bool visible)
        {
            var local = MakePeaceRelation(viewer, peer);
            if (visible) local.DiplomaticState = "Alliance";
            var foreign = MakePeaceRelation(left, right);
            if (hidden)
            {
                foreign.DiplomaticState = "War";
                foreign.IsAtWar = true;
                foreign.PendingTreatyPropositions.Add(new() { TreatyType = "EndWar", Title = "SECRET_PACT",
                    PropositionStatus = "Proposed", TurnProposed = TurnNumber,
                    InitiatorEmpireIndex = left, SignerEmpireIndex = right });
            }
            // A real, known diplomatic row for its owner is still the wrong directed pair here.
            return [new(right, left, true, foreign), new(peer, viewer, true, local)];
        }

        EmpireCompleteHumanView Read(EmbassyRow[] table)
        {
            var v = BuildCleanView(viewer, peer, left, right, false);
            v.Diplomacy.MajorRelations.Clear();
            foreach (var item in table)
            {
                var contact = SeatReadProjection.Embassy(v.Meta, viewer, item.Slot, item.Owner,
                    item.Relation.OtherEmpireIndex, item.Known, item.Relation);
                if (contact != null) v.Diplomacy.MajorRelations.Add(contact);
            }
            Assert(v.Diplomacy.MajorRelations.Single().OtherEmpireIndex == peer, "Wrong embassy passed the selector.");
            return v;
        }
        return Project(Source, Read, "SECRET_PACT");
    }

    private sealed record CityRow(int Owner, SettlementCompleteState Settlement);
    private sealed record CityTable(CityRow[] Cities, HexTileCompleteState FogTile, ArmyCompleteState Garrison);
    private static Trial FoggedCity(int viewer, int peer, int left, int right)
    {
        CityTable Source(bool hidden, bool visible)
        {
            var v = BuildCleanView(viewer, peer, left, right, false);
            var own = v.Settlements.Single();
            if (visible) own.Name = "River Capital";
            var city = new SettlementCompleteState { SettlementGuid = FoggedForeignCityGuid, Name = "SECRET_CITY",
                TileIndex = FoggedForeignTile, MilitiaCount = hidden ? 8 : 1, MainTerritoryIndex = 3 };
            if (hidden) city.ConstructionQueue.Add(new() { ConstructionId = 8811, DefinitionName = "SECRET_WONDER" });
            var tile = v.Map.ExploredHexTiles.Single(h => h.TileIndex == FoggedForeignTile);
            tile.DistrictName = hidden ? "SECRET_DISTRICT" : string.Empty;
            tile.MovementCost = hidden ? 1f : 3f;
            tile.VisibleArmyGuid = HiddenForeignArmyGuid;
            var army = new ArmyCompleteState { ArmyGuid = HiddenForeignArmyGuid, OwnerEmpireIndex = peer,
                TileIndex = tile.TileIndex, Column = tile.Column, Row = tile.Row, TerritoryIndex = 3,
                Units = [new() { DefinitionName = hidden ? "SECRET_KNIGHT" : "Unit_Era1_Scout" }] };
            return new([new(peer, city), new(viewer, own)], tile, army);
        }

        EmpireCompleteHumanView Read(CityTable table)
        {
            var v = BuildCleanView(viewer, peer, left, right, false);
            v.Settlements.Clear();
            foreach (var item in table.Cities)
            {
                var row = SeatReadProjection.OwnSettlement(v.Meta, viewer, item.Owner, item.Settlement);
                if (row != null) v.Settlements.Add(row);
            }
            var tile = table.FogTile;
            if (!ViewerMapProjection.CanSeeImprovements(viewer, table.Garrison.OwnerEmpireIndex, tile.VisibilityState == "LiveVisible"))
                ViewerMapProjection.HideUnobservedImprovements(tile, tile.NodeFlags);
            v.Map.ExploredHexTiles[v.Map.ExploredHexTiles.FindIndex(h => h.TileIndex == tile.TileIndex)] = tile;
            v.Military.VisibleForeignArmies.Add(table.Garrison);
            v.Map.ExploredTerritories.Single(t => t.TerritoryIndex == 3).VisibleArmyGuids.Add(table.Garrison.ArmyGuid);
            ViewerArmyProjection.Refresh(v, viewer);
            Assert(v.Settlements.Single().SettlementGuid == OwnCityGuid && v.Military.VisibleForeignArmies.Count == 0 &&
                tile.VisibleArmyGuid == 0 && tile.MovementCost == null && string.IsNullOrEmpty(tile.DistrictName),
                "Fog exposed a private queue, garrison or district.");
            return v;
        }
        return Project(Source, Read, "SECRET_CITY", "SECRET_WONDER", "SECRET_KNIGHT", "SECRET_DISTRICT");
    }

    private static Trial StealthContact(int viewer, int peer, int left, int right)
    {
        ArmyCompleteState[] Source(bool present, bool detected) => !present ? [] :
        [
            new() { ArmyGuid = HiddenForeignArmyGuid, OwnerEmpireIndex = peer, TileIndex = KnownPeerBorderTile,
                Column = KnownPeerBorderTile % WorldWidth, Row = KnownPeerBorderTile / WorldWidth,
                TerritoryIndex = 2, IsInvisible = !detected, StealthValue = 100f, UpkeepExact = 25m,
                ActiveOvertimeAction = "SECRET_STEALTH_RANSACK", UnitsTotalCount = 1,
                Units = [new() { UnitGuid = HiddenForeignUnitGuid, DefinitionName = "Unit_Era1_Scout", Upkeep = 5f }] }
        ];

        EmpireCompleteHumanView Read(ArmyCompleteState[] roster)
        {
            var v = BuildCleanView(viewer, peer, left, right, false);
            foreach (var candidate in roster)
            {
                var cell = v.Map.ExploredHexTiles.Single(h => h.TileIndex == candidate.TileIndex);
                var contact = SeatReadProjection.DetectedArmy(v.Meta, viewer, peer, candidate.OwnerEmpireIndex,
                    cell.VisibilityState == "LiveVisible", candidate.IsInvisible, candidate);
                if (contact == null) continue;
                ForeignArmyDesensitizer.Sanitize(contact);
                v.Military.VisibleForeignArmies.Add(contact);
            }
            ViewerArmyProjection.Refresh(v, viewer);
            return v;
        }
        var result = Project(Source, Read, HiddenForeignArmyGuid.ToString(), "SECRET_STEALTH_RANSACK");
        var visible = result.Control.View.Military.VisibleForeignArmies.Single();
        Assert(result.B.View.Military.VisibleForeignArmies.Count == 0 && visible.ArmyGuid == HiddenForeignArmyGuid &&
            visible.IsInvisible == null && visible.Units.Single().UnitGuid == null && visible.UpkeepExact == null &&
            string.IsNullOrEmpty(visible.ActiveOvertimeAction), "Detection must reveal a sanitized contact only.");
        return result;
    }

    private sealed record Ledger(int EmpireIndex, int Contributors, CivicStateDto[] Civics, EmpireResourceStateDto[] Resources);
    private static Trial ScienceLedger(int viewer, int peer, int left, int right)
    {
        Ledger[] Source(bool hidden, bool visible) =>
        [
            new(left, 0, [new() { DefinitionName = "SECRET_CIVIC", ActiveChoiceName = hidden ? "Authority" : "Liberty" }],
                [new() { Name = "SECRET_IRON", TotalAccessCountExact = hidden ? 12m : 0m }]),
            new(viewer, 1 << (visible ? peer : hidden ? right : left), [], []),
            new(right, 0, [], []), new(peer, 0, [], [])
        ];

        EmpireCompleteHumanView Read(Ledger[] table)
        {
            var v = BuildCleanView(viewer, peer, left, right, false);
            var own = SeatReadProjection.Major(table, viewer, row => row.EmpireIndex)
                ?? throw new InvalidDataException("Viewer ledger unavailable.");
            v.Economy.Resources = own.Resources.ToList();
            v.CultureAndCivics.Civics = own.Civics.ToList();
            var tech = v.Technology.AllTechnologies.Single();
            tech.AnonymousResearchContributors = ResearchVisibility.Project(v.Meta, own.EmpireIndex, tech.DefinitionName,
                own.Contributors, out int? publicMask);
            tech.OtherEmpireContributingFlag = publicMask;
            return v;
        }
        var result = Project(Source, Read, "SECRET_CIVIC", "SECRET_IRON");
        Assert(result.B.View.Technology.AllTechnologies.Single().AnonymousResearchContributors?.HasUnidentifiedContributor == true &&
            result.Control.View.Technology.AllTechnologies.Single().OtherEmpireContributingFlag == (1 << peer),
            "Masked and identified research contributions must use different projections.");
        return result;
    }

    private sealed record CacheRows(EmpireCompleteHumanView Player, EmpireCompleteHumanView? LastObserver,
        SpectatorGodViewDto? GodView);
    private static Trial ObserverCache(int viewer, int peer, int left, int right)
    {
        CacheRows Source(bool populated, bool visible)
        {
            var active = BuildCleanView(viewer, peer, left, right, false);
            if (visible) { active.Economy.MoneyStock = 143f; active.Economy.MoneyStockExact = 143m; }
            if (!populated) return new(active, null, null);
            var observed = BuildCleanView(viewer, peer, left, right, false);
            observed.Meta.SandboxFrame--;
            observed.Economy.MoneyStock = 81f;
            observed.Economy.MoneyStockExact = 81m;
            return new(active, observed, new SpectatorGodViewDto
            {
                Overview = new() { GameId = GameId, LoadId = LoadId, WorldSeed = 777777, NumberOfMajorEmpires = 4,
                    MajorEmpires = [new() { EmpireIndex = left, EmpireName = "SecretThirdA", MoneyStockExact = 99999m }] },
                HexTilesIncluded = true, MajorEmpireViews = [observed],
                AllGodHexTiles = [new() { TileIndex = FoggedForeignTile, VisibilityState = "GodOmniscient" }],
                AllTelegrams = [new() { TelegramId = 99, Turn = TurnNumber, SenderEmpireIndex = left,
                    RecipientEmpireIndex = right, IsPublicBroadcast = false, Message = "SECRET_THIRD_PARTY_OBS" }]
            });
        }

        EmpireCompleteHumanView Read(CacheRows cache)
        {
            int activeReads = 0, observerReads = 0;
            EmpireCompleteHumanView Player() { activeReads++; return cache.Player; }
            EmpireCompleteHumanView Observer() { observerReads++; return cache.LastObserver!; }
            var active = SeatReadProjection.HumanView(viewer, false, Player, Observer, load => load == LoadId);
            Assert(ReferenceEquals(active, cache.Player) && activeReads == 1 && observerReads == 0,
                "Player read touched the observer cache.");
            var observed = SeatReadProjection.HumanView(viewer, true, Player, Observer, load => load == LoadId);
            Assert(ReferenceEquals(observed, cache.GodView?.MajorEmpireViews.Single()) && activeReads == 1 && observerReads == 1,
                "Observer control did not use its own cache.");
            return active!;
        }
        return Project(Source, Read, "777777", "SECRET_THIRD_PARTY_OBS", "SecretThirdA", "GodOmniscient");
    }

    private sealed record OfferBook(SurrenderPropositionDto[] Surrenders, PendingTreatyPropositionDto[] Treaties);
    private static Trial PrivateOffers(int viewer, int peer, int left, int right)
    {
        OfferBook Source(bool hidden, bool visible)
        {
            if (!hidden) return new([], []);
            var draft = new SurrenderPropositionDto { WinnerEmpireIndex = left, LoserEmpireIndex = right,
                EmpireToFill = left, Status = "None", ReceivesEdits = true, SubmissionIncluded = true,
                MoneyRetributionIncluded = true, OfferReference = new string('a', 64) };
            var secret = new PendingTreatyPropositionDto { TreatyType = "Alliance", Title = "SECRET_TREATY",
                PropositionStatus = "Proposed", InitiatorEmpireIndex = left, SignerEmpireIndex = right, TurnProposed = TurnNumber };
            var own = new PendingTreatyPropositionDto { TreatyType = "Alliance", Title = "Alliance",
                PropositionStatus = "Proposed", InitiatorEmpireIndex = peer, SignerEmpireIndex = viewer, TurnProposed = TurnNumber };
            return new([draft], visible ? [secret, own] : [secret]);
        }

        EmpireCompleteHumanView Read(OfferBook offers)
        {
            var v = BuildCleanView(viewer, peer, left, right, true);
            foreach (var offer in offers.Surrenders)
                if (DiplomaticViewerRules.CanReadSurrender(viewer, offer.WinnerEmpireIndex, offer.LoserEmpireIndex,
                    offer.EmpireToFill, offer.Status) && DiplomaticViewerRules.KnowsMajor(v.Meta, offer.WinnerEmpireIndex) &&
                    DiplomaticViewerRules.KnowsMajor(v.Meta, offer.LoserEmpireIndex))
                    v.Diplomacy.SurrenderPropositions.Add(offer);
            foreach (var relation in v.Diplomacy.MajorRelations)
                foreach (var p in offers.Treaties)
                    if (SeatReadProjection.PendingBilateral(v.Meta, relation.OtherEmpireIndex,
                        p.InitiatorEmpireIndex, p.SignerEmpireIndex, TurnNumber) &&
                        SeatReadProjection.ValidProposalTurn(p.TurnProposed, TurnNumber))
                        relation.PendingTreatyPropositions.Add(p);
            return v;
        }
        var result = Project(Source, Read, "SECRET_TREATY", new string('a', 64));
        Assert(result.Control.View.Diplomacy.MajorRelations.SelectMany(r => r.PendingTreatyPropositions)
            .Single().SignerEmpireIndex == viewer, "Viewer's own treaty was not rendered exactly once.");
        return result;
    }
}
