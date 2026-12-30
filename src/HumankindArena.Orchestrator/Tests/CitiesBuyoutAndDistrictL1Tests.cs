using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class CitiesBuyoutAndDistrictL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";
    private static readonly string[] Currencies = { "Money", "Influence", "Population" };

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(CitiesBuyoutAndDistrictL1Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static void AssertCSharp73Compatible(string rel, string code)
    {
        Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
            $"{rel} must never reference LocalEmpire.");
        Assert(!code.Contains("EffectMapper", StringComparison.Ordinal),
            $"{rel} must never reference EffectMapper.");
        Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
               !Regex.IsMatch(code, @"\bnew\(\)") &&
               !Regex.IsMatch(code, @"\bswitch\s*\{") &&
               !code.Contains("^1", StringComparison.Ordinal) &&
               !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
            $"{rel} must stay C# 7.3 compatible.");
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Props, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath, params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!targets.Contains(full)) continue;

            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fh in td.GetFields())
                fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));

            var props = new HashSet<string>(StringComparer.Ordinal);
            foreach (PropertyDefinitionHandle ph in td.GetProperties())
                props.Add(reader.GetString(reader.GetPropertyDefinition(ph).Name));

            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));

            result[full] = (fields, props, methods);
        }
        return result;
    }

    private static CatalogBuyoutInputs MakeCityInputs() => new()
    {
        SettlementStatus = "City",
        Captured = false,
        BuyConstructionWithInfluence = true,
        BuyoutWithMoney = true,
        BuyoutWithInfluence = true,
        BuyoutWithPopulation = true,
        DefinitionAllowsBuyout = true,
        DefinitionAllowsPopulation = true,
        MoneyOnly = false,
        InfluenceOnly = false
    };

    private static void AssertParity(AvailableConstructionDto row, bool? expectedMoney, bool? expectedInfluence, bool? expectedPopulation, string label)
    {
        bool?[] expected = { expectedMoney, expectedInfluence, expectedPopulation };
        for (int i = 0; i < Currencies.Length; i++)
        {
            string currency = Currencies[i];
            bool? eval = CatalogBuyoutInputs.EvaluateCurrency(row, currency);
            bool? quote = CatalogQuote.Currency(row, currency);
            Assert(eval == expected[i],
                $"{label}: EvaluateCurrency({currency}) expected {expected[i]?.ToString() ?? "null"}, got {eval?.ToString() ?? "null"}.");
            Assert(quote == eval,
                $"{label}: CatalogQuote.Currency({currency})={quote?.ToString() ?? "null"} diverged from EvaluateCurrency={eval?.ToString() ?? "null"}.");
        }
    }

    internal static void Run(Action<string, Action> run)
    {
        run("R6A-1: CatalogBuyoutInputs.EvaluateCurrency matches CatalogQuote.Currency across currencies, MoneyOnly/InfluenceOnly, failure flags, shared participation, Kleene nulls, and legacy BuyoutInputs == null", () =>
        {
            // 1) Baseline City / Captured / Camp / BeingSettled / Evolving / Relocating / unknown status.
            var row = new AvailableConstructionDto
            {
                DefinitionName = "District_Test",
                Category = "ExtensionDistrict",
                IsAvailable = true,
                FailureFlags = "None",
                FullFailureFlags = "None",
                BuyoutInputs = MakeCityInputs()
            };
            AssertParity(row, true, true, true, "All-enabled City");

            row.BuyoutInputs.BuyConstructionWithInfluence = false;
            AssertParity(row, true, false, true, "City without BuyConstructionWithInfluence");

            row.BuyoutInputs.Captured = true;
            AssertParity(row, false, true, false, "Captured City (regular=false)");

            row.BuyoutInputs.Captured = false;
            foreach (string nonRegular in new[] { "Camp", "BeingSettled", "Evolving" })
            {
                row.BuyoutInputs.SettlementStatus = nonRegular;
                AssertParity(row, false, true, false, nonRegular);
            }

            row.BuyoutInputs.SettlementStatus = "Relocating";
            AssertParity(row, true, false, true, "Relocating uncaptured");

            row.BuyoutInputs.SettlementStatus = null;
            AssertParity(row, null, null, null, "Unknown status without BuyConstructionWithInfluence");
            row.BuyoutInputs.BuyConstructionWithInfluence = true;
            AssertParity(row, null, true, null, "Unknown status with BuyConstructionWithInfluence=true");

            // 2) IL_159F MoneyOnly precedence over InfluenceOnly + Kleene null lifting.
            row.BuyoutInputs = MakeCityInputs();
            row.BuyoutInputs.MoneyOnly = true;
            row.BuyoutInputs.InfluenceOnly = false;
            AssertParity(row, true, false, false, "MoneyOnly=true, InfluenceOnly=false");

            row.BuyoutInputs.InfluenceOnly = true;
            AssertParity(row, true, false, false, "MoneyOnly=true wins over InfluenceOnly=true (IL_159F)");

            row.BuyoutInputs.InfluenceOnly = null;
            AssertParity(row, true, false, false, "MoneyOnly=true lifts over InfluenceOnly=null");

            row.BuyoutInputs.MoneyOnly = false;
            row.BuyoutInputs.InfluenceOnly = true;
            AssertParity(row, false, true, false, "MoneyOnly=false, InfluenceOnly=true");

            row.BuyoutInputs.InfluenceOnly = null;
            AssertParity(row, null, true, null, "MoneyOnly=false, InfluenceOnly=null keeps Money/Pop unknown");

            // 3) Independent engine failure flags (both FailureFlags and FullFailureFlags, multi-delimiter).
            row.BuyoutInputs = MakeCityInputs();
            row.FailureFlags = "CannotBeBoughtOutWithMoney";
            AssertParity(row, false, true, true, "CannotBeBoughtOutWithMoney");

            row.FailureFlags = "None";
            row.FullFailureFlags = "CanOnlyBeBoughtOut|CannotBeBoughtOutWithInfluence";
            AssertParity(row, true, false, true, "CannotBeBoughtOutWithInfluence with CanOnlyBeBoughtOut");

            row.FullFailureFlags = "InsufficientPopulation, cannotbeboughtoutwithpopulation";
            AssertParity(row, true, true, false, "Case-insensitive CannotBeBoughtOutWithPopulation");

            row.FullFailureFlags = "CanOnlyBeBoughtOut CanNeverBeBoughtOut";
            AssertParity(row, false, false, false, "CanNeverBeBoughtOut blocks all three");

            // 4) Shared participation card: Money & Influence always denied; Population requires scenario enabled & !requiresUnlock.
            var part = new AvailableConstructionDto
            {
                DefinitionName = "Participation_Test",
                Category = "EmpireWideConstructionParticipation",
                IsSharedParticipation = true,
                IsPositionable = false,
                IsAvailable = true,
                FailureFlags = "None",
                FullFailureFlags = "None",
                BuyoutInputs = MakeCityInputs()
            };
            part.BuyoutInputs.DefinitionAllowsBuyout = false;
            part.BuyoutInputs.PopulationActionEnabledByScenario = true;
            part.BuyoutInputs.PopulationActionRequiresUnlock = false;
            AssertParity(part, false, false, true, "Direct shared participation card unlocked");

            part.BuyoutInputs.PopulationActionRequiresUnlock = true;
            AssertParity(part, false, false, null, "Shared participation PopulationActionRequiresUnlock=true -> null");

            part.BuyoutInputs.PopulationActionRequiresUnlock = null;
            AssertParity(part, false, false, null, "Shared participation PopulationActionRequiresUnlock=null -> null");

            part.BuyoutInputs.PopulationActionEnabledByScenario = null;
            part.BuyoutInputs.PopulationActionRequiresUnlock = false;
            AssertParity(part, false, false, null, "Shared participation PopulationActionEnabledByScenario=null -> null");

            part.BuyoutInputs.PopulationActionEnabledByScenario = false;
            AssertParity(part, false, false, false, "Shared participation PopulationActionEnabledByScenario=false -> false");

            // Buildability (IsPositionable / IsAvailable / FailureFlags) is strictly separate from
            // currency-channel eligibility (R18 A-01): channel remains true while clickability rejects.
            part.BuyoutInputs.PopulationActionEnabledByScenario = true;
            part.IsPositionable = true;
            AssertParity(part, false, false, true, "Shared participation channel stays separate from positionability");
            part.IsAvailable = false;
            part.FailureFlags = "UniqueConstructibleInConstruction";
            AssertParity(part, false, false, true, "Shared participation channel stays separate from buildability flags");
            Assert(!CatalogBuyoutRules.IsDerivedBuyoutClickableNow(part, "Population") &&
                   CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(part, "Population").Contains("UniqueConstructibleInConstruction"),
                "Derived buyout failure flags and clickability must still enforce buildability separately from channel.");

            // 5) BuyoutInputs == null: EvaluateCurrency stays fail-closed (null unless explicitly denied),
            //    while CatalogQuote.Currency preserves legacy fallback to CanBeBoughtOutWith*.
            var legacy = new AvailableConstructionDto
            {
                DefinitionName = "Legacy_Item",
                Category = "Infrastructure",
                IsAvailable = true,
                FailureFlags = "None",
                FullFailureFlags = "None",
                BuyoutInputs = null,
                CanBeBoughtOutWithMoney = true,
                CanBeBoughtOutWithInfluence = false,
                CanBeBoughtOutWithPopulation = null
            };
            Assert(CatalogBuyoutInputs.EvaluateCurrency(legacy, "Money") == null &&
                   CatalogBuyoutInputs.EvaluateCurrency(legacy, "Influence") == null &&
                   CatalogBuyoutInputs.EvaluateCurrency(legacy, "Population") == null,
                "EvaluateCurrency must stay fail-closed null when BuyoutInputs == null and no denial flag is present.");
            Assert(CatalogQuote.Currency(legacy, "Money") == true &&
                   CatalogQuote.Currency(legacy, "Influence") == false &&
                   CatalogQuote.Currency(legacy, "Population") == null,
                "CatalogQuote.Currency must preserve legacy CanBeBoughtOutWith* fallback when BuyoutInputs == null.");

            legacy.FullFailureFlags = "CannotBeBoughtOutWithMoney";
            Assert(CatalogBuyoutInputs.EvaluateCurrency(legacy, "Money") == false &&
                   CatalogQuote.Currency(legacy, "Money") == false,
                "Explicit denial flag must return false even when BuyoutInputs == null.");

            legacy.FullFailureFlags = "CanNeverBeBoughtOut";
            Assert(CatalogBuyoutInputs.EvaluateCurrency(legacy, "Influence") == false &&
                   CatalogQuote.Currency(legacy, "Influence") == false &&
                   CatalogBuyoutInputs.EvaluateCurrency(legacy, "Population") == false &&
                   CatalogQuote.Currency(legacy, "Population") == false,
                "CanNeverBeBoughtOut must deny all currencies even when BuyoutInputs == null.");

            // Null row & unrecognized currency stay null.
            Assert(CatalogBuyoutInputs.EvaluateCurrency(null!, "Money") == null &&
                   CatalogBuyoutInputs.EvaluateCurrency(row, "Food") == null &&
                   CatalogBuyoutInputs.EvaluateCurrency(row, null!) == null &&
                   CatalogQuote.Currency(null!, "Money") == null &&
                   CatalogQuote.Currency(row, "Food") == null,
                "Null row or non-buyout currency must return null.");
        });

        run("R6A-2: Bridge emits raw BuyoutInputs only (CanBeBoughtOutWith* stays null) and client CatalogBuyoutRules derives channel/flags/clickability", () =>
        {
            string root = FindRepoRoot();
            string legalityPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.cs");
            string quotePath = Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CatalogQuote.cs");
            string contractPath = Path.Combine(root, "src", "HumankindArena.Contracts", "ConstructionCatalog.cs");
            string rulesPath = Path.Combine(root, "src", "PlayerScope", "PlayerRules", "CatalogBuyoutRules.cs");

            string legalityCode = StripCSharpComments(File.ReadAllText(legalityPath));
            string quoteCode = StripCSharpComments(File.ReadAllText(quotePath));
            string contractCode = StripCSharpComments(File.ReadAllText(contractPath));
            string rulesCode = StripCSharpComments(File.ReadAllText(rulesPath));

            Assert(legalityCode.Contains("acDto.BuyoutInputs=facts.BuyoutInputs;", StringComparison.Ordinal) &&
                   legalityCode.Contains("if (!string.IsNullOrEmpty(facts.FullFailureFlags)) acDto.FullFailureFlags = facts.FullFailureFlags;", StringComparison.Ordinal),
                "SettlementLegalityFacts.cs must still forward raw native BuyoutInputs and FullFailureFlags.");

            Assert(!legalityCode.Contains("acDto.CanBeBoughtOutWithMoney", StringComparison.Ordinal) &&
                   !legalityCode.Contains("acDto.CanBeBoughtOutWithInfluence", StringComparison.Ordinal) &&
                   !legalityCode.Contains("acDto.CanBeBoughtOutWithPopulation", StringComparison.Ordinal),
                "R18 A-01: SettlementLegalityFacts.cs must NOT write derived CanBeBoughtOutWith* fields on live Bridge output.");

            Assert(quoteCode.Contains("CatalogBuyoutRules.EvaluateChannelEligible(row,currency)", StringComparison.Ordinal) &&
                   quoteCode.Contains("CatalogBuyoutInputs.IsCurrencyDenied(row,currency)", StringComparison.Ordinal) &&
                   quoteCode.Contains("CatalogBuyoutInputs.HasFailureFlag(row,flag)", StringComparison.Ordinal),
                "CatalogQuote.cs must delegate channel eligibility to client-only CatalogBuyoutRules.");

            Assert(rulesCode.Contains("EvaluateChannelEligible", StringComparison.Ordinal) &&
                   rulesCode.Contains("ComputeDerivedBuyoutFailureFlags", StringComparison.Ordinal) &&
                   rulesCode.Contains("IsDerivedBuyoutClickableNow", StringComparison.Ordinal) &&
                   rulesCode.Contains("row.CanBeBoughtOutWithMoney", StringComparison.Ordinal),
                "CatalogBuyoutRules.cs must host derived buyout helpers with legacy CanBeBoughtOutWith* fallback when BuyoutInputs == null.");

            Assert(contractCode.Contains("public static bool? EvaluateCurrency(AvailableConstructionDto row, string currency)", StringComparison.Ordinal),
                "ConstructionCatalog.cs must host the shared CatalogBuyoutInputs.EvaluateCurrency helper.");

            var defaults = new AvailableConstructionDto();
            Assert(defaults.CanBeBoughtOutWithMoney == null &&
                   defaults.CanBeBoughtOutWithInfluence == null &&
                   defaults.CanBeBoughtOutWithPopulation == null,
                "AvailableConstructionDto buyout eligibility defaults must stay fail-closed null.");
        });

        run("R6A-3: DistrictPlacementDetails & MapAndSettlementLiveDataHelpers read synchronous L1 World.DistrictInfoMap/DistrictInfo verified against Amplitude.Mercury.Firstpass.dll PE metadata", () =>
        {
            string root = FindRepoRoot();
            string helpersPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementLiveDataHelpers.cs");
            string placementPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DistrictPlacementDetails.cs");

            string helpersCode = StripCSharpComments(File.ReadAllText(helpersPath));
            string placementCode = StripCSharpComments(File.ReadAllText(placementPath));

            Assert(helpersCode.Contains("AccessTools.Field(SimWorldRefType, \"DistrictInfoMap\")", StringComparison.Ordinal) &&
                   helpersCode.Contains("AccessTools.Field(SimWorldRefType, \"DistrictInfo\")", StringComparison.Ordinal) &&
                   helpersCode.Contains("TryGetWorldDistrictInfoSources", StringComparison.Ordinal) &&
                   helpersCode.Contains("IsWorldDistrictInfoUnchanged", StringComparison.Ordinal) &&
                   helpersCode.Contains("PoolAllocator<DistrictInfo>", StringComparison.Ordinal) &&
                   helpersCode.Contains("pool.Frame", StringComparison.Ordinal) &&
                   helpersCode.Contains("pool.Capacity", StringComparison.Ordinal) &&
                   helpersCode.Contains("row.PoolAllocationIndex == slot", StringComparison.Ordinal),
                "MapAndSettlementLiveDataHelpers.cs must read synchronous L1 World.DistrictInfoMap + PoolAllocator<DistrictInfo> with frame-tear and PoolAllocationIndex guards.");

            int ownStart = helpersCode.IndexOf("private static DistrictInfo? OwnDistrictInfo(", StringComparison.Ordinal);
            int ownEnd = helpersCode.IndexOf("private static DistrictLiveState TryReadDistrictLiveState(", StringComparison.Ordinal);
            Assert(ownStart > 0 && ownEnd > ownStart, "OwnDistrictInfo body not found.");
            string ownBody = helpersCode.Substring(ownStart, ownEnd - ownStart);
            int l1Idx = ownBody.IndexOf("TryGetWorldDistrictInfoSources", StringComparison.Ordinal);
            int uiIdx = ownBody.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(l1Idx > 0 && uiIdx > l1Idx && ownBody.Contains("IsWorldDistrictInfoUnchanged", StringComparison.Ordinal),
                "OwnDistrictInfo must prefer L1 World.DistrictInfo and fall back to PresentationData only if L1 is unavailable.");

            int popStart = placementCode.IndexOf("internal static ulong PopulateSeatSafeExploitationAndOverbuild(", StringComparison.Ordinal);
            int popEnd = placementCode.IndexOf("internal static void PopulateDistrictBreakdownFromValidTile(", StringComparison.Ordinal);
            Assert(popStart > 0 && popEnd > popStart, "PopulateSeatSafeExploitationAndOverbuild body not found.");
            string popBody = placementCode.Substring(popStart, popEnd - popStart);
            Assert(popBody.Contains("bool useL1 = TryGetWorldDistrictInfoSources(", StringComparison.Ordinal) &&
                   popBody.Contains("if (!useL1)", StringComparison.Ordinal) &&
                   popBody.Contains("IsWorldDistrictInfoUnchanged(l1World, l1Map, l1Pool, l1FrameBefore)", StringComparison.Ordinal) &&
                   popBody.Contains("l1Map[at]", StringComparison.Ordinal) &&
                   popBody.Contains("l1Pool[slot]", StringComparison.Ordinal) &&
                   popBody.Contains("cell.PoolAllocationIndex!=slot", StringComparison.Ordinal),
                "PopulateSeatSafeExploitationAndOverbuild must read synchronous L1 World.DistrictInfoMap/DistrictInfo without gating L1 on PresentationData.CurrentTurn.");

            int uiGuardIdx = popBody.IndexOf("frame.CurrentTurn!=game.Turn", StringComparison.Ordinal);
            int notL1Idx = popBody.IndexOf("if (!useL1)", StringComparison.Ordinal);
            Assert(notL1Idx > 0 && uiGuardIdx > notL1Idx,
                "PresentationData.CurrentTurn != game.Turn check must remain strictly inside the !useL1 fallback branch.");

            if (File.Exists(FirstpassDllPath))
            {
                var meta = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Sandbox.Sandbox",
                    "Amplitude.Mercury.Sandbox.SandboxManager",
                    "Amplitude.Mercury.Simulation.World",
                    "Amplitude.Mercury.PoolAllocator`1",
                    "Amplitude.Mercury.Interop.DistrictInfo",
                    "Amplitude.Mercury.Simulation.ArmyOvertimeActionController");

                Assert(meta.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sb) &&
                       sb.Fields.Contains("World") &&
                       sb.Fields.Contains("ArmyOvertimeActionController") &&
                       sb.Props.Contains("Turn"),
                    "Sandbox.World / ArmyOvertimeActionController / Turn missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Sandbox.SandboxManager", out var sbm) &&
                       sbm.Fields.Contains("Sandbox"),
                    "SandboxManager.Sandbox missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.World", out var worldMeta) &&
                       worldMeta.Fields.Contains("DistrictInfoMap") &&
                       worldMeta.Fields.Contains("DistrictInfo"),
                    "World.DistrictInfoMap / World.DistrictInfo missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.PoolAllocator`1", out var poolMeta) &&
                       poolMeta.Props.Contains("Frame") &&
                       poolMeta.Props.Contains("Capacity") &&
                       poolMeta.Props.Contains("Item"),
                    "PoolAllocator<T>.Frame / Capacity / Item missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Interop.DistrictInfo", out var distMeta) &&
                       distMeta.Fields.Contains("PoolAllocationIndex") &&
                       distMeta.Fields.Contains("TileIndex") &&
                       distMeta.Fields.Contains("EmpireIndex") &&
                       distMeta.Fields.Contains("SimulationEntityGUID") &&
                       distMeta.Fields.Contains("SettlementSimulationEntityGUID") &&
                       distMeta.Fields.Contains("FortificationLevel") &&
                       distMeta.Fields.Contains("HealthRatio") &&
                       distMeta.Fields.Contains("InactiveFlags") &&
                       distMeta.Fields.Contains("IsFortified") &&
                       distMeta.Props.Contains("IsAllocated"),
                    "DistrictInfo fields/properties missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(meta.TryGetValue("Amplitude.Mercury.Simulation.ArmyOvertimeActionController", out var stealMeta) &&
                       stealMeta.Fields.Contains("ArmyStealTerritoryActionAllocator"),
                    "ArmyOvertimeActionController.ArmyStealTerritoryActionAllocator missing in Amplitude.Mercury.Firstpass.dll.");
            }
        });

        run("R6A-4: SettlementStealFacts preserves L1 Annexation on UI lag, and all Track A files satisfy line caps, C# 7.3, and zero LocalEmpire/EffectMapper/DefinitionInspector", () =>
        {
            string root = FindRepoRoot();
            string stealPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SettlementStealFacts.cs");
            string stealCode = StripCSharpComments(File.ReadAllText(stealPath));

            Assert(stealCode.Contains("TryReadActiveStealCurrentTurn()", StringComparison.Ordinal) &&
                   stealCode.Contains("TryResolveStealObservedTurn(turn,requireUiTurn:false)!=turn", StringComparison.Ordinal) &&
                   stealCode.Contains("TryResolveStealObservedTurn(view.Meta.Turn, requireUiTurn: fromUiSnapshot)", StringComparison.Ordinal) &&
                   stealCode.Contains("gameSnap.Turn != expectedTurn", StringComparison.Ordinal) &&
                   !stealCode.Contains("UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn!=turn", StringComparison.Ordinal) &&
                   !stealCode.Contains("UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn != turn", StringComparison.Ordinal) &&
                   !stealCode.Contains("UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn!=view.Meta.Turn", StringComparison.Ordinal) &&
                   !stealCode.Contains("UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn != view.Meta.Turn", StringComparison.Ordinal),
                "SettlementStealFacts.cs must never drop live L1 Annexation or ActiveTerritorySteals on UI PresentationData turn lag.");

            (string RelPath, bool RequireCSharp73, bool IsExtractor)[] owned =
            {
                ("src/HumankindArena.Contracts/ConstructionCatalog.cs", true, false),
                ("src/HumankindArena.CliHost/Panels/CatalogQuote.cs", false, false),
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs", true, true),
                ("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs", true, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", true, true),
                ("src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs", true, true),
                ("src/HumankindArena.Orchestrator/Tests/CitiesBuyoutAndDistrictL1Tests.cs", false, false)
            };

            foreach (var (relPath, requireCSharp73, isExtractor) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {relPath}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 980, $"{relPath} has {lineCount} lines (cap <= 980).");
                string code = StripCSharpComments(File.ReadAllText(full));
                if (requireCSharp73)
                    AssertCSharp73Compatible(relPath, code);
                if (isExtractor)
                {
                    Assert(!code.Contains("DefinitionInspector", StringComparison.Ordinal),
                        $"{relPath} must never reference DefinitionInspector.");
                }
            }
        });
    }
}
