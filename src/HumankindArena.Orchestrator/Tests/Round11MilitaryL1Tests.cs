using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

public static class Round11MilitaryL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";
    private const string DataDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Data.dll";

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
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

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round11A-1: MilitaryL1Pools binds all IL-verified synchronous Sandbox pools with zero UI snapshot reads and matches Amplitude.Mercury.Firstpass.dll metadata", () =>
        {
            string root = FindRepoRoot();
            string poolsRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryL1Pools.cs"));
            string poolsCode = StripCSharpComments(poolsRaw);

            Assert(!poolsCode.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !poolsCode.Contains("PresentationData", StringComparison.Ordinal) &&
                   !poolsRaw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !poolsCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !poolsCode.Contains("DefinitionInspector", StringComparison.Ordinal),
                "MilitaryL1Pools.cs must be pure read-only L1 with zero UISnapshots, PresentationData, LocalEmpire, EffectMapper, or DefinitionInspector.");

            foreach (string token in new[]
                     {
                         "AccessTools.TypeByName(\"Amplitude.Mercury.Sandbox.Sandbox\")",
                         "AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.World\")",
                         "AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.AgentAncillary\")",
                         "AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.StealingTradeAncillary\")",
                         "AccessTools.Property(SandboxType, \"Turn\")",
                         "Field(SandboxType, \"NumberOfMajorEmpires\")",
                         "Field(SandboxType, \"World\")",
                         "Field(SandboxType, \"AgentAncillary\")",
                         "Field(SandboxType, \"StealingTradeAncillary\")",
                         "Field(WorldSimType, \"SquadronInfo\")",
                         "Field(WorldSimType, \"SquadronUnitInfo\")",
                         "Field(WorldSimType, \"ArmyInfo\")",
                         "Field(WorldSimType, \"DistrictInfo\")",
                         "Field(WorldSimType, \"DistrictInfoMap\")",
                         "Field(WorldSimType, \"TerritoryInfo\")",
                         "Field(AgentAncillaryType, \"InfiltrationInfoAllocator\")",
                         "Field(StealingTradeAncillaryType, \"StealingTradeInfoAllocator\")",
                         "Field(DeptDevType, \"CurrentEraIndex\")",
                         "AccessTools.Method(DeptDevType, \"GetCurrentEraDefinition\", Type.EmptyTypes)",
                         "allocator.Capacity",
                         "allocator.Frame < 0",
                         "candidate.PoolAllocationIndex != s || candidate.TileIndex != tile || candidate.SimulationEntityGUID == 0UL"
                     })
            {
                Assert(poolsCode.Contains(token, StringComparison.Ordinal),
                    $"MilitaryL1Pools.cs missing required IL-verified L1 binding or guard `{token}`.");
            }

            if (File.Exists(FirstpassDllPath))
            {
                var pe = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Sandbox.Sandbox",
                    "Amplitude.Mercury.Sandbox.SandboxManager",
                    "Amplitude.Mercury.Simulation.World",
                    "Amplitude.Mercury.Simulation.AgentAncillary",
                    "Amplitude.Mercury.Simulation.StealingTradeAncillary",
                    "Amplitude.Mercury.Simulation.SimulationEntity",
                    "Amplitude.Mercury.Simulation.Empire",
                    "Amplitude.Mercury.Simulation.MajorEmpire",
                    "Amplitude.Mercury.Simulation.Agency",
                    "Amplitude.Mercury.Simulation.DepartmentOfDevelopment",
                    "Amplitude.Mercury.PoolAllocator`1",
                    "Amplitude.Mercury.Interop.SquadronInfo",
                    "Amplitude.Mercury.Interop.SquadronUnitInfo",
                    "Amplitude.Mercury.Interop.ArmyInfo",
                    "Amplitude.Mercury.Interop.DistrictInfo",
                    "Amplitude.Mercury.Interop.TerritoryInfo",
                    "Amplitude.Mercury.Interop.InfiltrationInfo",
                    "Amplitude.Mercury.Interop.StealingTradeInfo");

                Assert(pe.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sandbox) &&
                       sandbox.Fields.Contains("World") &&
                       sandbox.Fields.Contains("AgentAncillary") &&
                       sandbox.Fields.Contains("StealingTradeAncillary") &&
                       sandbox.Fields.Contains("NumberOfMajorEmpires") &&
                       sandbox.Props.Contains("Turn"),
                    "Sandbox L1 fields/properties missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Sandbox.SandboxManager", out var mgr) &&
                       mgr.Fields.Contains("Sandbox"),
                    "SandboxManager.Sandbox missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.World", out var world) &&
                       world.Fields.Contains("SquadronInfo") &&
                       world.Fields.Contains("SquadronUnitInfo") &&
                       world.Fields.Contains("ArmyInfo") &&
                       world.Fields.Contains("DistrictInfo") &&
                       world.Fields.Contains("DistrictInfoMap") &&
                       world.Fields.Contains("TerritoryInfo"),
                    "World L1 pool fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.AgentAncillary", out var agent) &&
                       agent.Fields.Contains("InfiltrationInfoAllocator"),
                    "AgentAncillary.InfiltrationInfoAllocator missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.StealingTradeAncillary", out var trade) &&
                       trade.Fields.Contains("StealingTradeInfoAllocator"),
                    "StealingTradeAncillary.StealingTradeInfoAllocator missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.DepartmentOfDevelopment", out var deptDev) &&
                       deptDev.Fields.Contains("CurrentEraIndex") &&
                       deptDev.Fields.Contains("majorEmpire") &&
                       deptDev.Methods.Contains("GetCurrentEraDefinition"),
                    "DepartmentOfDevelopment L1 members missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.PoolAllocator`1", out var pool) &&
                       pool.Props.Contains("Capacity") &&
                       pool.Props.Contains("Frame") &&
                       pool.Props.Contains("Item"),
                    "PoolAllocator<T> Capacity/Frame/Item properties missing in Amplitude.Mercury.Firstpass.dll.");

                foreach (string infoType in new[]
                         {
                             "Amplitude.Mercury.Interop.SquadronInfo",
                             "Amplitude.Mercury.Interop.SquadronUnitInfo",
                             "Amplitude.Mercury.Interop.ArmyInfo",
                             "Amplitude.Mercury.Interop.DistrictInfo",
                             "Amplitude.Mercury.Interop.InfiltrationInfo",
                             "Amplitude.Mercury.Interop.StealingTradeInfo"
                         })
                {
                    Assert(pe.TryGetValue(infoType, out var info) && info.Fields.Contains("PoolAllocationIndex"),
                        $"{infoType}.PoolAllocationIndex missing in Amplitude.Mercury.Firstpass.dll.");
                }
            }

            if (File.Exists(DataDllPath))
            {
                var dataPe = ReadPeTypeMembers(DataDllPath, "Amplitude.Mercury.Data.Simulation.EraDefinition");
                Assert(dataPe.TryGetValue("Amplitude.Mercury.Data.Simulation.EraDefinition", out var eraDef) &&
                       eraDef.Fields.Contains("EraIndex"),
                    "EraDefinition.EraIndex missing in Amplitude.Mercury.Data.dll.");
            }
        });

        Run("Round11A-2: MilitaryAndCombatExtractor upgrades Squadrons, ReadFormationUiFacts, and steal turn gate to L1 primary with guarded UI fallback and preserves FoW/stealth/desensitizer guards", () =>
        {
            string root = FindRepoRoot();
            string milPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs");
            string milRaw = File.ReadAllText(milPath);
            string milCode = StripCSharpComments(milRaw);

            foreach (string token in new[]
                     {
                         "MilitaryL1Pools.MatchesLiveTurn(view.Meta.Turn, uiGameData?.CurrentTurn)",
                         "MilitaryL1Pools.TryGetSquadronPools(",
                         "var uiSq = !hasL1Sq && uiGameData != null ? uiGameData.SquadronInfo : default(ArrayWithFrame<SquadronInfo>);",
                         "var sq = hasL1Sq ? l1SqPool[i] : uiSq[i];",
                         "var carrier = hasL1Sq ? l1ArmyPool[sq.AircraftCarrierArmyIndex] : uiGameData.ArmyInfo[sq.AircraftCarrierArmyIndex];",
                         "var su = hasL1Sq ? l1SqUnitPool[uIdx] : uiGameData.SquadronUnitInfo[uIdx];",
                         "bool hasL1 = MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool, out int l1Cap);",
                         "var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;",
                         "var ai = hasL1 ? l1Pool[i] : uiData.ArmyInfo[i];",
                         "if (!hasL1 && ai.ArmyState==ArmyState.CuttingForest"
                     })
            {
                Assert(milCode.Contains(token, StringComparison.Ordinal),
                    $"MilitaryAndCombatExtractor.cs missing synchronous L1 primary / guarded fallback token `{token}`.");
            }

            // Preserve FoW, stealth concealment, own-roster verification, desensitizer, and CutForest fallback invariants.
            foreach (string preserved in new[]
                     {
                         "sq.PoolAllocationIndex != i",
                         "su.PoolAllocationIndex != uIdx",
                         "IsArmyInvisibleToViewer(aircraft, me.EmpireIndex)",
                         "TryOwnCollection(me.EmpireIndex, sqDto.SquadronGuid, sq.TileIndex, true, out var roster)",
                         "ForeignArmyDesensitizer.Sanitize(sqDto)",
                         "ReadOwnSquadronSimDetails(me.EmpireIndex, sqDto, roster, gameSnap);",
                         "uiData.ExtendedInfoPerArmyInfoIndex[i].CutForestActionInfo",
                         "TryReadOwnCutForestFromSim(viewerEmpire.EmpireIndex, dto);",
                         "ForeignArmyDesensitizer.Sanitize(dto);"
                     })
            {
                Assert(milCode.Contains(preserved, StringComparison.Ordinal),
                    $"MilitaryAndCombatExtractor.cs lost required FoW/stealth/roster invariant `{preserved}`.");
            }
        });

        Run("Round11A-3: ArmyReadiness, StrikePreview, and PlayerReportOrders read synchronous L1 ArmyInfo / DistrictInfo primary with fail-closed short-circuit and guarded UI fallback", () =>
        {
            string root = FindRepoRoot();
            string readiness = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ArmyReadiness.cs")));
            string strike = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "StrikePreview.cs")));
            string reports = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerReportOrders.cs")));

            // ArmyReadiness: both SameOwnOrderArmy and SameRoutes use L1 World.ArmyInfo with tear-check and guarded fallback.
            Assert(readiness.Contains("MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool,out int l1Cap)", StringComparison.Ordinal) &&
                   readiness.Contains("var data=hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;", StringComparison.Ordinal) &&
                   readiness.Contains("var row=hasL1 ? l1Pool[i] : data.ArmyInfo[i];", StringComparison.Ordinal) &&
                   readiness.Contains("l1Pool.Frame!=frame0", StringComparison.Ordinal) &&
                   readiness.Contains("row.PoolAllocationIndex==i", StringComparison.Ordinal) &&
                   readiness.Contains("if (EnabledMethod == null) return false;", StringComparison.Ordinal) &&
                   readiness.Contains("IsLockedByBattle", StringComparison.Ordinal),
                "ArmyReadiness.cs must use L1 World.ArmyInfo primary with frame tear-check, guarded UI fallback, and preserved readiness guards.");

            // StrikePreview: L1 DistrictInfoMap + DistrictInfo primary; live L1 miss short-circuits without falling back to stale UI.
            Assert(strike.Contains("MilitaryL1Pools.TryGetDistrictInfoAtTile(q.Tile, out district, out slot, out bool hasL1Dist)", StringComparison.Ordinal) &&
                   strike.Contains("else if (hasL1Dist)", StringComparison.Ordinal) &&
                   strike.Contains("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal) &&
                   strike.Contains("district.PoolAllocationIndex==slot", StringComparison.Ordinal) &&
                   strike.Contains("StrikePreviewRules.Safe(fresh,input,reply)", StringComparison.Ordinal),
                "StrikePreview.cs must read L1 DistrictInfo primary, fail closed when live L1 pool reports no district, and fall back to UI only when L1 pool is unavailable.");

            // PlayerReportOrders: ArtilleryParticipant DistrictInfo lookup upgraded to L1 primary with guarded UI fallback.
            Assert(reports.Contains("MilitaryL1Pools.TryGetDistrictInfoAtTile(targetTile, out var l1Row, out int l1Slot, out bool hasL1Dist)", StringComparison.Ordinal) &&
                   reports.Contains("l1Row.PoolAllocationIndex == l1Slot && l1Row.EmpireIndex == seat && l1Row.TileIndex == targetTile", StringComparison.Ordinal) &&
                   reports.Contains("else if (!hasL1Dist)", StringComparison.Ordinal) &&
                   reports.Contains("dRow.PoolAllocationIndex == slot", StringComparison.Ordinal) &&
                   reports.Contains("TryReadPublishedReportsL1(seat, out List<BombardmentAftermathInfo> liveRows)", StringComparison.Ordinal),
                "PlayerReportOrders.cs must read L1 DistrictInfo primary in ArtilleryParticipant with guarded UI fallback and preserve BombardmentAftermathManager L1 traversal.");
        });

        Run("Round11A-4: CombatAndAirPreviews Operations, Extended, and Stealth read synchronous L1 Infiltration/StealingTrade/TerritoryInfo pools primary while preserving every Round 3 stealth anti-probing guard", () =>
        {
            string root = FindRepoRoot();
            string ops = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Operations.cs")));
            string ext = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs")));
            string stealth = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Stealth.cs")));

            // Operations: InfiltrationInfoAllocator L1 primary in both matchedActive and CurrentModeA + Round 3 anti-probing guards intact.
            Assert(ops.Contains("MilitaryL1Pools.TryGetInfiltrationInfoPool(out var l1Pool, out int l1Cap)", StringComparison.Ordinal) &&
                   ops.Contains("var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;", StringComparison.Ordinal) &&
                   ops.Contains("var info = hasL1 ? l1Pool[infoIndex] : uiData.InfiltrationInfo[infoIndex];", StringComparison.Ordinal) &&
                   ops.Contains("var info = hasL1 ? l1Pool[i] : uiData.InfiltrationInfo[i];", StringComparison.Ordinal) &&
                   ops.Contains("var info = hasL1 ? l1Pool[resolvedInfoIndex] : uiData.InfiltrationInfo[resolvedInfoIndex];", StringComparison.Ordinal) &&
                   ops.Contains("l1Pool.Frame != frame0", StringComparison.Ordinal) &&
                   ops.Contains("info.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   ops.Contains("matches != 1", StringComparison.Ordinal) &&
                   ops.Contains("infType == InfiltrationType.ArmyDecoy", StringComparison.Ordinal) &&
                   ops.Contains("FieldIdentity.VisibleForeignArmy(before, tileIndex)", StringComparison.Ordinal) &&
                   ops.Contains("IsArmyInvisibleToViewer(tileArmy, viewer)", StringComparison.Ordinal),
                "CombatAndAirPreviews.Operations.cs must use L1 InfiltrationInfoAllocator primary with tear-check and preserve all Round 3 stealth guards.");

            // Extended: StealingTradeInfoAllocator L1 primary in both matchedActive and Current().
            Assert(ext.Contains("MilitaryL1Pools.TryGetStealingTradeInfoPool(out var l1Pool, out int l1Cap)", StringComparison.Ordinal) &&
                   ext.Contains("var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;", StringComparison.Ordinal) &&
                   ext.Contains("var st = hasL1 ? l1Pool[infoIndex] : uiData.StealingTradeInfo[infoIndex];", StringComparison.Ordinal) &&
                   ext.Contains("var st = hasL1 ? l1Pool[i] : uiData.StealingTradeInfo[i];", StringComparison.Ordinal) &&
                   ext.Contains("var st = hasL1 ? l1Pool[resolvedInfoIndex] : uiData.StealingTradeInfo[resolvedInfoIndex];", StringComparison.Ordinal) &&
                   ext.Contains("l1Pool.Frame != frame0", StringComparison.Ordinal) &&
                   ext.Contains("st.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   ext.Contains("matches != 1", StringComparison.Ordinal),
                "CombatAndAirPreviews.Extended.cs must use L1 StealingTradeInfoAllocator primary with tear-check and preserve PoolAllocationIndex/matches==1 guards.");

            // Stealth: LiveStealthPin verifies L1 MajorEmpire era/turn + World.TerritoryInfo primary with guarded UI fallback.
            Assert(stealth.Contains("MilitaryL1Pools.TryVerifyLiveMajorEmpireEra(", StringComparison.Ordinal) &&
                   stealth.Contains("MilitaryL1Pools.TryGetTerritoryInfo(index,out pin,out bool hasL1Terr)", StringComparison.Ordinal) &&
                   stealth.Contains("if(hasL1Empire)", StringComparison.Ordinal) &&
                   stealth.Contains("if(hasL1Terr)", StringComparison.Ordinal) &&
                   stealth.Contains("pin.IsEdgeOfTheWorld", StringComparison.Ordinal) &&
                   stealth.Contains("pin.AdministrativeDistrictGUID", StringComparison.Ordinal) &&
                   stealth.Contains("h.VisibleDistrictGuid==pin.AdministrativeDistrictGUID", StringComparison.Ordinal),
                "CombatAndAirPreviews.Stealth.cs must verify L1 MajorEmpire era/turn and World.TerritoryInfo primary with guarded UI fallback and preserve FoW/pin checks.");
        });

        Run("Round11A-5: Strict line-count ceilings (MilitaryAndCombatExtractor <= 970, all owned files <= 970), zero LocalEmpire/EffectMapper, and C# 7.3 hygiene", () =>
        {
            string root = FindRepoRoot();
            string forbiddenLocal = "Local" + "Empire";
            var fileScopedNs = new Regex(@"^\s*namespace\s+[^\r\n;{]+;", RegexOptions.Multiline | RegexOptions.Compiled);
            var targetTypedNew = new Regex(@"(?<![A-Za-z0-9_\.])new\s*\(\s*\)", RegexOptions.Compiled);
            var switchExpr = new Regex(@"\bswitch\s*\{", RegexOptions.Compiled);

            (string RelPath, int MaxLines, bool StrictCs73All)[] files =
            {
                ("src/HumankindLLMBridge/Extractors/MilitaryL1Pools.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/ArmyReadiness.cs", 970, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Stealth.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/StrikePreview.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/PlayerReportOrders.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/Round11MilitaryL1Tests.cs", 970, false)
            };

            foreach (var (relPath, maxLines, strictCs73All) in files)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 11 Track A file: {relPath}");
                string raw = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines,
                    $"{relPath} has {lines} lines (strict cap <= {maxLines}).");

                if (relPath.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal))
                {
                    string code = StripCSharpComments(raw);
                    Assert(!code.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase) &&
                           !code.Contains("EffectMapper", StringComparison.Ordinal) &&
                           !code.Contains("DefinitionInspector", StringComparison.Ordinal),
                        $"{relPath} must contain zero LocalEmpire, EffectMapper, or DefinitionInspector references.");

                    Assert(!fileScopedNs.IsMatch(code) &&
                           !code.Contains("??=", StringComparison.Ordinal) &&
                           !targetTypedNew.IsMatch(code) &&
                           !code.Contains("is not null", StringComparison.Ordinal) &&
                           !code.Contains("^1", StringComparison.Ordinal),
                        $"{relPath} contains disallowed C# 8+ syntax.");

                    if (strictCs73All)
                    {
                        Assert(!code.Contains("using var ", StringComparison.Ordinal) &&
                               !switchExpr.IsMatch(code),
                            $"{relPath} must stay strictly C# 7.3 / net472 compatible.");
                    }
                }
            }
        });
    }
}
