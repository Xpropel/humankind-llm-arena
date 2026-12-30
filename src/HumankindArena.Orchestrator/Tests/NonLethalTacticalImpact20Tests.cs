using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class NonLethalTacticalImpact20Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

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
            Path.GetDirectoryName(typeof(NonLethalTacticalImpact20Tests).Assembly.Location) ?? string.Empty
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

    private static (Dictionary<string, int> EnumValues, Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> Members) ReadFirstpassMetadata(string dllPath)
    {
        var enumValues = new Dictionary<string, int>(StringComparer.Ordinal);
        var members = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        var targetTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Amplitude.Mercury.Interop.BattleReportAction",
            "Amplitude.Mercury.Simulation.Battle"
        };

        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;

            if (full == "Amplitude.Mercury.Interop.BattleReportActionTypes")
            {
                foreach (FieldDefinitionHandle fh in td.GetFields())
                {
                    FieldDefinition fd = reader.GetFieldDefinition(fh);
                    ConstantHandle ch = fd.GetDefaultValue();
                    if (ch.IsNil) continue;
                    Constant constant = reader.GetConstant(ch);
                    if (constant.TypeCode != ConstantTypeCode.Int32) continue;
                    BlobReader br = reader.GetBlobReader(constant.Value);
                    enumValues[reader.GetString(fd.Name)] = br.ReadInt32();
                }
            }
            else if (targetTypes.Contains(full))
            {
                var fields = new HashSet<string>(StringComparer.Ordinal);
                foreach (FieldDefinitionHandle fh in td.GetFields())
                    fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));
                var methods = new HashSet<string>(StringComparer.Ordinal);
                foreach (MethodDefinitionHandle mh in td.GetMethods())
                    methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));
                members[full] = (fields, methods);
            }
        }
        return (enumValues, members);
    }

    private sealed class SimReportNode
    {
        internal int Type;
        internal SimReportNode[]? Children;
        internal int ChildrenCount;
        internal int AdditionalData;
        internal bool HasDistrictInfo;
    }

    private static bool SimIsCombatAction(int type) =>
        type is 27 or 26 or 35 or 36 or 37 or 38;

    private static bool SimContainsCombatAction(SimReportNode node, int depth = 0)
    {
        if (SimIsCombatAction(node.Type)) return true;
        if (node.ChildrenCount == 0) return false;
        if (depth >= 8 || node.ChildrenCount < 0 || node.Children == null || node.ChildrenCount > node.Children.Length)
            return true;
        for (int i = 0; i < node.ChildrenCount; i++)
        {
            if (SimContainsCombatAction(node.Children[i], depth + 1)) return true;
        }
        return false;
    }

    private static int SimCountUnexpectedAttackChildren(SimReportNode attack)
    {
        if (attack.ChildrenCount == 0) return 0;
        if (attack.ChildrenCount < 0 || attack.Children == null || attack.ChildrenCount > attack.Children.Length)
            return 1;
        int unexpected = 0;
        for (int i = 0; i < attack.ChildrenCount; i++)
        {
            SimReportNode child = attack.Children[i];
            bool allowed = child.Type is 61 or 67 or 32;
            if (!allowed || SimContainsCombatAction(child))
                unexpected++;
        }
        return unexpected;
    }

    private static EmpireCompleteHumanView BuildTacticalFrame(
        bool returned,
        bool moving = false,
        bool actorDead = false,
        bool fogApproachAfter = false,
        bool ack = false,
        int round = 1)
    {
        const int seat = 0;
        const int foe = 1;
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                GameId = "nonlethal-20",
                LoadId = "current",
                BridgeVersion = ArenaRelease.Current,
                Turn = 356,
                SandboxFrame = returned ? 340 : 330,
                WorldWidth = 12,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4,
                IsAlive = true
            }
        };
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true, IsAlive = true });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = foe, IsSelf = false, IsAlive = true });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 120;
        v.Map.ExploredTileCount = 4;
        v.Map.VisibleTileCount = 3;
        for (int i = 0; i < 4; i++)
        {
            string vis = i == 3 ? "ExploredFogged" : "LiveVisible";
            if (returned && fogApproachAfter && i == 1) vis = "ExploredFogged";
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = i,
                Column = i,
                Row = 0,
                TerrainType = "Plain",
                BattleUnitIndex = -1,
                MovementCost = null,
                BorderDistance = -1,
                VisibilityState = vis
            });
        }

        string phase = returned && ack ? "ContenderRoundAcknowledge" : "ContenderRound";
        int actorTile = returned && moving ? 1 : 0;
        var visibleArena = new List<int> { 0, 1, 2 };
        if (returned && fogApproachAfter) visibleArena.Remove(1);

        var actor = new BattleReportUnitDto
        {
            EmpireIndex = seat,
            UnitGuid = 44,
            ArmyGuid = 101,
            BattleUnitGuid = 88,
            TileIndex = actorTile,
            Column = actorTile,
            Row = 0,
            BattleUnitState = "Deployed",
            IsVisibleToViewer = true,
            IsDead = returned && actorDead,
            IsUndeployed = false,
            CanMove = !returned,
            CanAttack = !returned,
            DefinitionName = "Unit_LineInfantry",
            HealthRatio = returned && actorDead ? 0f : 0.7f,
            ViewerTurn = new BattleViewerUnitTurnDto
            {
                IsDeployedAndIdle = !returned,
                IsTurnFinished = returned,
                CannotAttackUnits = false,
                AttackCount = moving ? 0 : (returned ? 1 : 0),
                MoveAttackCount = moving ? (returned ? 1 : 0) : 0
            }
        };
        var enemy = new BattleReportUnitDto
        {
            EmpireIndex = foe,
            UnitGuid = 0,
            BattleUnitGuid = 0,
            TileIndex = 2,
            Column = 2,
            Row = 0,
            BattleUnitState = "Deployed",
            IsVisibleToViewer = true,
            IsDead = false,
            IsUndeployed = false,
            DefinitionName = "Unit_Musketeer",
            HealthRatio = returned ? 0.5f : 0.8f
        };

        var battle = new BattleCompleteState
        {
            BattleGuid = 45641,
            BattleState = phase,
            IsAmbush = false,
            CurrentRound = round,
            MaximumRoundCount = 6,
            AttackerEmpireIndex = seat,
            DefenderEmpireIndex = foe,
            EmpirePlayingIndex = returned && ack ? -1 : seat,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat,
                PlayerControlEnabled = true,
                BattleState = phase,
                ViewerRole = "Attacker",
                OwnGroupRole = "Attacker",
                OwnContenderVerified = true,
                RequireManualBattles = true,
                ForceAIControl = false,
                CurrentTurn = 0,
                VisibleArenaTiles = visibleArena
            },
            BattleUnits =
            {
                new BattleUnitDto { EmpireIndex = foe, TileIndex = 2, Column = 2, Row = 0, IsVisibleToViewer = true, IsDead = false }
            },
            Report = new BattleReportDto
            {
                Available = true,
                RoundCount = round,
                SimulationBattleState = phase,
                OwnEndRoundCount = 0,
                AttackerEmpireIndex = seat,
                DefenderEmpireIndex = foe,
                Units = { actor, enemy }
            }
        };
        if (!(returned && actorDead))
        {
            battle.BattleUnits.Insert(0, new BattleUnitDto
            {
                EmpireIndex = seat,
                TileIndex = actorTile,
                Column = actorTile,
                Row = 0,
                IsVisibleToViewer = true,
                IsDead = false
            });
        }

        v.Military.ActiveBattles.Add(battle);
        return v;
    }

    private static GameActionCommandDto BuildCommand(EmpireCompleteHumanView before, bool moving, int? via = null)
    {
        string op = moving ? TacticalRules.MoveAttack : TacticalRules.Attack;
        BattleCellRequest q = TacticalRules.Select(before, 45641, 88, 2, op, 0, via)!;
        return new GameActionCommandDto
        {
            ActionId = moving ? "mv-atk-1" : "dir-atk-1",
            ActionType = "battle_tactical",
            Parameters = TacticalRules.Bind(q, op)
        };
    }

    private static GameActionResultDto BuildTicket(
        EmpireCompleteHumanView before,
        GameActionCommandDto cmd,
        bool withImpact = true,
        decimal? damage = 0.3m,
        Action<JsonObject>? edit = null)
    {
        BattleCellRequest q = TacticalRules.Resolve(before, cmd.Parameters)!;
        BattleReportUnitDto actor = before.Military.ActiveBattles[0].Report.Units[0];
        string orderType = cmd.Parameters["operation"] == TacticalRules.MoveAttack
            ? "OrderBattleMoveAndAttack"
            : "OrderBattleAttack";
        JsonObject? impactNode = null;
        if (withImpact)
        {
            impactNode = JsonSerializer.SerializeToNode(new
            {
                cmd.ActionId,
                OrderType = orderType,
                Selection = q,
                OwnUnitGuid = actor.UnitGuid,
                AttackOrigin = q.PenultimateTileIndex ?? q.From,
                SelectionFrame = 331,
                ObservedAtFrame = 335,
                PrimaryAttackDamage = damage,
                PriorAttackCount = actor.ViewerTurn.AttackCount,
                PriorMoveAttackCount = actor.ViewerTurn.MoveAttackCount
            })!.AsObject();
            edit?.Invoke(impactNode);
        }

        return JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(new
        {
            cmd.ActionId,
            cmd.ActionType,
            OrderType = orderType,
            OrderResponse = "Valid",
            PostOrderResponse = "Valid",
            Succeeded = true,
            ObservedTargetImpact = impactNode
        }))!;
    }

    internal static void Run(Action<string, Action> run)
    {
        run("NonLethalImpact20-1: Amplitude.Mercury.Firstpass.dll PE metadata verifies BattleReportActionTypes enum values and Battle.Attack members", () =>
        {
            if (!File.Exists(FirstpassDllPath)) return;

            var (enumValues, members) = ReadFirstpassMetadata(FirstpassDllPath);

            var expectedEnums = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["UnitMove"] = 25,
                ["UnitMoveAndAttack"] = 26,
                ["UnitAttack"] = 27,
                ["UnitJoined"] = 32,
                ["ArtilleryStrike"] = 35,
                ["AirStrike"] = 36,
                ["MissileStrike"] = 37,
                ["NuclearStrike"] = 38,
                ["StartEmpireRound"] = 41,
                ["EndEmpireRound"] = 42,
                ["RoundAcknowledge"] = 43,
                ["BattleResult"] = 46,
                ["AfterAttackVisionCleanUp"] = 59,
                ["UpdateBattleDistricts"] = 61,
                ["UpdateBattleUnits"] = 67
            };
            foreach (var kv in expectedEnums)
            {
                Assert(enumValues.TryGetValue(kv.Key, out int actual) && actual == kv.Value,
                    $"BattleReportActionTypes.{kv.Key} expected {kv.Value}, got {(enumValues.ContainsKey(kv.Key) ? actual.ToString() : "missing")}.");
            }

            Assert(members.TryGetValue("Amplitude.Mercury.Interop.BattleReportAction", out var actionMeta),
                "Amplitude.Mercury.Interop.BattleReportAction missing from Firstpass DLL.");
            foreach (string field in new[]
            {
                "Type", "ChildrenCount", "Children", "BattleUnitInfo", "BattleVisibility",
                "DistrictInfo", "EmpireIndex", "EntityGUID", "AdditionalData"
            })
            {
                Assert(actionMeta.Fields.Contains(field), $"BattleReportAction.{field} missing from Firstpass DLL.");
            }

            Assert(members.TryGetValue("Amplitude.Mercury.Simulation.Battle", out var battleMeta),
                "Amplitude.Mercury.Simulation.Battle missing from Firstpass DLL.");
            foreach (string method in new[]
            {
                "Attack", "Attack_UnitPart", "Attack_DistrictPart", "ExecuteAttack", "ExecuteMoveAndAttack",
                "UpdateVisionBattleReport", "ReportBattleDistrictUpdate", "ReportUnitNeighboursUpdate",
                "TryReinforceEmpireAfterUnitAction",
                "Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleAttack",
                "Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleMoveAndAttack"
            })
            {
                Assert(battleMeta.Methods.Contains(method), $"Battle.{method} missing from Firstpass DLL.");
            }
        });

        run("NonLethalImpact20-2: OwnBattleDeathObserver invariants (allowed children, CheckTransition siblings, CanBreach AdditionalData, CannotAttackUnits, C# 7.3, <= 980, zero schema/patch drift)", () =>
        {
            string root = FindRepoRoot();
            string[] capped980 =
            {
                "src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tests/NonLethalTacticalImpact20Tests.cs"
            };
            foreach (string rel in capped980)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (cap <= 980).");
            }

            string obsPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OwnBattleDeathObserver.cs");
            string obsCode = StripCSharpComments(File.ReadAllText(obsPath));

            // Strict C# 7.3 / net472 + zero LocalEmpire/EffectMapper/DefinitionInspector
            Assert(!obsCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !obsCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !obsCode.Contains("DefinitionInspector", StringComparison.Ordinal),
                "OwnBattleDeathObserver.cs must contain zero LocalEmpire/EffectMapper/DefinitionInspector references.");
            Assert(!obsCode.Contains("is not ", StringComparison.Ordinal) &&
                   !Regex.IsMatch(obsCode, @"\bnew\(\)") &&
                   !Regex.IsMatch(obsCode, @"\bswitch\s*\{") &&
                   !obsCode.Contains("^1", StringComparison.Ordinal) &&
                   !obsCode.Contains("using var ", StringComparison.Ordinal) &&
                   !Regex.IsMatch(obsCode, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline) &&
                   !Regex.IsMatch(obsCode, @"\bis\s+""[^""]+""\s+or\s+"),
                "OwnBattleDeathObserver.cs must remain strictly C# 7.3 / net472 compliant.");

            // Core observer fixes: CannotAttackUnits, combat classifier, bounded recursion, allowed children, CheckTransition siblings, CanBreach AdditionalData
            Assert(obsCode.Contains("actor.ViewerTurn?.CannotAttackUnits==true", StringComparison.Ordinal),
                "OwnBattleDeathObserver.Observe must reject breach-only units with CannotAttackUnits==true.");
            Assert(obsCode.Contains("IsCombatReportAction(BattleReportActionTypes type)", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.UnitAttack", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.UnitMoveAndAttack", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.ArtilleryStrike", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.AirStrike", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.MissileStrike", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.NuclearStrike", StringComparison.Ordinal),
                "OwnBattleDeathObserver.IsCombatReportAction must classify all 6 native combat report action types.");
            Assert(obsCode.Contains("ContainsCombatAction(BattleReportAction node)", StringComparison.Ordinal) &&
                   obsCode.Contains("depth>=8", StringComparison.Ordinal) &&
                   obsCode.Contains("CountUnexpectedAttackChildren(BattleReportAction attack)", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.UpdateBattleDistricts", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.UpdateBattleUnits", StringComparison.Ordinal) &&
                   obsCode.Contains("BattleReportActionTypes.UnitJoined", StringComparison.Ordinal),
                "OwnBattleDeathObserver must implement bounded ContainsCombatAction and allow only UpdateBattleDistricts/UpdateBattleUnits/UnitJoined under UnitAttack.");
            Assert(obsCode.Contains("e.Children[0].Type!=BattleReportActionTypes.UnitMove || ContainsCombatAction(e.Children[0])", StringComparison.Ordinal) &&
                   obsCode.Contains("e.Children[1].Type!=BattleReportActionTypes.UnitAttack", StringComparison.Ordinal) &&
                   obsCode.Contains("extra.Type!=BattleReportActionTypes.UnitJoined || ContainsCombatAction(extra)", StringComparison.Ordinal),
                "OwnBattleDeathObserver must validate UnitMoveAndAttack Children[0]=UnitMove, Children[1]=UnitAttack, Children[2..]=UnitJoined without combat nesting.");
            Assert(obsCode.Contains("if (IsCombatReportAction(e.Type) || ContainsCombatAction(e))ambiguous=true;", StringComparison.Ordinal) &&
                   !obsCode.Contains("if (e.ChildrenCount!=0)ambiguous=true;", StringComparison.Ordinal),
                "OwnBattleDeathObserver must allow non-combat CheckTransition() sibling rows carrying UpdateBattleDistricts/UnitJoined.");
            Assert(obsCode.Contains("int expectedTargetData=unchecked((int)w.Contact);", StringComparison.Ordinal) &&
                   obsCode.Contains("if (attack.AdditionalData!=expectedTargetData)return null;", StringComparison.Ordinal) &&
                   obsCode.Contains("int unexpectedChildren=CountUnexpectedAttackChildren(attack);", StringComparison.Ordinal) &&
                   !obsCode.Contains("bool wallOnly=", StringComparison.Ordinal) &&
                   obsCode.Contains("visible,unexpectedChildren,false,", StringComparison.Ordinal) &&
                   obsCode.Contains("if (ambiguous || CountUnexpectedAttackChildren(attack)!=0 ||", StringComparison.Ordinal) &&
                   !obsCode.Contains("visible,attack.ChildrenCount,attack.DistrictInfo!=null,", StringComparison.Ordinal),
                "OwnBattleDeathObserver must verify AdditionalData==unchecked((int)w.Contact), pass unexpectedChildren + false to NativeMatch (no dead wallOnly), and guard lethal path with ambiguity/children/AdditionalData.");

            // Harmony patch signatures preserved verbatim
            Assert(obsCode.Contains("[HarmonyPatch(\"Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass\",\n            \"Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleAttack\")]", StringComparison.Ordinal) ||
                   (obsCode.Contains("\"Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass\"", StringComparison.Ordinal) &&
                    obsCode.Contains("\"Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleAttack\"", StringComparison.Ordinal) &&
                    obsCode.Contains("\"Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleMoveAndAttack\"", StringComparison.Ordinal) &&
                    obsCode.Contains("internal static class Direct", StringComparison.Ordinal) &&
                    obsCode.Contains("internal static class Moving", StringComparison.Ordinal)),
                "OwnBattleDeathObserver Harmony patch targets Direct/Moving must remain unchanged.");

            // Zero ObservedBattleImpact wire schema drift & BattleImpactChecks.NativeMatch signature untouched
            var impactProps = typeof(ObservedBattleImpact).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            Assert(impactProps.SetEquals(new[]
            {
                "ActionId", "OrderType", "Selection", "SelectionFrame", "ObservedAtFrame",
                "OwnUnitGuid", "AttackOrigin", "PriorAttackCount", "PriorMoveAttackCount", "PrimaryAttackDamage", "OwnIsDead"
            }), "ObservedBattleImpact wire properties must match exact schema.");
            MethodInfo? nativeMatch = typeof(BattleImpactChecks).GetMethod(nameof(BattleImpactChecks.NativeMatch), BindingFlags.Public | BindingFlags.Static);
            Assert(nativeMatch != null && nativeMatch.GetParameters().Length == 21,
                "BattleImpactChecks.NativeMatch signature must remain untouched.");

            // Behavioral verification of tree classification & CanBreach vs wall-only AdditionalData disambiguation
            var updateDistricts = new SimReportNode { Type = 61 };
            var updateUnits = new SimReportNode { Type = 67 };
            var unitJoinedWithVision = new SimReportNode { Type = 32, Children = new[] { updateDistricts }, ChildrenCount = 1 };
            var normalAttack = new SimReportNode
            {
                Type = 27,
                Children = new[] { updateDistricts, updateUnits, unitJoinedWithVision },
                ChildrenCount = 3
            };
            Assert(SimCountUnexpectedAttackChildren(normalAttack) == 0,
                "Normal UnitAttack with UpdateBattleDistricts, retaliation UpdateBattleUnits, and UnitJoined(UpdateBattleDistricts) must have 0 unexpected children.");

            var badChildAttack = new SimReportNode
            {
                Type = 27,
                Children = new[] { updateDistricts, new SimReportNode { Type = 34 } }, // UnitHealthSet
                ChildrenCount = 2
            };
            Assert(SimCountUnexpectedAttackChildren(badChildAttack) == 1,
                "Unexpected non-whitelisted child under UnitAttack must yield unexpectedChildren > 0.");

            var nestedCombatJoined = new SimReportNode
            {
                Type = 32,
                Children = new[] { new SimReportNode { Type = 27 } },
                ChildrenCount = 1
            };
            Assert(SimContainsCombatAction(nestedCombatJoined) &&
                   SimCountUnexpectedAttackChildren(new SimReportNode { Type = 27, Children = new[] { nestedCombatJoined }, ChildrenCount = 1 }) == 1,
                "Nested combat action inside UnitJoined must be flagged.");

            var endRoundWithChildren = new SimReportNode
            {
                Type = 42, // EndEmpireRound
                Children = new[] { updateDistricts, unitJoinedWithVision },
                ChildrenCount = 2
            };
            Assert(!SimIsCombatAction(endRoundWithChildren.Type) && !SimContainsCombatAction(endRoundWithChildren),
                "CheckTransition() non-combat sibling rows carrying UpdateBattleDistricts/UnitJoined must not be flagged ambiguous.");

            var siblingArtillery = new SimReportNode { Type = 35 };
            Assert(SimIsCombatAction(siblingArtillery.Type) && SimContainsCombatAction(siblingArtillery),
                "Sibling combat strike must be flagged ambiguous.");

            // Deep nesting (> 8) fails closed
            var deep = new SimReportNode { Type = 61 };
            for (int d = 0; d < 9; d++)
                deep = new SimReportNode { Type = 32, Children = new[] { deep }, ChildrenCount = 1 };
            Assert(SimContainsCombatAction(deep), "Excessive child recursion depth (> 8) must fail closed.");

            // CanBreach vs wall-only AdditionalData check passed into real BattleImpactChecks.NativeMatch
            const ulong contactGuid = 0x00000002_80001234UL;
            const ulong districtGuid = 0x00000003_00009999UL;
            var view = BuildTacticalFrame(false);
            var q = TacticalGuard.Select(view, 45641, 88, 2, TacticalGuard.Attack)!;
            int expectedData = unchecked((int)contactGuid);
            var breachHit = new SimReportNode
            {
                Type = 27,
                Children = new[] { updateDistricts },
                ChildrenCount = 1,
                AdditionalData = unchecked((int)contactGuid),
                HasDistrictInfo = true
            };
            var wallOnlyHit = new SimReportNode
            {
                Type = 27,
                Children = new[] { updateDistricts },
                ChildrenCount = 1,
                AdditionalData = unchecked((int)districtGuid),
                HasDistrictInfo = true
            };
            bool breachCoDamageWallOnly = breachHit.HasDistrictInfo && breachHit.AdditionalData != expectedData;
            bool wallOnlyAttack = wallOnlyHit.HasDistrictInfo && wallOnlyHit.AdditionalData != expectedData;
            Assert(breachHit.AdditionalData == expectedData &&
                   BattleImpactChecks.NativeMatch(q, 0, 44, contactGuid, 1, 0, 88, 0, 88, 44, 0, 1, contactGuid, 2,
                       false, false, true, SimCountUnexpectedAttackChildren(breachHit), breachCoDamageWallOnly, 0.5m, 0.3m),
                "CanBreach co-damage with matching AdditionalData must pass BattleImpactChecks.NativeMatch.");
            Assert(wallOnlyHit.AdditionalData != expectedData &&
                   !BattleImpactChecks.NativeMatch(q, 0, 44, contactGuid, 1, 0, 88, 0, 88, 44, 0, 1, contactGuid, 2,
                       false, false, true, SimCountUnexpectedAttackChildren(wallOnlyHit), wallOnlyAttack, 0.8m, 0m),
                "Wall-only attack (DistrictInfo!=null with district AdditionalData) must be rejected by BattleImpactChecks.NativeMatch.");
        });

        run("NonLethalImpact20-3: BattleOrderEvidence verifies non-lethal attack_unit and retaliation-killed move_attack with via while rejecting missing impact or wrong via", () =>
        {
            static (OrderOutcomeKind Outcome, string Feedback) Verify(
                EmpireCompleteHumanView before,
                EmpireCompleteHumanView after,
                GameActionCommandDto cmd,
                GameActionResultDto ticket) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);

            // (a) Non-lethal direct attack_unit with valid ObservedTargetImpact -> Applied (not PendingOrUnverified)
            {
                var before = BuildTacticalFrame(returned: false, moving: false);
                var after = BuildTacticalFrame(returned: true, moving: false, ack: false);
                var cmd = BuildCommand(before, moving: false);
                var ticket = BuildTicket(before, cmd, withImpact: true, damage: 0.3m);
                var verdict = Verify(before, after, cmd, ticket);
                Assert(verdict.Outcome == OrderOutcomeKind.Applied && verdict.Feedback.Contains("0.3", StringComparison.Ordinal),
                    $"Non-lethal attack_unit with valid ObservedTargetImpact must verify Applied, got {verdict.Outcome}: {verdict.Feedback}");

                var noImpact = BuildTicket(before, cmd, withImpact: false);
                var unverified = Verify(before, after, cmd, noImpact);
                Assert(unverified.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Non-lethal attack_unit without ObservedTargetImpact must stay PendingOrUnverified, got {unverified.Outcome}.");
            }

            // (b) Non-lethal move_attack with explicit via=1 where attacker dies from counter-attack:
            //     actor.IsDead==true && actor.TileIndex==via && ObservedTargetImpact!=null -> Applied (both when via stays visible AND when via fogs after own unit dies)
            foreach (bool fogAfter in new[] { false, true })
            {
                var before = BuildTacticalFrame(returned: false, moving: true);
                var after = BuildTacticalFrame(returned: true, moving: true, actorDead: true, fogApproachAfter: fogAfter);
                var cmd = BuildCommand(before, moving: true, via: 1);
                var ticket = BuildTicket(before, cmd, withImpact: true, damage: 0.25m);
                var verdict = Verify(before, after, cmd, ticket);
                Assert(verdict.Outcome == OrderOutcomeKind.Applied && verdict.Feedback.Contains("0.25", StringComparison.Ordinal),
                    $"Retaliation-killed move_attack with via=1 (fogAfter={fogAfter}) and valid ObservedTargetImpact must verify Applied, got {verdict.Outcome}: {verdict.Feedback}");
            }

            // (c) Negative controls on retaliation-killed move_attack:
            //     1) Missing ObservedTargetImpact -> rejected
            {
                var before = BuildTacticalFrame(returned: false, moving: true);
                var after = BuildTacticalFrame(returned: true, moving: true, actorDead: true);
                var cmd = BuildCommand(before, moving: true, via: 1);
                var noImpact = BuildTicket(before, cmd, withImpact: false);
                var verdict = Verify(before, after, cmd, noImpact);
                Assert(verdict.Outcome != OrderOutcomeKind.Applied,
                    $"Dead attacker move_attack with ObservedTargetImpact==null must be rejected, got {verdict.Outcome}.");
            }

            //     2) Wrong TileIndex (actor.TileIndex=0 != via=1) -> rejected
            {
                var before = BuildTacticalFrame(returned: false, moving: true);
                var after = BuildTacticalFrame(returned: true, moving: true, actorDead: true);
                var deadActor = after.Military.ActiveBattles[0].Report.Units[0];
                deadActor.TileIndex = 0;
                deadActor.Column = 0;
                var cmd = BuildCommand(before, moving: true, via: 1);
                var ticket = BuildTicket(before, cmd, withImpact: true, damage: 0.25m);
                var verdict = Verify(before, after, cmd, ticket);
                Assert(verdict.Outcome != OrderOutcomeKind.Applied,
                    $"Dead attacker move_attack at wrong TileIndex!=via must be rejected, got {verdict.Outcome}.");
            }

            //     3) Forged ObservedTargetImpact (wrong AttackOrigin or negative damage) -> rejected
            {
                var before = BuildTacticalFrame(returned: false, moving: true);
                var after = BuildTacticalFrame(returned: true, moving: true, actorDead: true);
                var cmd = BuildCommand(before, moving: true, via: 1);
                var badOrigin = BuildTicket(before, cmd, withImpact: true, damage: 0.25m, edit: x => x["AttackOrigin"] = 0);
                var badDamage = BuildTicket(before, cmd, withImpact: true, damage: -0.1m);
                Assert(Verify(before, after, cmd, badOrigin).Outcome != OrderOutcomeKind.Applied &&
                       Verify(before, after, cmd, badDamage).Outcome != OrderOutcomeKind.Applied,
                    "Dead attacker move_attack with malformed ObservedTargetImpact must be rejected.");
            }

            //     4) Living attacker on move_attack with fogged approach tile in after -> still rejected
            {
                var before = BuildTacticalFrame(returned: false, moving: true);
                var after = BuildTacticalFrame(returned: true, moving: true, actorDead: false, fogApproachAfter: true);
                var cmd = BuildCommand(before, moving: true, via: 1);
                var ticket = BuildTicket(before, cmd, withImpact: true, damage: 0.25m);
                Assert(Verify(before, after, cmd, ticket).Outcome != OrderOutcomeKind.Applied,
                    "Living attacker move_attack with lost approach sight in after must still be rejected.");
            }
        });

        run("NonLethalImpact20-4: SimulationOrderToolHandler attach_territory_to_city settle-poll reads campSettlementGuid primary with outpostSettlementGuid fallback", () =>
        {
            string root = FindRepoRoot();
            string handlerPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs");
            string handlerCode = StripCSharpComments(File.ReadAllText(handlerPath));

            Assert(handlerCode.Contains("ResolveAttachCampSettlementGuid(cmd.Parameters)", StringComparison.Ordinal) &&
                   handlerCode.Contains("\"campSettlementGuid\"", StringComparison.Ordinal) &&
                   handlerCode.Contains("\"outpostSettlementGuid\"", StringComparison.Ordinal),
                "SimulationOrderToolHandler.cs must resolve attach_territory_to_city campSettlementGuid primary with outpostSettlementGuid fallback.");

            // Behavioral precedence checks
            Assert(SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(
                       new Dictionary<string, string> { ["campSettlementGuid"] = "3797" }) == 3797UL,
                "Primary campSettlementGuid must be parsed.");
            Assert(SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(
                       new Dictionary<string, string> { ["outpostSettlementGuid"] = "3797" }) == 3797UL,
                "Legacy outpostSettlementGuid fallback must be parsed when campSettlementGuid is absent.");
            Assert(SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(
                       new Dictionary<string, string> { ["campSettlementGuid"] = "3797", ["outpostSettlementGuid"] = "9999" }) == 3797UL,
                "campSettlementGuid must take precedence over outpostSettlementGuid when both exist.");
            Assert(SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(
                       new Dictionary<string, string> { ["campSettlementGuid"] = "   ", ["outpostSettlementGuid"] = "3797" }) == 3797UL,
                "Blank campSettlementGuid must fall back to outpostSettlementGuid.");
            Assert(SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(
                       new Dictionary<string, string> { ["campSettlementGuid"] = "invalid", ["outpostSettlementGuid"] = "3797" }) == 0UL,
                "Non-blank malformed campSettlementGuid must return 0 instead of silently using stale fallback.");
            Assert(SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(new Dictionary<string, string>()) == 0UL &&
                   SimulationOrderToolHandler.ResolveAttachCampSettlementGuid(null) == 0UL,
                "Empty or null parameters must return 0.");
        });
    }
}
