using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-34 Diplomacy / Occupation-vs-Treaty suite (diplo-era-eng):
    /// - SR34-DiploEra-1 (G-OCC-4): WarAndVassalPanels.FormatPreWarImpactLine preserves exact
    ///   OccupiedByOthers=[...] syntax while explicitly separating wartime holder/CityFlags.Captured
    ///   (including numeric bitmasks "2" and "3" matching SR31-A T357) from permanent treaty ownership,
    ///   and filters non-captured cities, unexplored territories, and unmet occupiers.
    /// - SR34-DiploEra-2 (X-1 &amp; G-OCC-4): Confirms pre-dispatch Fail() keeps blank OrderType invariant
    ///   required by PathFailureDetail/SettlementSiteValidator, and MapAndSettlementModels documents
    ///   OwnerEmpireIndex as current holder/occupier distinct from treaty sovereignty.
    /// - SR34-DiploEra-3: Line caps, pure LF, zero BOM, zero secrets, and zero *.py files.
    /// </summary>
    public static class SR34DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR34-DiploEra-1 (G-OCC-4): OccupiedByOthers separates wartime occupation (incl. numeric bitmask) from treaty ownership", () =>
            {
                var view = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        BridgeVersion = "0.6.20",
                        GameId = "sr34-occ",
                        LoadId = "sr34-l1",
                        EmpireIndex = 2,
                        Turn = 357,
                        SandboxFrame = 200,
                        NumberOfMajorEmpires = 4,
                        IsAlive = true,
                        KnownFameStandings = new List<FameStandingDto>
                        {
                            new() { EmpireIndex = 2, IsSelf = true, IsAlive = true },
                            new() { EmpireIndex = 3, IsAlive = true },
                            new() { EmpireIndex = 1, IsAlive = true }
                        }
                    },
                    UnavailableSections = new List<string>(),
                    Map = new MapVisionState
                    {
                        ExploredTerritories = new List<TerritoryCompleteState>
                        {
                            new() { TerritoryIndex = 10, Name = "NassauTerr", SettlementName = "Nassau", OwnerEmpireIndex = 2 },
                            new() { TerritoryIndex = 11, Name = "EsfahanTerr", SettlementName = "Esfahan", OwnerEmpireIndex = 2 },
                            new() { TerritoryIndex = 19, Name = "KyotoTerr", SettlementName = "Kyoto", OwnerEmpireIndex = 1 }
                        }
                    },
                    Settlements = new List<SettlementCompleteState>
                    {
                        // Numeric CityFlags bitmask tests (SR31-A T357 live HV had string "Captured" on 4409:Nassau & 7261:Esfahan): 2 = Captured, 3 = Besieged|Captured.
                        new() { SettlementGuid = 4409UL, Name = "Nassau", Status = "City", CityFlags = "2", OriginalEmpireIndex = 3, MainTerritoryIndex = 10 },
                        new() { SettlementGuid = 7261UL, Name = "Esfahan", Status = "City", CityFlags = "3", OriginalEmpireIndex = 3, MainTerritoryIndex = 11 },
                        // Besieged only (bit 1, NOT Captured bit 2) must not appear in OccupiedByOthers.
                        new() { SettlementGuid = 8888UL, Name = "OnlyBesieged", Status = "City", CityFlags = "1", OriginalEmpireIndex = 3, MainTerritoryIndex = 12 }
                    },
                    Diplomacy = new DiplomacyCompleteState()
                };
                var rel = new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 3,
                    OtherEmpireName = "Ottomans",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = "War",
                    IsAtWar = true,
                    KnownPartnerOccupiedCityTerritoryCount = 3,
                    KnownPartnerOccupiedCities = new List<KnownOccupiedCityDto>
                    {
                        // Duplicate of 4409 -> deduplicated.
                        new() { Name = "Nassau", TerritoryIndex = 10, OccupierEmpireIndex = 2, SettlementGuid = 4409UL },
                        // Known occupier E1 on explored territory -> shown.
                        new() { Name = "Kyoto", TerritoryIndex = 19, OccupierEmpireIndex = 1, SettlementGuid = 9001UL },
                        // Fogged territory -> blocked.
                        new() { Name = "FogCity", TerritoryIndex = 99, OccupierEmpireIndex = 1, SettlementGuid = 9002UL },
                        // Unmet occupier E0 -> blocked.
                        new() { Name = "UnmetCity", TerritoryIndex = 19, OccupierEmpireIndex = 0, SettlementGuid = 9003UL }
                    }
                };
                view.Diplomacy.MajorRelations.Add(rel);

                string preWar = EnginePanelInspector.FormatPreWarImpactLine(view, rel);
                Assert(preWar.Contains("OccupiedByOthers=[Nassau (Terr#10, held by YOU), Esfahan (Terr#11, held by YOU), Kyoto (Terr#19, held by E1)]", StringComparison.Ordinal) &&
                       preWar.Contains("(wartime holder/CityFlags.Captured only; permanent ownership transfer requires peace/surrender treaty or liberation)", StringComparison.Ordinal) &&
                       !preWar.Contains("OnlyBesieged", StringComparison.Ordinal) &&
                       !preWar.Contains("FogCity", StringComparison.Ordinal) &&
                       !preWar.Contains("UnmetCity", StringComparison.Ordinal),
                    "WarAndVassalPanels occupation-vs-treaty readout mismatch:\n" + preWar);
            });

            run("SR34-DiploEra-2 (X-1 & G-OCC-4): Pre-dispatch blank OrderType invariant and holder-vs-treaty DTO docs", () =>
            {
                string root = FindRepoRoot();
                string ownership = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs"), Utf8NoBom);
                string pathFail = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/PathFailureDetail.cs"), Utf8NoBom);
                string siteVal = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementSiteValidator.cs"), Utf8NoBom);
                string mapModels = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Contracts/MapAndSettlementModels.cs"), Utf8NoBom);

                int failIdx = ownership.IndexOf("private static GameActionResultDto Fail(", StringComparison.Ordinal);
                Assert(failIdx > 0, "Could not locate Fail(...) in OrderExecutor.Ownership.cs.");
                string failSnippet = ownership.Substring(failIdx, Math.Min(240, ownership.Length - failIdx));
                Assert(!failSnippet.Contains("OrderType =", StringComparison.Ordinal) &&
                       ownership.Contains("X-1 invariant:", StringComparison.Ordinal) &&
                       pathFail.Contains("string.IsNullOrEmpty(result.OrderType)", StringComparison.Ordinal) &&
                       siteVal.Contains("string.IsNullOrEmpty(ticket.OrderType)", StringComparison.Ordinal),
                    "X-1 pre-dispatch blank OrderType invariant drifted.");

                const string holderDoc = "current holder/occupier ID (reflects Settlement.Empire, NOT permanent peace/surrender treaty ownership when CityFlags.Captured is set)";
                int docHits = mapModels.Split(holderDoc, StringSplitOptions.None).Length - 1;
                Assert(docHits == 2, $"Expected 2 OwnerEmpireIndex holder-vs-treaty doc summaries in MapAndSettlementModels.cs, found {docHits}.");
            });

            run("SR34-DiploEra-3: Line caps, pure LF, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 740),
                    ("src/HumankindArena.Contracts/MapAndSettlementModels.cs", 560),
                    ("src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs", 320),
                    ("src/HumankindArena.Orchestrator/Tests/SR34DiploEraPatchTests.cs", 200)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines) in checks)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar)));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{relPath} must have 0 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{relPath} contains forbidden secret prefix.");
                    Assert(!text.Contains('\r'), $"{relPath} must be pure LF.");
                    int lf = text.Count(c => c == '\n');
                    Assert(lf <= maxLines, $"{relPath} has {lf} lines (cap {maxLines}).");
                }
                Assert(Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                    .All(p => p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
                    "Zero *.py files permitted in repo.");
            });
        }

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
