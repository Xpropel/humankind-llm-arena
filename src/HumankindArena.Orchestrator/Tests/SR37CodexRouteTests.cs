using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator;

// Synthetic profiles only. No provider or ambient credentials are needed.
public static class SR37CodexRouteTests
{
    private const string Provider="codex-cli", Url="http://codex-cli.local/v1", Model="gpt-6.3-astra";
    private static LlmEndpointProfile Profile() => new()
    {
        ProviderName=Provider, BaseUrl=Url, Model=Model, ReasoningEffort="max",
        MaxOutputTokens=221616, Stream=false, ParallelToolCalls=true,
        RequestTimeoutSeconds=1200, MaxRetries=1, RequireServedModelMatch=true
    };

    private static LlmEndpointProfile Remote() => new()
    {
        ProviderName="fixture",BaseUrl="https://ordinary.invalid/v1",Model="ordinary"
    };

    private static void Check(bool value)
    {
        if (!value) throw new InvalidOperationException("Codex route assertion failed.");
    }

    private static void Invalid(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Codex route was not rejected.");
    }

    private static string Config(LlmEndpointProfile preferred, LlmEndpointProfile? other=null) =>
        JsonSerializer.Serialize(new ArenaMatchConfig
        {
            DefaultModelProfile=preferred, PlayerSeats=[0,1,2,3],
            EmpireModelOverrides=other==null ? [] : new() {{2,other}}
        });

    private static ArenaMatchConfig Load(string json) =>
        ArenaMatchConfig.LoadSettings(json, _=>throw new InvalidOperationException("Unexpected credential lookup."));

    private static string Wrap(string raw)=>"{\"DefaultModelProfile\":"+raw+"}";
    private static string Override(string raw)=>"{\"EmpireModelOverrides\":{\"0\":"+raw+"}}";

    private static LlmStreamCallResult Success(LlmEndpointProfile profile) => new()
    {
        RequestedModel=Model, ServedModel=Model, ReasoningEffort="max", MaxOutputTokens=221616,
        Succeeded=true, HttpStatusCode=200, WireMatches=true, StreamRequested=false, Attempts=1,
        RequestPayloadJson=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,[],false,[],"auto",true)
    };

    public static void Register(Action<string,Action> run)
    {
        void Case(string id, Action check) => run("SR37_CodexRoute_"+id,check);

        Case("exact",()=>
        {
            var p=Profile(); p.ValidateCodexRoute();
            Check(p.IsCodexCli() && p.IsLocalCli() && !p.IsAgyCli() && p.PreserveToolHistory());
            Check(!p.IsOfficialDeepSeek() && !p.IsXsRelay() && !p.MissingCredential());
            var cfg = Load(Config(p,Profile()));
            Check(cfg.DefaultModelProfile.IsCodexCli() && cfg.ResolveProfileForEmpire(2).IsCodexCli());
            Check(!cfg.MissingPlayerCredential() && !cfg.MissingPlayerCredential([0,1,2,3]));
            Check(cfg.CreateRedactedClone().DefaultModelProfile.IsCodexCli());
        });
        Case("no_ambient_local",()=>
        {
            var p=Profile(); p.ApiKey=null!;
            var config=Load(Config(p,Profile()));
            Check(string.IsNullOrEmpty(config.DefaultModelProfile.ApiKey) &&
                string.IsNullOrEmpty(config.EmpireModelOverrides[2].ApiKey));
        });
        Case("legacy_case_and_comments",()=>
        {
            var input=Config(Profile()).Replace("DefaultModelProfile","defaultmodelprofile")
                .Replace("BaseUrl","baseUrl").Replace("Model\"","model\"").Replace("Stream\"","stream\"");
            input="/*compat*/"+input[..^1]+",}";
            Check(Load(input).DefaultModelProfile.IsCodexCli());
        });
        Case("default_http_local_override",()=>
        {
            var cfg=ArenaMatchConfig.LoadSettings(Config(Remote(),Profile()), _=>"fixture");
            Check(cfg.DefaultModelProfile.ApiKey=="fixture" && cfg.EmpireModelOverrides[2].IsCodexCli());
            Check(cfg.EmpireModelOverrides[2].ApiKey=="" && !cfg.MissingPlayerCredential());
        });
        Case("default_local_http_override",()=>
        {
            var cfg=ArenaMatchConfig.LoadSettings(Config(Profile(),Remote()), _=>"fixture");
            Check(cfg.DefaultModelProfile.ApiKey=="" && cfg.EmpireModelOverrides[2].ApiKey=="fixture");
            Check(cfg.DefaultModelProfile.IsCodexCli() && !cfg.MissingPlayerCredential());
        });
        Case("dedicated_isolation",()=>
        {
            var external=Remote();external.BaseUrl="https://api.deepseek.com/v1";
            int reads=0;
            var cfg=ArenaMatchConfig.LoadSettings(Config(external,Profile()),_=>"fixture"+(++reads));
            Check(cfg.DefaultModelProfile.ApiKey=="fixture2" && cfg.EmpireModelOverrides[2].ApiKey=="");
            Check(cfg.CreateRedactedClone().DefaultModelProfile.ApiKey!="fixture2");
        });
        Case("legacy_nonstream",()=>
        {
            var p=Remote(); p.Stream=true;
            var cfg=ArenaMatchConfig.LoadSettings(Config(p),_=>null);
            Check(!cfg.DefaultModelProfile.Stream && cfg.MissingPlayerCredential());
            Check(p.Stream && !p.IsLocalCli() && !p.IsCodexCli());
        });
        Case("remote_config_extensions",()=>
        {
            var raw=JsonSerializer.Serialize(Remote());
            var cfg=ArenaMatchConfig.LoadSettings(Wrap(raw[..^1]+",\"LegacyField\":1}"),_=>null);
            Check(!cfg.DefaultModelProfile.IsCodexCli() && cfg.MissingPlayerCredential());
        });
        Case("override_missing_credential",()=>
        {
            var cfg=ArenaMatchConfig.LoadSettings(Config(Profile(),Remote()), _=>null);
            Check(cfg.MissingPlayerCredential() && cfg.MissingPlayerCredential([2]) &&
                !cfg.MissingPlayerCredential([0,1,3]));
        });
        Case("default_not_selected",()=>
        {
            var cfg=ArenaMatchConfig.LoadSettings(Config(Remote(),Profile()),_=>null);
            cfg.PlayerSeats=[2];
            Check(!cfg.MissingPlayerCredential() && cfg.MissingPlayerCredential([0,2]));
            cfg.PlayerSeats=null;
            Check(cfg.MissingPlayerCredential());
        });
        Case("ordinary_routes",()=>
        {
            var p=Remote();p.ValidateCodexRoute();
            Check(p.MissingCredential() && !p.IsLocalCli());
            p.ApiKey="fixture";p.Model="gpt-5-codex";
            p.ValidateCodexRoute();
            Check(!p.IsLocalCli() && !p.MissingCredential());
            var prior=Remote();prior.ProviderName="agy-cli";
            Check(prior.IsLocalCli() && !prior.IsCodexCli() && !prior.MissingCredential());
        });
        Case("legacy_reporting",()=>
        {
            var p=Remote();p.RequireServedModelMatch=false;
            var r=new LlmStreamCallResult{StreamRequested=false,RequestedModel=p.Model,
                ServedModel="alias",MaxOutputTokens=p.MaxOutputTokens,ReasoningEffort=p.ReasoningEffort,WireMatches=true};
            Check(PlayerTrial.ServedModelAccepted(p,r) && MatchTelemetryRecorder.ComputeAuditWireMatches(r,p)==true);
        });
        (string Name,Action<LlmEndpointProfile> Edit)[] changes=
        [
            ("missing_provider",p=>p.ProviderName=null!), ("empty_provider",p=>p.ProviderName=""),
            ("provider_case",p=>p.ProviderName="Codex-CLI"), ("provider_space",p=>p.ProviderName+=" "),
            ("wrong_provider",p=>p.ProviderName="http"), ("foreign_cli",p=>p.ProviderName="agy-cli"),
            ("missing_address",p=>p.BaseUrl=null!), ("empty_address",p=>p.BaseUrl=""),
            ("remote_address",p=>p.BaseUrl=Remote().BaseUrl), ("bad_scheme",p=>p.BaseUrl="https://codex-cli.local/v1"),
            ("case_host",p=>p.BaseUrl="http://Codex-cli.local/v1"), ("slash",p=>p.BaseUrl+="/"),
            ("alt_port",p=>p.BaseUrl="http://codex-cli.local:81/v1"),
            ("default_port",p=>p.BaseUrl="http://codex-cli.local:80/v1"),
            ("query",p=>p.BaseUrl+="?unused=1"), ("fragment",p=>p.BaseUrl+="#extra"),
            ("userinfo",p=>p.BaseUrl="http://user@codex-cli.local/v1"),
            ("escaped",p=>p.BaseUrl="http://codex-cli.local/%761"),
            ("dot_segment",p=>p.BaseUrl="http://codex-cli.local/sub/../v1"),
            ("scheme_relative",p=>p.BaseUrl="//codex-cli.local/v1"),
            ("prefix",p=>p.BaseUrl="http://child.codex-cli.local/v1"),
            ("suffix",p=>p.BaseUrl="http://codex-cli.local.invalid/v1"),
            ("model_case",p=>p.Model=Model.ToUpperInvariant()), ("missing_model",p=>p.Model=null!),
            ("model_space",p=>p.Model+=" "), ("model_alias",p=>p.Model="alias"),
            ("effort",p=>p.ReasoningEffort="xhigh"), ("empty_effort",p=>p.ReasoningEffort=""),
            ("output_low",p=>p.MaxOutputTokens--), ("output_high",p=>p.MaxOutputTokens++),
            ("stream",p=>p.Stream=true), ("serial",p=>p.ParallelToolCalls=false),
            ("request_timeout",p=>p.RequestTimeoutSeconds=600), ("chunk_timeout",p=>p.PerChunkIdleTimeoutSeconds++),
            ("no_retries",p=>p.MaxRetries=0), ("extra_retries",p=>p.MaxRetries=2),
            ("loose_model",p=>p.RequireServedModelMatch=false), ("key",p=>p.ApiKey="fixture"),
            ("key_space",p=>p.ApiKey=" "), ("executable",p=>p.AgyCliExecutablePath="unused"),
            ("empty_executable",p=>p.AgyCliExecutablePath=""), ("thinking",p=>p.ThinkingBudget=0),
            ("temperature",p=>p.Temperature=0), ("empty_fields",p=>p.RequestFields=new()),
            ("fields",p=>p.RequestFields=new(){{"n",1}})
        ];
        foreach(var (name,edit) in changes)
        {
            Case(name+"_object",()=>
            {
                var p=Profile(); edit(p);
                Check(!p.IsCodexCli() && !p.IsLocalCli());
                Invalid(p.ValidateCodexRoute);Invalid(()=>p.MissingCredential());
                var result=Success(Profile());
                Check(!PlayerTrial.ServedModelAccepted(p,result) && !PlayerTrial.WireMatch(p,[],[],result) &&
                    MatchTelemetryRecorder.ComputeAuditWireMatches(result,p)==false);
            });
            Case(name+"_default",()=>{var p=Profile();edit(p);Invalid(()=>Load(Config(p)));});
            Case(name+"_override",()=>{var p=Profile();edit(p);Invalid(()=>Load(Config(Remote(),p)));});
        }

        string[] aliasHosts=[Url,"HTTP://CODEX-CLI.LOCAL/V1","http://codex-cli.local./v1",
            "http://codex-cli.local.invalid/v1","http://%63odex-cli.local/v1","http://codex-cli.local@ordinary.invalid/",
            "http://codex-cli.local:8080/noncanonical","http://codex-cli.local/v1#foreign",
            "codex-cli.local","//codex-cli.local/v1","https://codex_cli.local/v1","http://codex\u200b-cli.local/v1",
            "http://ＣＯＤＥＸ-cli.local/v1","http://codex%2dcli.local/v1"];
        foreach(var (host,i) in aliasHosts.Select((s,i)=>(s,i)))
            Case("reserved_host_only_"+i,()=>
            {
                var p=Remote();p.BaseUrl=host;
                Invalid(p.ValidateCodexRoute);Invalid(()=>Load(Config(p)));
            });
        foreach(var (provider,i) in new[]{"codex","CODEX-CLI","codex_cli"," codex-cli ","CodexCli",
            "codex.cli","codex-cli-other","codex\t-cli","codex\0-cli"}.Select((s,i)=>(s,i)))
            Case("reserved_provider_only_"+i,()=>
            {
                var p=Remote();p.ProviderName=provider;
                Invalid(p.ValidateCodexRoute);Invalid(()=>Load(Config(p)));
            });
        foreach(var (model,i) in new[]{Model,Model.ToUpperInvariant(),Model+" ","gpt-6.3-astra-alt","gpt-6.3_astra"}.Select((s,i)=>(s,i)))
            Case("reserved_model_only_"+i,()=>
            {
                var p=Remote();p.Model=model;
                Invalid(p.ValidateCodexRoute);Invalid(()=>Load(Config(p)));
            });
        string[] names=["ProviderName","BaseUrl","Model","ReasoningEffort","MaxOutputTokens","Stream",
            "ParallelToolCalls","RequestTimeoutSeconds","MaxRetries","RequireServedModelMatch"];
        var canonical=JsonSerializer.Serialize(Profile());
        foreach(var name in names)
        {
            Case("absent_"+name,()=>
            {
                var node=JsonNode.Parse(canonical)!.AsObject();
                Check(node.Remove(name));
                Invalid(()=>Load(Wrap(node.ToJsonString())));
                Invalid(()=>Load(Override(node.ToJsonString())));
            });
            Case("duplicate_"+name,()=>
            {
                var value=JsonNode.Parse(canonical)![name]!.ToJsonString();
                string duplicate=canonical[..^1]+",\""+name.ToUpperInvariant()+"\":"+value+"}";
                Invalid(()=>Load(Wrap(duplicate)));
                Invalid(()=>Load(Override(duplicate)));
            });
        }
        string legacy=JsonSerializer.Serialize(Remote());
        string[] shadowed=
        [
            Wrap(canonical)[..^1]+",\"defaultmodelprofile\":"+legacy+"}",
            Wrap(legacy)[..^1]+",\"DefaultModelProfile\":"+canonical+"}",
            "{\"EmpireModelOverrides\":{\"0\":"+canonical+",\"0\":"+legacy+"}}",
            "{\"EmpireModelOverrides\":{\"1\":"+legacy+",\"01\":"+canonical+"}}",
            "{\"EmpireModelOverrides\":{\"2\":"+canonical+"},\"empiremodeloverrides\":{}}",
            "{\"Unexpected\":"+canonical+"}", "{\"DefaultModelProfileTypo\":"+canonical+"}",
            "{\"EmpireModelOverrides\":{\"-1\":"+canonical+"}}",
            Wrap(canonical[..^1]+",\"UnsupportedField\":false}"),
            Wrap(canonical[..^1]+",\"CodexCliExecutablePath\":\"external\"}"),
            Wrap(canonical[..^1]+",\"apiKey\":\"fixture\"}"),
            Wrap(canonical[..^1]+",\"\\u004dodel\":\"ordinary\"}"),
            Wrap(canonical[..^1]+",\"ProviderName\":\"fixture\"}"),
            Wrap(canonical[..^1]+",\"Stream\":true}"),
            canonical
        ];
        foreach(var (raw,i) in shadowed.Select((s,i)=>(s,i)))
            Case("shadowed_"+i,()=>Invalid(()=>Load(raw)));

        Case("no_local_receipt_rejected",()=>
        {
            var p=Profile();var r=Success(p);
            Check(MatchTelemetryRecorder.ComputeAuditWireMatches(r,p)==false &&
                PlayerTrial.ServedModelAccepted(p,r) && !PlayerTrial.WireMatch(p,[],[],r));
            Check(MatchTelemetryRecorder.ComputeAuditWireMatches(r,null)==false);
        });
        Action<LlmStreamCallResult>[] changesToResult=
        [
            r=>r.Succeeded=false, r=>r.WireMatches=null, r=>r.WireMatches=false, r=>r.ServedModel="",
            r=>r.ServedModel="alias", r=>r.RequestedModel="alias",r=>r.ReasoningEffort="other",
            r=>r.MaxOutputTokens++,r=>r.StreamRequested=true,r=>r.StreamRequested=null,r=>r.SseChunkCount=1
        ];
        foreach(var (edit,i) in changesToResult.Select((e,i)=>(e,i)))
            Case("proof_rejected_"+i,()=>
            {
                var p=Profile();var r=Success(p);edit(r);
                Check(MatchTelemetryRecorder.ComputeAuditWireMatches(r,p)==false && !PlayerTrial.WireMatch(p,[],[],r));
            });
        Case("probe_preflight",()=>
        {
            var p=Profile(); p.Model="mismatch";
            Invalid(()=>TransportProbe.RunAsync(p,null!,CancellationToken.None).GetAwaiter().GetResult());
        });
    }
}
