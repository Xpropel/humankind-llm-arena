// Host-only. Optional local observation reads player frames without saving response bodies.
// Count typed field references, never equate them with player-visible coverage.
using Mono.Cecil;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

if(args is [string sourceRoot, "--isolation"])
    return PluginBoundary.Verify(Path.GetFullPath(sourceRoot));
if(args is [string nativeRoot, "--native", string managed, string destination])
    return NativeRoutes.Run(Path.GetFullPath(nativeRoot),Path.GetFullPath(managed),Path.GetFullPath(destination));
if(args.Length>=2 && args[1]=="--verify-release")
    return ReleaseIntegrity.VerifyCli(args);
if(args.Length>=2 && args[1]=="--generate-release-manifest")
    return ReleaseIntegrity.GenerateCli(args);
if(args.Length>=2 && args[1]=="--fallback-audit")
    return FallbackAudit.RunCli(args);
if(args.Length>=2 && args[1]=="--build-411-matrix")
    return Native411MatrixBuilder.RunCli(args);
if(args.Length>=2 && args[1]=="--audit-buyout")
    return BuyoutReceiptAudit.RunCli(args);
if(args.Length>=2 && args[1]=="--audit-deployment")
    return DeploymentReceiptAudit.RunCli(args);
if(args.Length>=2 && args[1]=="--audit-battle-pin")
    return BattlePinReceiptAudit.RunCli(args);
if(args.Length>=2 && args[1]=="--audit-settlement")
    return SettlementReceiptAudit.RunCli(args);
if(args.Length>=2 && args[1]=="--run-surrender")
    return SettlementReceiptAudit.RunSurrenderCli(args);
if(args.Length>=2 && args[1]=="--audit-archive")
    return ResearchArchiveAudit.RunCli(args);
if(TryDispatchPortCli(args, out int portCliRc))
    return portCliRc;
if(args is [string portRoot, "--port-selftest"])
{
    string fullPortRoot = Path.GetFullPath(portRoot);
    (string Name, Func<string, int> Run)[] ports =
    {
        ("CoverageGatePort", CoverageGatePort.RunSelfTest),
        ("ExposureLimitsPort", ExposureLimitsPort.RunSelfTest),
        ("ReviewFieldsPort", ReviewFieldsPort.RunSelfTest),
        ("ReviewNativeRoutesPort", ReviewNativeRoutesPort.RunSelfTest),
        ("CampaignPathPort", CampaignPathPort.RunSelfTest),
        ("WarHistoryPort", WarHistoryPort.RunSelfTest),
        ("OrderCheckPort", OrderCheckPort.RunSelfTest),
        ("VerifyPlayerCampaignPort", VerifyPlayerCampaignPort.RunSelfTest),
        ("VerifyPreviewTargetPort", VerifyPreviewTargetPort.RunSelfTest),
        ("VerifyRecordingPort", VerifyRecordingPort.RunSelfTest),
        ("VerifyTelegramContactPort", VerifyTelegramContactPort.RunSelfTest),
        ("ReleaseIntegrityPortTests", ReleaseIntegrityPortTests.RunSelfTest)
    };
    int portFailed = 0;
    foreach (var (name, run) in ports)
    {
        int rc = run(fullPortRoot);
        Console.WriteLine($"[{(rc == 0 ? "PASS" : "FAIL")}] {name} (exit={rc})");
        if (rc != 0) portFailed++;
    }
    Console.WriteLine($"PORT SELF-TEST SUMMARY: {ports.Length - portFailed} passed, {portFailed} failed");
    int cppRc = CppFallbackScanner.RunSelfTest(fullPortRoot);
    Console.WriteLine($"[{(cppRc == 0 ? "PASS" : "FAIL")}] CppFallbackScanner (exit={cppRc})");
    int totalFailed = portFailed + (cppRc == 0 ? 0 : 1);
    Console.WriteLine($"ALL SELF-TESTS SUMMARY: {ports.Length + 1 - totalFailed} passed, {totalFailed} failed");
    (string Name, Func<string, int> Run)[] sr33Ports =
    {
        ("HistoricalRegression36", HistoricalRegression36.RunSelfTest),
        ("CounterfactualFow6", CounterfactualFow6.RunSelfTest),
        ("FiveColumnEvidenceExporter", FiveColumnEvidenceExporter.RunSelfTest)
    };
    int sr33Failed = 0;
    foreach (var (name, run) in sr33Ports)
    {
        int rc = run(fullPortRoot);
        Console.WriteLine($"[{(rc == 0 ? "PASS" : "FAIL")}] {name} (exit={rc})");
        if (rc != 0) sr33Failed++;
    }
    Console.WriteLine($"SR33 PDA SELF-TEST SUMMARY: {sr33Ports.Length - sr33Failed} passed, {sr33Failed} failed");
    totalFailed += sr33Failed;
    return totalFailed == 0 ? 0 : 1;
}
bool live = args.Length == 5 && args[2] == "--live";
bool historical=args.Length==4 && args[2]=="--historical-openings";
bool scenarios=args.Length==4 && args[2]=="--scenarios";
bool openings = historical || scenarios || args.Length == 4 && args[2] == "--openings";
bool phases = args.Length==4 && args[2]=="--battle-phases";
bool playerTrial=args.Length==4 && args[2]=="--player-trial";
bool playerCampaign=args.Length==4 && args[2]=="--player-campaign";
bool journey = phases || playerTrial || playerCampaign || args.Length == 4 && args[2] == "--journey";
if (!live && !openings && !journey && args.Length is < 2 or > 3 ||
    args.Length==3 && args[2]=="--player-campaign")
{
    Console.Error.WriteLine("PlayerDataAudit <projectRoot> <csvPath> [runDirectory | --live samples timeoutSeconds | --openings bank | --historical-openings bank | --scenarios bank | --journey nativeRun | --battle-phases nativeRun | --player-trial run | --player-campaign run]");
    return 2;
}
string basePath = Path.GetFullPath(args[0]);
string Binaries(string assembly, string target) => Path.Combine(basePath, "src", assembly, "bin", "Release", target);
var host = Binaries("HumankindArena.Orchestrator", "net8.0");
var bridge = Binaries("HumankindLLMBridge", "net472");
if (!File.Exists(Path.Combine(bridge, "HumankindLLMBridge.dll")))
    bridge = Directory.EnumerateDirectories(basePath, "deploy_stage_v*")
        .OrderByDescending(p => Version.TryParse(Path.GetFileName(p).Substring("deploy_stage_v".Length), out var version) ? version : null)
        .First(p => File.Exists(Path.Combine(p, "HumankindLLMBridge.dll")));
if (!File.ReadAllBytes(Path.Combine(host, "HumankindArena.Contracts.dll")).AsSpan()
    .SequenceEqual(File.ReadAllBytes(Path.Combine(bridge, "HumankindArena.Contracts.dll"))))
    throw new InvalidDataException("Host and bridge require identical Contracts builds.");

if (args.Length==2 && args[1]=="--build-id")
{
    Console.WriteLine(JsonSerializer.Serialize(BuildStamp.Current(basePath,host,bridge)));
    return 0;
}
using var dto = ModuleDefinition.ReadModule(Path.Combine(host, "HumankindArena.Contracts.dll"));
var models = dto.Types.Where(t => t.IsClass && t.IsPublic && t.Namespace == "HumankindArena.Contracts")
    .ToDictionary(t => t.FullName);
var byType = new Dictionary<string, Dictionary<string, FieldTrace>>();
var matrix = new List<FieldTrace>();
void Visit(TypeDefinition type, string domain)
{
    if (byType.ContainsKey(type.FullName)) return;
    var fields = byType[type.FullName] = new();
    foreach (var property in type.Properties.Where(p => p.GetMethod is {IsPublic:true, IsStatic:false}))
    {
        TypeReference item = property.PropertyType;
        bool repeated = item is ArrayType || item is GenericInstanceType { ElementType.Name: "List`1" };
        if (item is ArrayType a) item = a.ElementType;
        else if (item is GenericInstanceType generic && repeated) item = generic.GenericArguments[0];
        string group = domain == "" ? property.Name : domain;
        string typeLabel = property.PropertyType is GenericInstanceType nullable &&
            nullable.ElementType.FullName=="System.Nullable`1" ? nullable.GenericArguments[0].Name+"?" : property.PropertyType.Name;
        models.TryGetValue(item.FullName, out var child);
        var field = new FieldTrace(group, type.Name, property.Name, typeLabel,
            child?.FullName, repeated, repeated || item.Name.StartsWith("Dictionary", StringComparison.Ordinal));
        fields[property.Name] = field;
        matrix.Add(field);
        if (child != null) Visit(child, group);
    }
}
const string root = "HumankindArena.Contracts.EmpireCompleteHumanView";
Visit(models[root], "");
void Scan(ModuleDefinition source, string layer)
{
    foreach (var type in source.GetTypes())
    {
        string label = type.FullName.Split('/')[0].Split('.').Last();
        if (label.Contains("Test", StringComparison.Ordinal) || label is "PlayerViewReplay" or "PlayerChangesReplay" or "LivePlayerAudit" or "Program" ||
            label.StartsWith("Cli", StringComparison.Ordinal)) continue;
        foreach (var method in type.Methods.Where(m => m.HasBody))
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is not MethodReference called ||
                !byType.TryGetValue(called.DeclaringType.FullName, out var props) ||
                called.Name.Length <= 4 || !props.TryGetValue(called.Name.Substring(4), out var trace)) continue;
            bool set = called.Name.StartsWith("set_", StringComparison.Ordinal);
            if (!set && !called.Name.StartsWith("get_", StringComparison.Ordinal)) continue;
            if (layer == "contracts" && label == trace.Model && method.IsConstructor) continue;
            string via = label + "." + method.Name.Split('>').First().TrimStart('<');
            // An adjacent literal is a lead, not proof of a constant. A conditional or
            // null-coalescing fallback can end with the same two IL instructions.
            if (set && layer is "bridge" or "contracts" && instruction.Previous is { } prev &&
                (prev.OpCode.Name.StartsWith("ldc.", StringComparison.Ordinal) ||
                 prev.OpCode.Name is "ldstr" or "ldnull"))
                trace.Literals.Add(via + " " + prev.OpCode.Name);
            if (layer == "bridge")
            {
                if (set) trace.Sets.Add(via);
                else trace.EngineReads.Add(via);
            }
            else if (set) trace.OtherSets.Add(via);
            else if (label is "LiveEffectPanel" or "LiveBattleCellPanel" or "LiveFormationPanel" or "LiveStrikePanel" or "LiveUnitPanel" || layer == "cli" && (label is "TurnPromptAssembler" or "EnginePanelInspector" or "LiveMapDatabase"
                || label.EndsWith("RenderFacts", StringComparison.Ordinal) || label.Contains("Panel", StringComparison.Ordinal)
                || label is "LiveSocietyReadout" or "DiplomaticMailbox" or "BuyoutLedger" or "ResearchQueueTiming" or "ConstructionQueueTiming"))
                trace.Render.Add(via);
            else trace.OtherReads.Add(via);
        }
    }
}
Scan(dto, "contracts");
foreach (var name in new[]{"HumankindLLMBridge","HumankindArena.CliHost","HumankindArena.Orchestrator"})
{
    using var module = ModuleDefinition.ReadModule(Path.Combine(name=="HumankindLLMBridge"?bridge:host,name+".dll"));
    Scan(module, name=="HumankindLLMBridge"?"bridge":name.EndsWith("CliHost")?"cli":"host");
}

int frames=0;
var identity = new HashSet<(string Load, int Turn, int Frame, int Seat)>();
var changes = new TemporalChecks();
void Observe(JsonElement node, string type, string? key)
{
    if (node.ValueKind != JsonValueKind.Object) return;
    var known = byType[type];
    foreach (var json in node.EnumerateObject())
    {
        if (!known.TryGetValue(json.Name, out var trace)) continue;
        trace.Seen=frames;
        JsonElement value=json.Value;
        // Counts are per player frame. Collections can contain several different kinds of
        // reading at once. Do not discard false, zero, -1 or an empty list as missing.
        if (value.ValueKind == JsonValueKind.Null) trace.NullSeen=frames;
        if (value.ValueKind == JsonValueKind.False) trace.FalseSeen=frames;
        if (value.ValueKind == JsonValueKind.True) trace.TrueSeen=frames;
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength()==0) trace.EmptyListSeen=frames;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double observed))
        {
            if (observed == 0) trace.ZeroSeen=frames;
            if (observed == -1) trace.MinusOneSeen=frames;
            if (double.IsFinite(observed) && observed!=Math.Truncate(observed)) trace.FractionSeen=frames;
        }
        if (trace.Populated!=frames && value.ValueKind switch
            {
                JsonValueKind.Number => value.TryGetDouble(out var n) && n != 0 && n != -1,
                JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
                JsonValueKind.Array => value.GetArrayLength()!=0,
                JsonValueKind.Object => value.EnumerateObject().Any(),
                JsonValueKind.True => true,
                _ => false
            }) trace.Populated=frames;
        if (value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            trace.Observed = frames;
        if (trace.Child == null && !trace.Collection &&
            value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String)
        {
            trace.ReadScalar(value);
            if (key!=null) changes.Observe(trace, key, value);
        }
        if (trace.Child==null) continue;
        if (trace.Repeated && value.ValueKind==JsonValueKind.Array)
        {
            var keys=playerCampaign && key!=null && value.GetArrayLength()>1
                ? PlayerCampaign.ObservationKeys(key,trace,value) : null;
            int i=0;
            foreach (JsonElement e in value.EnumerateArray())
                Observe(e, trace.Child, keys==null ? TemporalChecks.ItemKey(key, trace, e) : keys[i++]);
        }
        else Observe(value, trace.Child, key == null ? null : key + "/" + trace.Name);
    }
}
void CountFrame(JsonElement frame)
{
    if (!historical && (journey || openings || live))
    {
        var m=frame.GetProperty("Meta");
        if (m.GetProperty("BridgeVersion").GetString()!=ArenaRelease.Current)
            throw new InvalidDataException("The current-build sample has another release version.");
        var id=(m.GetProperty("LoadId").GetString()!,m.GetProperty("Turn").GetInt32(),
                m.GetProperty("SandboxFrame").GetInt32(),m.GetProperty("EmpireIndex").GetInt32());
        if (string.IsNullOrWhiteSpace(id.Item1) || !identity.Add(id))
            throw new InvalidDataException("Duplicate or unbound frame in current sample.");
    }
    frames++;
    bool temporal=!openings && !phases;
    if (temporal) changes.Begin(frame.GetProperty("Meta"));
    Observe(frame, root, temporal ? "" : null);
    if (temporal) changes.Complete();
    foreach (var field in matrix)
    {
        if (field.Seen==frames) field.Count++;
        if (field.Observed==frames) field.NonNull++;
        if (field.Populated==frames) field.Examples++;
        if (field.ZeroSeen==frames) field.Zeros++;
        if (field.MinusOneSeen==frames) field.MinusOnes++;
        if (field.TrueSeen==frames) field.Trues++;
        if (field.FalseSeen==frames) field.Falses++;
        if (field.NullSeen==frames) field.Nulls++;
        if (field.EmptyListSeen==frames) field.EmptyLists++;
        if (field.FractionSeen==frames) field.Fractions++;
    }
}
string outputPath = args[1];
bool partial = false;
CampaignEvidence? campaign=null;
BuildStamp? campaignBuild=null;
if (live)
{
    if (!int.TryParse(args[3], out var samples) || samples < 1 || samples > 1000 ||
        !int.TryParse(args[4], out var timeout) || timeout < 1 || timeout > 86400)
        throw new ArgumentException("Bad sample count or timeout.");
    int accepted = await LiveSamples.ReadAsync(samples, timeout, CountFrame,BuildStamp.Current(basePath,host,bridge));
    if (accepted < samples)
    {
        Console.Error.WriteLine($"Timed out after {accepted}/{samples} complete rounds. Requested output left untouched.");
        if (accepted == 0) return 3;
        partial = true;
        outputPath += ".partial.csv";
        Console.Error.WriteLine($"Writing verified rounds only to {outputPath}");
    }
}
else if (openings || journey)
{
    // Resolve the exact compiled host's signature ceiling, including incremental
    // changes to the format within one plug-in release.
    using var scenario = ModuleDefinition.ReadModule(Path.Combine(host,"HumankindArena.Orchestrator.dll"));
    int version=(int)scenario.GetType("HumankindArena.Orchestrator.OpeningDecisions")
        .Fields.Single(f=>f.Name=="Version" && f.IsLiteral).Constant;
    try
    {
        var current=historical ? null : BuildStamp.Current(basePath,host,bridge);
        if (playerCampaign)
        {
            campaignBuild=current!;
            campaign=PlayerCampaign.Read(args[3],outputPath,CountFrame,version,campaignBuild,
                byType[root].Keys.ToHashSet(StringComparer.Ordinal));
            if (campaignBuild!=BuildStamp.Current(basePath,host,bridge))
                throw new InvalidDataException("Build changed during the campaign audit.");
        }
        else RecordedGroups.Read(args[3],openings,CountFrame,version,current,scenarios,phases,playerTrial);
        if(historical) Console.WriteLine("Historical samples only. No current-build or adjacent-turn evidence.");
    }
    catch(Exception ex) when (ex is InvalidDataException or IOException or JsonException or CampaignError or UnauthorizedAccessException or
                              KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
    {
        // A parser error can quote a private JSON key or an operator path.
        Console.Error.WriteLine("Rejected recording. " + (playerCampaign ?
            (ex is CampaignError ? ex.Message : "Invalid or missing player campaign data.") : ex.Message));
        return 4;
    }
}
else if (args.Length==3)
{
    foreach (string path in Directory.EnumerateFiles(Path.Combine(args[2],"turns"),"human_view.json.gz",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
    {
        using var file=File.OpenRead(path);
        using var stream=new GZipStream(file, CompressionMode.Decompress);
        using var doc=JsonDocument.Parse(stream);
        CountFrame(doc.RootElement);
    }
    if (frames==0) throw new InvalidDataException("No archived frames found.");
}
using var output=playerCampaign
    ? new StreamWriter(new FileStream(outputPath,FileMode.CreateNew,FileAccess.Write,FileShare.None),new UTF8Encoding(true))
    : new StreamWriter(outputPath, false, new UTF8Encoding(true));
output.WriteLine(AuditReportLabels.Fields);
static string Sites(SortedSet<string> sites)=>string.Join(" | ",sites);
foreach (var t in matrix.OrderBy(f=>f.Group).ThenBy(f=>f.Model).ThenBy(f=>f.Name))
{
    output.WriteLine(string.Join(",",new[]{t.Group,t.Model,t.Name,t.Type,t.Signal,t.Render.Count.ToString(),t.OtherReads.Count.ToString(),
        frames.ToString(),t.Count.ToString(), t.Examples.ToString(),Sites(t.Sets),Sites(t.EngineReads),Sites(t.OtherSets),Sites(t.Render),Sites(t.OtherReads),
        Sites(t.Literals), t.Pairs.ToString(), t.Changes.ToString(),
        t.Changes > 0 ? "Changed in sample" : t.Pairs > 0 ? "Unchanged in sample" : "No comparable samples",
        t.NonNull.ToString(), partial ? AuditReportLabels.TimedOut : historical ? "Historical reloads (excluded from current build)" :
            live || openings || journey ? AuditReportLabels.Modes[args[2]] : frames == 0 ? "Source only" : AuditReportLabels.Archive,
        t.Changes > 0 ? "Same object changed" : t.NonNull == 0 ? "No reading in this sample" :
        t.Pairs == 0 ? "No adjacent observations of the same object" : t.Literals.Count > 0 ? "Stable sample with a constant branch. Review required." : "A stable sample cannot establish a hardcoded value.",
        t.Zeros.ToString(),t.MinusOnes.ToString(),t.Trues.ToString(),t.Falses.ToString(),
        t.Nulls.ToString(),t.EmptyLists.ToString(),t.Fractions.ToString(),t.ScalarKinds.ToString()}
        .Select(x=>"\""+x.Replace("\"","\"\"")+"\"")));
}
output.Dispose();
string receipt=outputPath+".evidence.json";
if (!historical && !partial && frames>0 && identity.Count==frames)
{
    string Hash(byte[] bytes)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    var keys=identity.OrderBy(x=>x.Load,StringComparer.Ordinal).ThenBy(x=>x.Turn).ThenBy(x=>x.Frame).ThenBy(x=>x.Seat)
        .Select(x=>Hash(JsonSerializer.SerializeToUtf8Bytes(new{x.Load,x.Turn,x.Frame,x.Seat}))).ToArray();
    var proof=new { Schema=1, Version=ArenaRelease.Current, Mode=args[2], Build=campaignBuild??BuildStamp.Current(basePath,host,bridge),
        Frames=frames, Fields=matrix.Count, Sha256=Hash(File.ReadAllBytes(outputPath)), FrameKeys=keys };
    if (campaign==null) File.WriteAllBytes(receipt,JsonSerializer.SerializeToUtf8Bytes(proof));
    else
    {
        var audit=JsonSerializer.SerializeToNode(proof)!;
        audit["Campaign"]=JsonSerializer.SerializeToNode(campaign);
        using var target=new FileStream(receipt,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(target,audit);
        Console.WriteLine($"Verified controlled player openings T{campaign.FirstTurn}..T{campaign.LastTurn} " +
            $"({campaign.TurnsPlayed} turns, {campaign.AdjacentSeatTurns} adjacent seat pairs). Boundary={campaign.Boundary}");
    }
}
else if (File.Exists(receipt)) File.Delete(receipt);
Console.WriteLine($"Properties={matrix.Count}; types={byType.Count}; frames={frames}");
foreach (var group in matrix.GroupBy(f=>f.Group))
    Console.WriteLine($"{group.Key} fields={group.Count()} setter={group.Count(t=>t.Sets.Count>0)} collectionAccess={group.Count(t=>t.Signal==FieldTrace.Access)} directDisplay={group.Count(t=>t.Render.Count>0)}");
return partial ? 3 : 0;

static bool TryDispatchPortCli(string[] argv, out int exitCode)
{
    exitCode = 0;
    if (argv.Length == 0) return false;
    string? verb = argv[0].StartsWith("--", StringComparison.Ordinal) ? argv[0]
        : (argv.Length >= 2 && argv[1].StartsWith("--", StringComparison.Ordinal) ? argv[1] : null);
    if (verb == null) return false;
    bool leading = argv[0] == verb;
    string[] rest = leading ? argv[1..] : argv[2..];
    string? rootArg = leading ? (rest.Length > 0 ? rest[0] : null) : argv[0];
    string[] rootRest = leading ? (rest.Length > 1 ? rest[1..] : Array.Empty<string>()) : rest;
    switch (verb)
    {
        case "--coverage-gate":
            if (string.IsNullOrEmpty(rootArg)) { Console.Error.WriteLine("Usage: --coverage-gate <repoRoot> <args...>"); exitCode = 2; return true; }
            exitCode = CoverageGatePort.RunCli(Path.GetFullPath(rootArg), rootRest); return true;
        case "--exposure-limits":
            if (string.IsNullOrEmpty(rootArg)) { Console.Error.WriteLine("Usage: --exposure-limits <repoRoot> <args...>"); exitCode = 2; return true; }
            exitCode = ExposureLimitsPort.RunCli(Path.GetFullPath(rootArg), rootRest); return true;
        case "--order-check":
            exitCode = OrderCheckPort.RunCli(!leading && !rest.Contains("--root", StringComparer.Ordinal) ? new[] { "--root", argv[0] }.Concat(rest).ToArray() : rest); return true;
        case "--war-history":
            exitCode = WarHistoryPort.RunCli(rest); return true;
        case "--campaign-path":
            exitCode = CampaignPathPort.RunCli(leading ? rest : new[] { argv[0] }.Concat(rest).ToArray()); return true;
        case "--review-native-routes":
            exitCode = ReviewNativeRoutesPort.RunCli(rest); return true;
        case "--review-fields":
            exitCode = ReviewFieldsPort.RunCli(rest); return true;
        case "--verify-recording":
            if (string.IsNullOrEmpty(rootArg)) { Console.Error.WriteLine("Usage: --verify-recording <repoRoot> [<sourceGroupDir> | --self-test]"); exitCode = 2; return true; }
            try
            {
                if (rootRest.Length == 0 || (rootRest.Length == 1 && rootRest[0] == "--self-test")) exitCode = VerifyRecordingPort.RunSelfTest(Path.GetFullPath(rootArg));
                else if (rootRest.Length == 1) { VerifyRecordingPort.Verify(Path.GetFullPath(rootArg), Path.GetFullPath(rootRest[0])); exitCode = 0; }
                else { Console.Error.WriteLine("Usage: --verify-recording <repoRoot> [<sourceGroupDir> | --self-test]"); exitCode = 2; }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or TimeoutException or FormatException or UnauthorizedAccessException)
            { Console.Error.WriteLine(ex.Message); exitCode = 2; }
            return true;
        case "--verify-player-campaign":
            if (string.IsNullOrEmpty(rootArg)) { Console.Error.WriteLine("Usage: --verify-player-campaign <repoRoot> [<toolDll> [fingerprintVersion]]"); exitCode = 2; return true; }
            try
            {
                if (rootRest.Length == 0 || (rootRest.Length == 1 && rootRest[0] == "--self-test")) exitCode = VerifyPlayerCampaignPort.RunSelfTest(Path.GetFullPath(rootArg));
                else if (rootRest.Length == 1) { VerifyPlayerCampaignPort.Verify(Path.GetFullPath(rootArg), Path.GetFullPath(rootRest[0])); exitCode = 0; }
                else if (rootRest.Length == 2 && int.TryParse(rootRest[1], out int fpv)) { VerifyPlayerCampaignPort.Verify(Path.GetFullPath(rootArg), Path.GetFullPath(rootRest[0]), fpv); exitCode = 0; }
                else { Console.Error.WriteLine("Usage: --verify-player-campaign <repoRoot> [<toolDll> [fingerprintVersion]]"); exitCode = 2; }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or TimeoutException or FormatException or UnauthorizedAccessException)
            { Console.Error.WriteLine(ex.Message); exitCode = 2; }
            return true;
        case "--verify-preview-target":
            if (string.IsNullOrEmpty(rootArg)) { Console.Error.WriteLine("Usage: --verify-preview-target <repoRoot>"); exitCode = 2; return true; }
            exitCode = VerifyPreviewTargetPort.RunSelfTest(Path.GetFullPath(rootArg)); return true;
        case "--verify-telegram-contact":
            if (string.IsNullOrEmpty(rootArg)) { Console.Error.WriteLine("Usage: --verify-telegram-contact <repoRoot>"); exitCode = 2; return true; }
            exitCode = VerifyTelegramContactPort.RunSelfTest(Path.GetFullPath(rootArg)); return true;
        case "--historical-regression":
        case "--counterfactual-fow":
        case "--five-column-ledger":
            exitCode = Sr33PdaCli.Dispatch(verb, rootArg, rootRest); return true;
        default:
            return false;
    }
}

// Dictionary keys use stable identity. Mutable counters must never affect hashing.
sealed class FieldTrace(string group,string model,string name,string type,string? child,bool repeated,bool collection)
{
    public readonly string Group = group, Model = model, Name = name, Type = type;
    public readonly string? Child = child;
    public readonly bool Repeated = repeated, Collection = collection;
    public int ZeroSeen, MinusOneSeen, TrueSeen, FalseSeen, NullSeen, EmptyListSeen, FractionSeen;
    public int Zeros, MinusOnes, Trues, Falses, Nulls, EmptyLists, Fractions;
    public int Seen, Observed, NonNull, Populated, Count, Examples, Pairs, Changes;
    // A cross-sectional witness only. Two readings can be from different rows
    // of one array, different empires or different reloads. Do not call this a
    // temporal change or retain any example values in the published CSV.
    private object? firstScalar;
    public int ScalarKinds {get; private set;}
    public void ReadScalar(JsonElement value)
    {
        if (ScalarKinds==2) return;
        object reading = value.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Number when value.TryGetDecimal(out decimal number) => number,
            JsonValueKind.Number => value.GetDouble(),
            _ => throw new InvalidDataException("Expected a scalar.")
        };
        if (ScalarKinds==0) { firstScalar=reading; ScalarKinds=1; }
        else if (!Equals(firstScalar,reading)) { ScalarKinds=2; firstScalar=null; }
    }
    public SortedSet<string> Literals = new();
    public SortedSet<string> Sets=new(),EngineReads=new(),Render=new(),OtherReads=new(),OtherSets=new();
    public const string Access = AuditReportLabels.Collection;
    public string Signal => Sets.Count > 0 ? AuditReportLabels.Direct : Collection && EngineReads.Count > 0 ? Access :
        Child != null && EngineReads.Count > 0 ? AuditReportLabels.Nested : OtherSets.Count > 0 ? AuditReportLabels.Other : AuditReportLabels.NoDirect;
}
