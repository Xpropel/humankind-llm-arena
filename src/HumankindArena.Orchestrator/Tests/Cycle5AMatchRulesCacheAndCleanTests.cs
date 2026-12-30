using System.Net;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle5AMatchRulesCacheAndCleanTests(Action<string, Action> Run)
    {
        Run("Cycle5A: MatchRulesExtractor keys cache by LoadKey (SnapshotSyncHook.CacheKey) and refreshes dynamic fields on every GetSnapshot()", () =>
        {
            string extMain = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.cs"));
            string extMainCode = StripCSharpComments(extMain);
            string extFormulas = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.Formulas.cs"));
            string extFormulasCode = StripCSharpComments(extFormulas);

            Assert(extMainCode.Contains("_cachedLoadKey") &&
                   extMainCode.Contains("SnapshotSyncHook.CacheKey") &&
                   extMainCode.Contains("_cachedGameId") &&
                   extMainCode.Contains("_cachedDbRevision"),
                "MatchRulesExtractor must key its cache by (GameId, SnapshotSyncHook.CacheKey, DatabaseRevision, Language).");

            Assert(extMainCode.Contains("RefreshDynamicFieldsOnMainThread") &&
                   extMainCode.Contains("CloneWithDynamicFields") &&
                   extMainCode.Contains("ReadLiveGlobalEraIndex") &&
                   extMainCode.Contains("ReadLivePollutionDynamic") &&
                   extMainCode.Contains("ReadLiveActiveMinorEraRule") &&
                   extMainCode.Contains("ExtractedTurn = turn") &&
                   extMainCode.Contains("GlobalEraIndex = globalEra") &&
                   extMainCode.Contains("WorldSizeFactorExact = worldSizeFactor") &&
                   extMainCode.Contains("EffectiveEndGamePollutionThresholdExact = effEndGamePol") &&
                   extMainCode.Contains("ActiveMinorEraRule = activeMinorEra"),
                "MatchRulesExtractor cache hits must return a fresh shallow snapshot with live ExtractedTurn, GlobalEraIndex, Pollution scaling, and ActiveMinorEraRule.");

            foreach (string forbidden in new[] { "LocalEmpire", "EffectMapper", "DefinitionInspector" })
            {
                Assert(!extMainCode.Contains(forbidden, StringComparison.Ordinal) &&
                       !extFormulasCode.Contains(forbidden, StringComparison.Ordinal),
                    $"MatchRulesExtractor must never reference forbidden token '{forbidden}'.");
            }

            string contracts = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Contracts", "MatchRulesModels.cs"));
            Assert(!contracts.Contains("= -1") && !contracts.Contains("= true") && !contracts.Contains("= false"),
                "MatchRulesModels.cs must remain free of synthetic scalar defaults.");

            foreach (string relPath in new[]
                     {
                         Path.Combine("src", "HumankindArena.Contracts", "MatchRulesModels.cs"),
                         Path.Combine("src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.cs"),
                         Path.Combine("src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.Formulas.cs"),
                         Path.Combine("src", "HumankindArena.Orchestrator", "BridgeApiClient.cs"),
                         Path.Combine("src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.cs"),
                         Path.Combine("src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs"),
                         Path.Combine("src", "HumankindArena.Orchestrator", "Tests", "Cycle5AMatchRulesCacheAndCleanTests.cs")
                     })
            {
                int lines = File.ReadAllLines(Path.Combine(TestProjectRoot, relPath)).Length;
                Assert(lines <= 900, $"Cycle 5A owned file {relPath} exceeded 900-line limit ({lines} lines).");
            }
        });

        Run("Cycle5A: HumanizeUnresolvedLocKey strips internal prefixes/suffixes, maps DiplomaticMoral -> War Support, and ResolveDescriptorLines deduplicates", () =>
        {
            string extFormulas = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.Formulas.cs"));
            string extFormulasCode = StripCSharpComments(extFormulas);

            foreach (string token in new[]
                     {
                         "DiplomaticMoral_OvertimeInfluenceType_",
                         "Effect_UnitPrototype_",
                         "Effect_Unit_",
                         "UnitPrototype_",
                         "Effect_",
                         "\"Description\"",
                         "\"Title\"",
                         "DiplomaticMoralWordRegex",
                         "\"War Support\"",
                         "ResolveDescriptorLines",
                         "HashSet<string>(StringComparer.OrdinalIgnoreCase)",
                         "seen.Add(",
                         "TryDecompileSinglePropertyEffect"
                     })
            {
                Assert(extFormulas.Contains(token, StringComparison.Ordinal),
                    $"MatchRulesExtractor.Formulas.cs is missing required cleanup/dedup token '{token}'.");
            }

            // Native Diplomacy/War Support constants + IL-verified per-level badge stacking rendering in CurrentRulesPanel.
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-5a-panel";
            var rules = BuildSampleMatchRules("game-5a-panel");
            rules.DiplomacyAndWarScore!.DefaultWarSupport = 50;
            rules.DiplomacyAndWarScore.MinWarSupport = 0;
            rules.DiplomacyAndWarScore.MaxWarSupport = 100;
            rules.DiplomacyAndWarScore.BaseFormalWarSupportThreshold = 80f;
            rules.DiplomacyAndWarScore.BaseSurpriseWarSupportThreshold = 0f;
            rules.DiplomacyAndWarScore.BaseLowWarSupportNotificationThreshold = 25f;
            rules.DiplomacyAndWarScore.BaseAllOutWarStabilityPenaltyMultiplier = 1f;
            rules.DiplomacyAndWarScore.BaseWarScoreGlobalMultiplier = 1f;
            rules.DiplomacyAndWarScore.BaseWhitePeaceWarScoreSaved = 0.33f;
            rules.DiplomacyAndWarScore.BaseWhitePeaceWarScoreSavedWarmonger = 0.6f;
            rules.DiplomacyAndWarScore.BaseWhitePeaceWarScoreSavedExpansionist = null;

            string diplo = CurrentRulesPanel.Format(view, rules, null, "diplomacy_war");
            Assert(diplo.Contains("WarSupport: default=50, range=[0..100]") &&
                   diplo.Contains("FormalWar=80, SurpriseWar=0, LowNotify=25") &&
                   diplo.Contains("BaseAllOutWarStabilityPenaltyMult: 1") &&
                   diplo.Contains("BaseWhitePeaceWarScoreSaved: default=0.33, Warmonger=0.6, Expansionist=unknown") &&
                   diplo.Contains("Diplomatic Badges (per-level stacking: L1..LN apply cumulatively)"),
                "diplomacy_war panel did not render native War Support/AllOutWar/WhitePeace constants, zero-vs-unknown distinction, or per-level badge stacking header.");
        });

        Run("Audit18.08 Rules reject wrong turns, loads and seats, including a turn change in flight",()=>{
            int returned=501;string receipt="load-X";bool raced=false;
            BridgeApiClient? client=null;
            bool pinned=false;
            var stub=new StubHttpHandler(req=>{
                pinned=req.Headers.TryGetValues("X-Arena-Turn",out var h) && h.Single()=="500" &&
                    req.Headers.GetValues("X-Arena-Session").Single()=="load-X";
                if (raced) client!.BindPlayerTurn(501);
                if(req.RequestUri!.AbsolutePath.EndsWith("/live-rules"))
                    return JsonResponse(new EmpireLiveRulesDto{GameId="scope",LoadId=receipt,Turn=returned,EmpireIndex=1,SandboxFrame=21});
                return JsonResponse(new MatchRulesSnapshotDto{GameId="scope",LoadId=receipt,ExtractedTurn=returned,SandboxFrame=21});
            });
            using var http=new HttpClient(stub){BaseAddress=new Uri("http://127.0.0.1")};
            using var bound=new BridgeApiClient(http);client=bound;
            bound.BindLiveMatch(new(){IsInGame=true,PluginVersion="0.6.17",GameId="scope",LoadId="load-X"});
            bound.BindPlayerTurn(500);
            MatchRulesSnapshotDto? Read()=>bound.GetCachedMatchRulesAsync("scope",default).GetAwaiter().GetResult();
            EmpireLiveRulesDto? Seat(int i)=>bound.GetEmpireLiveRulesAsync(i,default).GetAwaiter().GetResult();
            Assert(Read()==null && pinned && Seat(1)==null,"Another turn accepted.");
            returned=500;receipt="load-Y";
            Assert(Read()==null && Seat(1)==null,"Another load accepted.");
            receipt="load-X";
            Assert(Read()?.ExtractedTurn==500 && Seat(1)!=null && Seat(2)==null,"Seat boundary lost.");
            raced=true;Assert(Read()==null,"Rule query survived an in-flight turn advance.");
        });

        Run("Cycle5A: refresh dynamic rules within a turn and reject stale loads", () =>
        {
            const string sharedGameId = "game-shared-5a";
            int currentTurn = 201;
            int currentEra = 4;
            string currentLoadId = "load-t201";
            int matchRulesHits = 0;

            var stub = new StubHttpHandler(req =>
            {
                string path = req.RequestUri?.AbsolutePath ?? "";
                if (path == "/api/v1/match-rules")
                {
                    matchRulesHits++;
                    var dto = BuildSampleMatchRules(sharedGameId);
                    dto.ExtractedTurn = currentTurn;
                    dto.LoadId = currentLoadId;
                    dto.TimelineAndEras!.GlobalEraIndex = currentEra;
                    return JsonResponse(dto);
                }
                if (path == "/api/v1/game/overview")
                {
                    return JsonResponse(new GameOverviewDto
                    {
                        IsInGame = true,
                        PluginVersion = "0.6.17",
                        GameId = sharedGameId,
                        LoadId = currentLoadId,
                        Turn = currentTurn
                    });
                }
                if (path == "/api/v1/session/load-save")
                {
                    return JsonResponse(new SessionActionResponseDto { Accepted = true, Message = "ok" });
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            // Bound client gets a separate reading even when the turn is unchanged.
            using (var httpBound = new HttpClient(stub) { BaseAddress = new Uri("http://127.0.0.1:18765") })
            using (var bound = new BridgeApiClient(httpBound))
            {
                bound.BindLiveMatch(new GameOverviewDto
                {
                    IsInGame = true, PluginVersion = "0.6.17", GameId = sharedGameId, LoadId = currentLoadId, Turn = 201
                });
                bound.BindPlayerTurn(201);

                var r1 = bound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                currentEra=7;
                var r2 = bound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                Assert(r1 != null && r2 != null && r1.TimelineAndEras?.GlobalEraIndex == 4 && r1.ExtractedTurn == 201 && r2.TimelineAndEras?.GlobalEraIndex==7 && matchRulesHits == 2,
                    $"Bound client should refresh within T201 (hits={matchRulesHits}, era={r1?.TimelineAndEras?.GlobalEraIndex}).");

                currentTurn = 202;
                currentEra = 5;
                bound.BindPlayerTurn(202);
                var r3 = bound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                var r4 = bound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                Assert(r3 != null && r4 != null && r3.TimelineAndEras?.GlobalEraIndex == 5 && r3.ExtractedTurn == 202 && matchRulesHits == 4,
                    $"Bound client must invalidate cache on BindPlayerTurn(202) and refresh within T202 (hits={matchRulesHits}, era={r3?.TimelineAndEras?.GlobalEraIndex}).");
            }

            // 2. Unbound client simulating T201 -> T356 save reload sharing the same GameId.
            matchRulesHits = 0;
            currentTurn = 201;
            currentEra = 4;
            currentLoadId = "load-t201";
            using (var httpUnbound = new HttpClient(stub) { BaseAddress = new Uri("http://127.0.0.1:18765") })
            using (var unbound = new BridgeApiClient(httpUnbound))
            {
                _ = unbound.GetOverviewAsync(false, default).GetAwaiter().GetResult();
                var t201a = unbound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                var t201b = unbound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                Assert(t201a?.TimelineAndEras?.GlobalEraIndex == 4 && t201b?.ExtractedTurn == 201 && matchRulesHits == 2,
                    $"Unbound client should refresh reads while load & turn are unchanged (hits={matchRulesHits}).");

                // Reload T356 save (same GameId, new LoadId, turn 356, GlobalEraIndex 6) via overview observation.
                currentTurn = 356;
                currentEra = 6;
                currentLoadId = "load-t356";
                _ = unbound.GetOverviewAsync(true, default).GetAwaiter().GetResult();
                var t356 = unbound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                Assert(t356?.TimelineAndEras?.GlobalEraIndex == 6 && t356.ExtractedTurn == 356 && matchRulesHits == 3,
                    $"Unbound client must invalidate cache when observed LoadId/Turn changes for same GameId (hits={matchRulesHits}, era={t356?.TimelineAndEras?.GlobalEraIndex}).");

                // LoadSaveAsync also invalidates cache proactively.
                currentTurn = 357;
                currentEra = 6;
                _ = unbound.LoadSaveAsync(new SessionLoadSaveRequest { Title = "T357" }, default).GetAwaiter().GetResult();
                var t357 = unbound.GetCachedMatchRulesAsync(sharedGameId, default).GetAwaiter().GetResult();
                Assert(t357?.ExtractedTurn == 357 && matchRulesHits == 4,
                    $"LoadSaveAsync must invalidate cached match rules (hits={matchRulesHits}, turn={t357?.ExtractedTurn}).");
            }
        });
    }
}
