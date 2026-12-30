using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-13 SR14-IL failure-flag decoding, sync-thread diagnostics, and CliHost refusal rendering suite:
/// - SR13-WC-1: Lossless NativeFlags.Describe parity across SandboxWondersL1Access (EWC ConstructionFailureFlags),
///   SandboxWondersL1Access.Wonders (claim/unclaim/claim-any ArtificialWonderFailureFlags + typed None arg),
///   CultureReadings, and NativeFlags (unsigned high bit, unknown hex bit, zero sensitive masking of wonder/EWC/civic flags).
/// - SR13-WC-2: SandboxOrderDiagnostics sync-thread marshaling fix for FillCivicActivateFailureFlags /
///   FillCivicCancelFailureFlags, osmosis pool/owner/mask audit (SR14 IL L1313-1486), and wonder/EWC routing pins.
/// - SR13-WC-3: Live CliHost refusal rendering across WonderClaimCard, Batch2PanelRendering (wonder/EWC tags),
///   ProgressionAndSocietyPanels.Osmosis (CivicsShakedown Undefined + DiscardedCivicsShakedown + NotEnoughMoney),
///   and ReligionAndCivicsPanels (CivicForbiddenByOther, MustBeAvailable, IsNotReversible).
/// - SR13-WC-4: File caps, exact EOLs (CRLF preserved vs LF), zero BOM, lexical delimiter balance,
///   C# 7.3 Bridge safety, and strict purity.
/// </summary>
public static class SR13WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR13-WC-1: Wonder, EWC, and civic refusal flags decode losslessly via NativeFlags.Describe with zero false masking", () =>
        {
            string root = FindRepoRoot();
            string l1 = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxWondersL1Access.cs")));
            string l1Wonders = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxWondersL1Access.Wonders.cs")));
            string nativeFlags = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/NativeFlags.cs")));
            string cultureReadings = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/Extractors/CultureReadings.cs")));

            Assert(l1.Contains("view.FailureFlags = NativeFlags.Describe(failureFlags) ?? string.Empty;", StringComparison.Ordinal) &&
                   !l1.Contains("failureFlags.ToString()", StringComparison.Ordinal),
                "SandboxWondersL1Access.cs must decode EWC ConstructionFailureFlags via NativeFlags.Describe.");

            Assert(l1Wonders.Contains("object[] args={owner,matches[0].Index,ArtificialWonderFailureFlags.None};", StringComparison.Ordinal) &&
                   l1Wonders.Contains("object[] args = { empire, wonderIndex, ArtificialWonderFailureFlags.None };", StringComparison.Ordinal) &&
                   l1Wonders.Contains("failureFlags = NativeFlags.Describe(args[2]) ?? string.Empty;", StringComparison.Ordinal) &&
                   l1Wonders.Contains("object[] args = { empire, ArtificialWonderFailureFlags.None };", StringComparison.Ordinal) &&
                   l1Wonders.Contains("failureFlags = NativeFlags.Describe(args[1]) ?? string.Empty;", StringComparison.Ordinal) &&
                   !l1Wonders.Contains("args[2].ToString()", StringComparison.Ordinal) &&
                   !l1Wonders.Contains("args[1].ToString()", StringComparison.Ordinal),
                "SandboxWondersL1Access.Wonders.cs must pass typed ArtificialWonderFailureFlags.None and decode via NativeFlags.Describe.");

            Assert(cultureReadings.Contains("return NativeFlags.Describe(args[1]);", StringComparison.Ordinal),
                "CultureReadings.ReadCancelFlags must keep NativeFlags.Describe.");

            Assert(nativeFlags.Contains("unchecked((ulong)Convert.ToInt64(value,c))", StringComparison.Ordinal) &&
                   nativeFlags.Contains("if(remaining!=0)names.Add(\"0x\"+remaining.ToString(\"X\",CultureInfo.InvariantCulture));", StringComparison.Ordinal) &&
                   nativeFlags.Contains("return string.Join(\"|\",names);", StringComparison.Ordinal),
                "NativeFlags.Describe must preserve unsigned high bits, unknown hex bits, and pipe-joined flag names.");

            // Verify zero sensitive-flag masking of SR14 / SR03 / 10l wonder, EWC, and civic refusal flag names.
            string[] publicRefusalFlags =
            {
                "NoCity", "ArtificialWonderAlreadyClaimed", "ArtificialWonderLockedByEra",
                "NotEnoughWonderCulturalStock", "OtherArtificialWonderInConstruction",
                "OtherArtificialWonderAlreadyClaimed", "AllArtificialWondersAlreadyClaimed",
                "ArtificialWonderNotClaimed", "ArtificialWonderNotClaimedByYou",
                "ArtificialWonderTooLateToUnclaim", "MissingTechnology",
                "EmpireWideConstructionFrozen", "UniqueConstructibleInConstruction",
                "ColonialDistrictConstructionFrozen", "SettlementCaptured", "SettlementBesieged",
                "MustBeActive", "MustBeAvailable", "NotEnoughInfluence",
                "OtherCivicDependant", "CivicForbiddenByOther", "IsNotReversible", "Undefined"
            };
            foreach (string flag in publicRefusalFlags)
            {
                Assert(!FormationButtonChecks.IsSensitiveFlagName(flag),
                    $"Public refusal flag {flag} must never be masked as sensitive.");
            }
        });

        run("SR13-WC-2: SandboxOrderDiagnostics marshals civic failure flags on sync thread and mirrors SR14 validators", () =>
        {
            string root = FindRepoRoot();
            string diagMain = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.cs")));
            string diagSoc = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs")));
            string diagCity = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs")));

            int civicStart = diagSoc.IndexOf("private static void ReadCivicSocProg(", StringComparison.Ordinal);
            int civicEnd = diagSoc.IndexOf("private static void ReadChooseNextTenetSocProg(", civicStart, StringComparison.Ordinal);
            Assert(civicStart >= 0 && civicEnd > civicStart, "Could not locate ReadCivicSocProg body.");
            string civicBody = diagSoc.Substring(civicStart, civicEnd - civicStart);
            Assert(civicBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => { flagMethod.Invoke(dept, args); return args[1]; }, out flagResult)", StringComparison.Ordinal) &&
                   civicBody.Contains("FillCivicCancelFailureFlags", StringComparison.Ordinal) &&
                   civicBody.Contains("FillCivicActivateFailureFlags", StringComparison.Ordinal) &&
                   civicBody.Contains("flagResult);", StringComparison.Ordinal),
                "ReadCivicSocProg must marshal FillCivic*FailureFlags onto the Sandbox sync thread.");

            int osmStart = diagSoc.IndexOf("private static void ReadOsmosisSocProg(", StringComparison.Ordinal);
            int osmEnd = diagSoc.IndexOf("private static void ReadCityModeSocProg(", osmStart, StringComparison.Ordinal);
            Assert(osmStart >= 0 && osmEnd > osmStart, "Could not locate ReadOsmosisSocProg body.");
            string osmBody = diagSoc.Substring(osmStart, osmEnd - osmStart);
            Assert(osmBody.Contains("if (eventIndex >= pool.Capacity) return;", StringComparison.Ordinal) &&
                   osmBody.Contains("info.PoolAllocationIndex != eventIndex || info.ReceivingEmpireIndex != seat", StringComparison.Ordinal) &&
                   osmBody.Contains("OwnsSettlementSocProg(owner, info.SettlementSimulationEntityGUID) == null", StringComparison.Ordinal) &&
                   osmBody.Contains("ValidateOrderPurchaseCulturalOsmosisEvent", StringComparison.Ordinal) &&
                   osmBody.Contains("ValidateOrderDiscardCulturalOsmosisEvent", StringComparison.Ordinal) &&
                   osmBody.Contains("AddMaskSocProg(", StringComparison.Ordinal),
                "ReadOsmosisSocProg must guard pool bounds, owner, and settlement before recording native masks.");

            Assert(diagMain.Contains("case OrderClaimArtificialWonder x:Claim(x.ArtificialWonderName.ToString(),false);break;", StringComparison.Ordinal) &&
                   diagMain.Contains("case OrderUnclaimArtificialWonder x:Claim(x.ArtificialWonderName.ToString(),true);break;", StringComparison.Ordinal) &&
                   diagMain.Contains("case OrderStartEmpireWideConstruction x", StringComparison.Ordinal) &&
                   diagMain.Contains("case OrderParticipateToEmpireWideConstruction x:Construction(x.SettlementGUID,name:x.ConstructibleName.ToString());break;", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Collect must route wonder claim/unclaim and EWC start/participate orders.");

            Assert(diagCity.Contains("internal static EngineFlags ReadWonderFailureFlagsCityEcon(object rawFlags)", StringComparison.Ordinal) &&
                   diagCity.Contains("return NativeFlags.Read(rawFlags);", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy must preserve lossless wonder flag reading.");
        });

        run("SR13-WC-3: CliHost renders multi-bit wonder, EWC, osmosis, and civic refusal flags verbatim with zero foreign leak", () =>
        {
            var view = BuildBaseView(turn: 202, frame: 1200, empireIndex: 0, loadId: "sr13-wc-load");
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0 });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.WondersAndProjects.ClaimAnyWonderFailures = "NotEnoughWonderCulturalStock|OtherArtificialWonderAlreadyClaimed";
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 6001UL, Name = "Capitol", Status = "City", MainTerritoryIndex = 10 });

            var blockedWonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EraIndex = 2,
                Status = "Unclaimed",
                ClaimCheckKnown = true,
                CanClaimNow = false,
                ClaimFailureFlags = "NotEnoughWonderCulturalStock|OtherArtificialWonderAlreadyClaimed"
            };
            string claimCard = EnginePanelInspector.WonderClaimCard(view, blockedWonder);
            string claimDiag = EnginePanelInspector.FormatWonderClaimDiagnosticsTag(view, blockedWonder);
            Assert(claimCard.Contains("ClaimFlags=NotEnoughWonderCulturalStock|OtherArtificialWonderAlreadyClaimed", StringComparison.Ordinal) &&
                   claimDiag.Contains("ClaimAny=LOCKED(`NotEnoughWonderCulturalStock|OtherArtificialWonderAlreadyClaimed`)", StringComparison.Ordinal),
                $"Blocked wonder claim must display multi-bit pipe-joined refusal flags:\ncard={claimCard}\ndiag={claimDiag}");

            var ownClaimed = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_NotreDame",
                LocalizedName = "Notre Dame",
                EraIndex = 2,
                Status = "InConstruction",
                IsInConstruction = true,
                IsClaimedByViewer = true,
                ClaimerEmpireIndex = 0,
                ClaimedByEmpireIndex = 0,
                CurrentEmpireIndex = 0,
                PlacementCheckKnown = true,
                CanUnclaimNow = false,
                UnclaimFailureFlags = "ArtificialWonderTooLateToUnclaim|MissingTechnology",
                IsFrozen = true,
                EwcFailureFlags = "EmpireWideConstructionFrozen|SettlementBesieged"
            };
            string ownDiag = EnginePanelInspector.FormatWonderClaimDiagnosticsTag(view, ownClaimed);
            string ownProg = EnginePanelInspector.FormatWonderProgressTag(view, ownClaimed);
            Assert(ownDiag.Contains("Unclaim=LOCKED(`ArtificialWonderTooLateToUnclaim|MissingTechnology`)", StringComparison.Ordinal) &&
                   ownProg.Contains("**FROZEN**", StringComparison.Ordinal) &&
                   ownProg.Contains("EwcFlags=`EmpireWideConstructionFrozen|SettlementBesieged`", StringComparison.Ordinal),
                $"Own wonder refusal tags missing expected flags:\ndiag={ownDiag}\nprog={ownProg}");

            var foreignWonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_Forbidden",
                Status = "InConstruction",
                IsInConstruction = true,
                IsClaimedByViewer = false,
                ClaimerEmpireIndex = 1,
                ClaimedByEmpireIndex = 1,
                CurrentEmpireIndex = 1,
                UnclaimFailureFlags = "ArtificialWonderNotClaimedByYou",
                EwcFailureFlags = "SecretForeignFlag"
            };
            Assert(EnginePanelInspector.FormatWonderProgressTag(view, foreignWonder).Length == 0 &&
                   !EnginePanelInspector.FormatWonderClaimDiagnosticsTag(view, foreignWonder).Contains("ArtificialWonderNotClaimedByYou", StringComparison.Ordinal),
                "Foreign wonder must never render viewer-only unclaim or private EWC refusal flags.");

            var ownEwc = new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_NotreDame",
                EmpireIndex = 0, IsAllocated = true, VisibleSiteOnly = false, Status = "Freezed",
                Cost = 900f, CostExact = 900m, Invested = 300f, InvestedExact = 300m,
                IsFrozen = true, FailureFlags = "EmpireWideConstructionFrozen|SettlementCaptured"
            };
            string ewcTag = EnginePanelInspector.FormatEwcProgressTag(view, ownEwc);
            Assert(ewcTag.Contains("FailureFlags=`EmpireWideConstructionFrozen|SettlementCaptured`", StringComparison.Ordinal),
                $"Own EWC progress tag must render multi-bit FailureFlags verbatim:\n{ewcTag}");
            var foreignEwc = new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_Foreign",
                EmpireIndex = 1, IsAllocated = true, VisibleSiteOnly = true, FailureFlags = "SecretForeignFlag"
            };
            Assert(EnginePanelInspector.FormatEwcProgressTag(view, foreignEwc).Length == 0,
                "Foreign EWC progress tag must remain empty.");

            // CulturalOsmosis CivicsShakedown (AcceptFailureFlags=Undefined kept per SR-07/SR-09 pin) & grievance type.
            string tok = PlayerEventIdentity.Offer(0, 202, 0, 1, 6001UL, "CivicsShakedown", "Civics_Economy03", "Civics_Economy03_Choice01", "sr13-wc-load");
            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                IsChoice = true, PlayerEventId = tok, Receiver = 0, InfluencerEmpireIndex = 1,
                SettlementGuid = 6001UL, TerritoryIndex = 10, OsmosisType = "CivicsShakedown",
                ItemName = "Civics_Economy03", CivicChoiceName = "Civics_Economy03_Choice01",
                PurchaseOrderValid = true, DiscardOrderValid = false,
                AcceptMoneyCost = 120f, AcceptMoneyCostExact = 120m,
                DiscardInfluenceCost = 50f, DiscardInfluenceCostExact = 50m,
                AcceptFailureFlags = "Undefined", DiscardFailureFlags = "NotEnoughInfluence",
                DiscardTriggeringGrievanceType = "DiscardedCivicsShakedown"
            });
            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(culturesPanel.Contains("available (native flag Undefined)", StringComparison.Ordinal) &&
                   culturesPanel.Contains("blocked (NotEnoughInfluence)", StringComparison.Ordinal) &&
                   culturesPanel.Contains("grievance=DiscardedCivicsShakedown", StringComparison.Ordinal),
                $"Cultures panel osmosis refusal rendering mismatch:\n{culturesPanel}");

            // Civics panel refusal flags: CivicForbiddenByOther, MustBeAvailable, and irreversible IsNotReversible.
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civic_Locked", LocalizedName = "Locked Civic",
                Status = "Unknown", CanEnactNow = false, ActivateFailureFlags = "CivicForbiddenByOther"
            });
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civic_Pending", LocalizedName = "Pending Civic",
                Status = "Unknown", CanEnactNow = false, ActivateFailureFlags = "MustBeAvailable"
            });
            view.CultureAndCivics.Civics.Add(new CivicStateDto
            {
                DefinitionName = "Civic_Irrev", LocalizedName = "Irrev Civic",
                Status = "Enacted", ActiveChoiceName = "Civic_Irrev_Choice0", LocalizedActiveChoiceName = "Choice 0",
                IsReversible = false, CanEnactNow = false, ActivateFailureFlags = "None", CancelFailureFlags = "IsNotReversible"
            });
            string civicsPanel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(civicsPanel.Contains("Status=Locked/Forbidden", StringComparison.Ordinal) &&
                   civicsPanel.Contains("[CivicForbiddenByOther]", StringComparison.Ordinal) &&
                   civicsPanel.Contains("Status=NotYetTriggered", StringComparison.Ordinal) &&
                   civicsPanel.Contains("[MustBeAvailable]", StringComparison.Ordinal) &&
                   civicsPanel.Contains("CancelFailureFlags=`IsNotReversible`", StringComparison.Ordinal),
                $"Civics panel refusal rendering mismatch:\n{civicsPanel}");
        });

        run("SR13-WC-4: File caps, exact EOLs, zero BOM, lexical balance, C# 7.3 Bridge safety, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf, bool CheckCs73)[]
            {
                ("src/HumankindLLMBridge/SandboxWondersL1Access.cs", 520, true, true),
                ("src/HumankindLLMBridge/SandboxWondersL1Access.Wonders.cs", 520, true, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs", 600, true, true),
                ("src/HumankindLLMBridge/NativeFlags.cs", 120, true, true),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, false, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false, false),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 910, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR13WondersCultureTests.cs", 1000, true, false)
            };

            foreach (var (rel, maxLines, requireLf, checkCs73) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                if (requireLf)
                    Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                else
                    Assert(lf == 0 && crlf > 0, $"{rel} must preserve pure CRLF (crlf={crlf}, lf={lf}).");

                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} exceeds line cap {maxLines} (actual {lines}).");
                AssertBalancedDelimiters(rel, text);

                if (checkCs73)
                {
                    string code = StripCommentsAndStrings(text);
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(") &&
                           !Regex.IsMatch(code, @"\bnamespace\s+[A-Za-z0-9_.]+\s*;"),
                        $"{rel} contains C# 8+ syntax incompatible with Bridge C# 7.3.");
                }
            }

            string self = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tests/SR13WondersCultureTests.cs"));
            string selfCode = StripCommentsAndStrings(self);
            string[] bannedTokens = { "must" + "Purge", "?" + "? 0", "GetValueOrDefault" + "()", "catch " + "{}" };
            foreach (string tok in bannedTokens)
                Assert(!selfCode.Contains(tok, StringComparison.Ordinal), $"SR13WondersCultureTests.cs contains banned token {tok}.");
            Assert(!Regex.IsMatch(selfCode, @"=\s*-1\b"), "SR13WondersCultureTests.cs must avoid raw negative-one assignment literals.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int empireIndex, string loadId)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = empireIndex,
                NumberOfMajorEmpires = 4,
                LoadId = loadId,
                WorldWidth = 40,
                WorldHeight = 20
            },
            WondersAndProjects = new WondersAndProjectsState(),
            CultureAndCivics = new CultureAndCivicsState(),
            Map = new MapVisionState()
        };
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from test directory.");
    }

    private static string StripComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        bool inStr = false, inVerbatim = false, inChar = false;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < n) { sb.Append(next); i += 2; continue; }
                if (c == '\'') inChar = false;
                i++; continue;
            }
            if (inStr)
            {
                sb.Append(c);
                if (inVerbatim)
                {
                    if (c == '"' && next == '"') { sb.Append(next); i += 2; continue; }
                    if (c == '"') { inStr = false; inVerbatim = false; }
                    i++; continue;
                }
                if (c == '\\' && i + 1 < n) { sb.Append(next); i += 2; continue; }
                if (c == '"') inStr = false;
                i++; continue;
            }
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '@' && next == '"') { sb.Append("@\""); inStr = true; inVerbatim = true; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') { sb.Append("$@\""); inStr = true; inVerbatim = true; i += 3; continue; }
            if (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"') { sb.Append("@$\""); inStr = true; inVerbatim = true; i += 3; continue; }
            if (c == '"') { sb.Append(c); inStr = true; inVerbatim = false; i++; continue; }
            if (c == '\'') { sb.Append(c); inChar = true; i++; continue; }
            sb.Append(c); i++;
        }
        return sb.ToString();
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if ((c == '@' && next == '"') || (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') || (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"'))
            {
                i += c == '@' && next == '"' ? 2 : 3;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                sb.Append(" \"\" "); continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } sb.Append(" \"\" "); continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } sb.Append("' '"); continue; }
            sb.Append(c); i++;
        }
        return sb.ToString();
    }

    private static void AssertBalancedDelimiters(string rel, string source)
    {
        int br = 0, pa = 0, bk = 0;
        var interp = new Stack<(int Depth, bool Verbatim)>();
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"' || c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"')
            { i = SkipInterpString(source, i + 3, true, interp); continue; }
            if (c == '$' && next == '"')
            { i = SkipInterpString(source, i + 2, false, interp); continue; }
            if (c == '@' && next == '"')
            {
                i += 2;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } continue; }
            if (c == '{') { br++; if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth + 1, top.Verbatim)); } }
            else if (c == '}')
            {
                if (interp.Count > 0 && interp.Peek().Depth == 0) { var top = interp.Pop(); i = SkipInterpString(source, i + 1, top.Verbatim, interp); continue; }
                br--;
                if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth - 1, top.Verbatim)); }
            }
            else if (c == '(') pa++;
            else if (c == ')') pa--;
            else if (c == '[') bk++;
            else if (c == ']') bk--;
            i++;
        }
        Assert(br == 0 && pa == 0 && bk == 0 && interp.Count == 0,
            $"{rel} has unbalanced delimiters: br={br}, pa={pa}, bk={bk}, interp={interp.Count}.");
    }

    private static int SkipInterpString(string source, int i, bool verbatim, Stack<(int Depth, bool Verbatim)> interp)
    {
        int n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (!verbatim && c == '\\') { i += 2; continue; }
            if (verbatim && c == '"' && next == '"') { i += 2; continue; }
            if (c == '"') return i + 1;
            if (c == '{') { if (next == '{') { i += 2; continue; } interp.Push((0, verbatim)); return i + 1; }
            if (c == '}' && next == '}') { i += 2; continue; }
            i++;
        }
        return i;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR13-WC assertion failed: " + message);
    }
}
