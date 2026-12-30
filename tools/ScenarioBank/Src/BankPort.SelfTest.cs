using System.IO.Compression;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class BankPort
{
    public static int RunSelfTest(string repoRoot)
    {
        // 1. Release version, seed redaction, IEEE-754 bit balance, received().
        string rel = ReadReleaseVersion(repoRoot);
        ScenarioJson.Check(SemverRegex.IsMatch(rel), "ArenaReleaseVersion format");
        ScenarioJson.Check(SeedHidden(new JsonObject { ["WorldSeed"] = null, ["BridgeVersion"] = "0.6.20" }), "null seed accepted");
        ScenarioJson.Check(!SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.17" }), "0 seed rejected on 0.6.17+");
        ScenarioJson.Check(SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.16" }), "0 seed allowed on legacy");
        ScenarioJson.Check(!SeedHidden(new JsonObject { ["WorldSeed"] = false }), "bool seed rejected");
        float negZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        ScenarioJson.Check(SameBalance(1.5f, 1.5f) && !SameBalance(0.0f, negZero), "IEEE-754 float bit equality");
        var offer = new JsonObject
        {
            ["PurchasedCount"] = 5, ["SharedCount"] = 0,
            ["ValidAccesses"] = new JsonArray(new JsonObject { ["Value"] = 5, ["ShortSupply"] = 1, ["LeechedResources"] = 2 }),
            ["FrozenAccesses"] = new JsonArray()
        };
        ScenarioJson.Check(ScenarioJson.IsExactInt(Received(offer), out long recVal) && recVal == 2, "trade delivery receipt");

        // 2. All 8 R20 diplomacy-state filters (mirroring test_bank_diplomacy_filters.py).
        JsonObject rich = Facts(MinimalView(1, dip =>
        {
            dip["ExpansionActive"] = true;
            dip["LiegeEmpireIndex"] = 0;
            dip["VassalEmpireIndices"] = new JsonArray(2);
            dip["SurrenderPropositions"] = new JsonArray(new JsonObject { ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 3, ["EmpireToFill"] = 1, ["Status"] = "Proposed", ["IsForced"] = false, ["EditorSlot"] = null });
            dip["PendingGifts"] = new JsonArray(new JsonObject { ["InitiatorEmpireIndex"] = 3, ["OtherEmpireIndex"] = 1, ["Status"] = "Proposed" });
            dip["Grievances"] = new JsonArray(new JsonObject { ["AggrievedEmpireIndex"] = 1, ["OffenderEmpireIndex"] = 3, ["Status"] = "Active" });
            dip["Demands"] = new JsonArray(new JsonObject { ["InitiatorEmpireIndex"] = 3, ["TargetEmpireIndex"] = 1, ["Status"] = "Valid" });
            dip["MajorRelations"] = new JsonArray(new JsonObject
            {
                ["OtherEmpireIndex"] = 3, ["DiplomaticState"] = "Peace", ["IsAtWar"] = false,
                ["PendingTreatyPropositions"] = new JsonArray(new JsonObject { ["SignerEmpireIndex"] = 1, ["PropositionStatus"] = "Proposed" }),
                ["AvailableActions"] = new JsonArray(), ["ExternalTrade"] = new JsonObject { ["Offers"] = new JsonArray() }
            });
            dip["KnownMinorFactions"] = new JsonArray(new JsonObject { ["MinorEmpireIndex"] = 5, ["MyPatronageStockExact"] = 25.0, ["MyPatronageNetExact"] = 2.0, ["PatronageLevel"] = 1, ["CampRequests"] = new JsonArray() });
        }));
        ScenarioJson.Check(
            ScenarioJson.IsExactInt(rich["PeaceOffers"], out long po) && po == 1 &&
            ScenarioJson.IsExactInt(rich["PendingTreaties"], out long pt) && pt == 1 &&
            ScenarioJson.IsExactInt(rich["PendingGifts"], out long pg) && pg == 1 &&
            ScenarioJson.IsExactInt(rich["Grievances"], out long gr) && gr == 1 &&
            ScenarioJson.IsExactInt(rich["Demands"], out long dm) && dm == 1 &&
            ScenarioJson.GetBoolOrFalse(rich, "IsVassal") &&
            (ScenarioJson.GetArr(rich, "Vassals") is JsonArray vArr && vArr.Count == 1) &&
            ScenarioJson.IsExactInt(rich["MinorPatronage"], out long mp) && mp == 1 &&
            ScenarioJson.GetBoolOrFalse(rich, "ExpansionActive"),
            "R20 facts extraction for all 8 diplomacy states");

        var db = new JsonObject
        {
            ["Schema"] = 1, ["Scope"] = "operator",
            ["Rows"] = new JsonArray(
                new JsonObject { ["SourceTurn"] = 10, ["Verified"] = true, ["Seats"] = new JsonArray(
                    Facts(MinimalView(0)),
                    Facts(MinimalView(1, d => d["SurrenderPropositions"] = new JsonArray(new JsonObject { ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 2, ["EmpireToFill"] = 1, ["Status"] = "Proposed", ["IsForced"] = false }))),
                    Facts(MinimalView(2, d => d["MajorRelations"] = new JsonArray(new JsonObject { ["OtherEmpireIndex"] = 0, ["DiplomaticState"] = "Peace", ["IsAtWar"] = false, ["PendingTreatyPropositions"] = new JsonArray(), ["PendingAgreementProposition"] = new JsonObject { ["SignerEmpireIndex"] = 2, ["Status"] = "Proposed" }, ["AvailableActions"] = new JsonArray() }))),
                    Facts(MinimalView(3, d => d["PendingGifts"] = new JsonArray(new JsonObject { ["InitiatorEmpireIndex"] = 0, ["OtherEmpireIndex"] = 3, ["Status"] = "Proposed" })))) },
                new JsonObject { ["SourceTurn"] = 20, ["Verified"] = true, ["Seats"] = new JsonArray(
                    Facts(MinimalView(0, d => d["Grievances"] = new JsonArray(new JsonObject { ["AggrievedEmpireIndex"] = 0, ["OffenderEmpireIndex"] = 1, ["Status"] = "Active" }))),
                    Facts(MinimalView(1, d => d["Demands"] = new JsonArray(new JsonObject { ["InitiatorEmpireIndex"] = 1, ["TargetEmpireIndex"] = 2, ["Status"] = "Enforced" }))),
                    Facts(MinimalView(2, d => d["VassalEmpireIndices"] = new JsonArray(3))),
                    Facts(MinimalView(3, d => d["KnownMinorFactions"] = new JsonArray(new JsonObject { ["MinorEmpireIndex"] = 4, ["MyPatronageStockExact"] = 10.0 })))) },
                new JsonObject { ["SourceTurn"] = 30, ["Verified"] = true, ["Seats"] = new JsonArray(
                    Facts(MinimalView(0, d => d["ExpansionActive"] = true))) })
        };
        (FindOptions Opt, long Turn, long Seat)[] cases =
        {
            (new FindOptions { Surrender = true }, 10, 1),
            (new FindOptions { PendingTreaty = true }, 10, 2),
            (new FindOptions { Gift = true }, 10, 3),
            (new FindOptions { Grievance = true }, 20, 0),
            (new FindOptions { Demand = true }, 20, 1),
            (new FindOptions { Vassal = true }, 20, 2),
            (new FindOptions { MinorPatronage = true }, 20, 3),
            (new FindOptions { DlcExpansion = true }, 30, 0)
        };
        foreach (var (opt, t, s) in cases)
        {
            var hits = FindCandidates(db, opt);
            ScenarioJson.Check(hits.Count == 1 &&
                ScenarioJson.IsExactInt(hits[0].Row["SourceTurn"], out long ht) && ht == t &&
                ScenarioJson.IsExactInt(hits[0].Seat["Seat"], out long hs) && hs == s,
                "find filter T" + t + " E" + s);
        }
        bool conflictRejected = false;
        try { FindCandidates(db, new FindOptions { NoWar = true, War = true }); }
        catch (InvalidDataException) { conflictRejected = true; }
        ScenarioJson.Check(conflictRejected, "conflicting war filters rejected");

        // 3. ArchiveInfo ZIP validation (accept valid save, reject quick-save).
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_bank_");
        Directory.CreateDirectory(tmp);
        try
        {
            string good = Path.Combine(tmp, "auto-save 101.ctr");
            WriteFakeSave(good, "auto-save 101", 42, "True");
            var info = ArchiveInfo(good);
            ScenarioJson.Check(info.Turn == 42 && info.Title == "auto-save 101" && ScenarioJson.IsHex64(info.Sha256Lower), "valid archive info");
            string qs = Path.Combine(tmp, "quick-save.ctr");
            WriteFakeSave(qs, "quick-save", 42, "True");
            bool qsRejected = false;
            try { ArchiveInfo(qs); } catch (InvalidDataException) { qsRejected = true; }
            ScenarioJson.Check(qsRejected, "quick-save rejected");

            // 4. CheckPayload verifies bound seat hash.
            byte[] payload = ScenarioJson.Utf8NoBom.GetBytes("{\"ok\":true}");
            var rec = new JsonObject
            {
                ["FingerprintVersion"] = FingerprintVersion,
                ["Plan"] = new JsonObject { ["SeatCount"] = 1 },
                ["ArchiveSeatSha256"] = new JsonArray(ScenarioJson.Sha256HexUpper(payload))
            };
            CheckPayload(payload, rec, 0);
            Console.WriteLine("BankPort self-test: 12/12 passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void WriteFakeSave(string path, string title, int turn, string isSolo)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (string name in new[] { "AI.bin", "Sandbox.bin", "SaveDescriptor.bin" })
        {
            using Stream s = zip.CreateEntry(name).Open();
            s.WriteByte(0);
        }
        using var meta = new StreamWriter(zip.CreateEntry("Meta.xml").Open(), ScenarioJson.Utf8NoBom);
        meta.Write($"<Meta><Property><Key>ns::Title</Key><Value>{title}</Value></Property><Property><Key>ns::Turn</Key><Value>{turn}</Value></Property><Property><Key>ns::IsSoloSave</Key><Value>{isSolo}</Value></Property></Meta>");
    }

    private static JsonObject MinimalView(int seat, Action<JsonObject>? patchDip = null)
    {
        var dip = new JsonObject
        {
            ["MajorRelations"] = new JsonArray(), ["KnownMinorFactions"] = new JsonArray(),
            ["SurrenderPropositions"] = new JsonArray(), ["Demands"] = new JsonArray(),
            ["Grievances"] = new JsonArray(), ["PendingGifts"] = new JsonArray(),
            ["LiegeEmpireIndex"] = NoneIndex, ["VassalEmpireIndices"] = new JsonArray(), ["ExpansionActive"] = false
        };
        patchDip?.Invoke(dip);
        return new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = seat, ["NumberOfMajorEmpires"] = 4, ["IsAlive"] = true, ["Turn"] = 120, ["WorldWidth"] = 80, ["WorldHeight"] = 50, ["OwnFame"] = 500.0 },
            ["Military"] = new JsonObject { ["OwnArmies"] = new JsonArray(), ["OwnSquadrons"] = new JsonArray(), ["ActiveBattles"] = new JsonArray(), ["ActiveSieges"] = new JsonArray(), ["VisibleForeignArmies"] = new JsonArray(), ["AirportTileIndices"] = new JsonArray() },
            ["Economy"] = new JsonObject { ["MoneyStock"] = 100.0, ["InfluenceStock"] = 50.0, ["CityCountingTowardCap"] = 1, ["Resources"] = new JsonArray(), ["MercenaryInfos"] = new JsonArray() },
            ["Technology"] = new JsonObject { ["CompletedCount"] = 5 },
            ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 2, ["CurrentFactionName"] = "Faction_Era2_Romans", ["CurrentFactionLocalizedName"] = "Romans", ["EraStarsEarned"] = 3, ["IsNextEraUnlocked"] = false, ["NextFactionName"] = "" },
            ["CultureAndCivics"] = new JsonObject { ["Civics"] = new JsonArray(), ["ActiveOsmosisEvents"] = new JsonArray() },
            ["EventsAndNotifications"] = new JsonObject { ["PendingNarrativeEvents"] = new JsonArray() },
            ["Settlements"] = new JsonArray(),
            ["Map"] = new JsonObject { ["ExploredHexTiles"] = new JsonArray(), ["ExploredTerritories"] = new JsonArray() },
            ["Diplomacy"] = dip
        };
    }
}
