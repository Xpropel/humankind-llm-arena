using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMissilePreview318Tests(Action<string,Action> run)
    {
        const string code="PreviewPositionUnavailable";
        const string text="ERROR [PreviewPositionUnavailable] Bombard previews require a LiveVisible world tile. "+
            "Battle sight or detection alone is insufficient. No preview requested. No order sent.";
        const string prefix="bombard:missile_strike:701:73:";

        // Reuse the same local map, seat, synthetic roster and audit clocks as the
        // original nuclear readiness tests. The missile read uses the real handler.
        static VisibilityProbe314 Read(string layer="Detected",bool battle=false,bool colon=false,
            string? target=null,Func<string,string>? raw=null,bool bind=true,int slot=1)
        {
            var p=new VisibilityProbe314(layer,battle);
            var m=p.Page.Meta;
            string selector=target??prefix+(layer=="Unknown"?"4":"3")+(colon?":":",")+"0";
            string json=JsonSerializer.Serialize(new{tab="military",targetId=selector});
            p.Slot=slot;
            p.Call.ArgumentsJson=raw?.Invoke(json)??json;
            p.Row.ArgumentsJson=p.Call.ArgumentsJson;
            p.History.Clear();
            var other=new LlmToolCall{Name="view_panel",Id="other",
                ArgumentsJson=JsonSerializer.Serialize(new{tab="military",targetId=prefix+(layer=="Unknown"?"3,0":"4,0")})};
            p.History.AddRange(EmpireTurnToolSession.SanitizeToolCallsForHistory(
                slot==0?new[]{p.Call,other}:new[]{other,p.Call}));

            var wire=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://preview.invalid/")});
            bridge.BindLiveMatch(new(){GameId=m.GameId,LoadId=m.LoadId,IsInGame=true,PluginVersion=m.BridgeVersion,
                Turn=m.Turn,NumberOfMajorEmpires=m.NumberOfMajorEmpires});
            bridge.BindPlayerTurn(m.Turn);
            var ctx=new ToolSessionContext(m.Turn,m.EmpireIndex,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!)
                {CurrentRoundIndex=p.Row.Round};
            var spec=TurnToolCatalog.AllSpecs["view_panel"];
            var args=TurnToolCatalog.ParseArgumentsToStringMap(spec.Name,p.Call.ArgumentsJson);
            Task<ToolProcessOutcome> Execute()=>new InspectionAndMetaToolHandler().ExecuteAsync(ctx,p.Call,spec,args,p.Page,default);
            p.Result=(bind?EmpireTurnToolSession.ExecuteQueryAsync(p.Call,spec,p.Page,Execute,default):Execute())
                .GetAwaiter().GetResult();
            p.Row.ErrorCode=p.Result.ErrorCode;
            p.Row.TargetKey=p.Result.TargetKey;
            p.Row.Succeeded=p.Result.Succeeded;
            p.Row.Observation=PlayerOrderObservation.Capture(m.EmpireIndex,m.Turn,p.Page,p.Result);
            p.Sign(p.Result.Feedback);
            Assert(wire.Requests.Count==0 && !p.Result.Succeeded && p.Result.ErrorCode==code &&
                p.Result.Feedback==text && p.Result.AuditedActions.Count==0 && p.Row.Observation==null &&
                p.Body.StartsWith(battle?"[Player view T":"[Panel input T",StringComparison.Ordinal),
                "The local refusal issued a request, changed its wording or claimed an order.");
            return p;
        }

        foreach(string layer in new[]{"ExploredFogged","Detected","Unknown"})
        foreach(bool colon in new[]{false,true})
        run($"MissilePreview318 receipt {layer} colon={colon}",()=>
        {
            foreach(bool battle in new[]{false,true})
            foreach(int slot in new[]{0,1})
            {
                var p=Read(layer,battle,colon,slot:slot);
                var original=p.Row.Delivery!;
                var signed=p.Read();
                Assert(signed.PreviewVisibility==new PreviewVisibilityReceipt(1,120,4,3,layer) &&
                    original==(signed with {PreviewVisibility=null}) && signed.HasFullBody(p.Body) &&
                    !signed.HasFullBody(p.Result.Feedback) && ReferenceEquals(p.Page,p.Result.UpdatedView),
                    "Receipt changed the original signature or the input observation.");
                string compact=JsonSerializer.Serialize(signed.PreviewVisibility);
                string legacy=JsonSerializer.Serialize(original);
                var plain=new ToolProcessOutcome(false,text,new(),p.Page,code,"military");
                Assert(compact==$$"""{"Schema":1,"Total":120,"Explored":4,"Visible":3,"TargetSight":"{{layer}}"}""" &&
                    JsonSerializer.Serialize(p.Result)==JsonSerializer.Serialize(plain) &&
                    !legacy.Contains("PreviewVisibility") &&
                    JsonSerializer.Serialize(JsonSerializer.Deserialize<ToolDeliveryProof>(legacy))==legacy &&
                    JsonSerializer.Deserialize<ToolDeliveryProof>(JsonSerializer.Serialize(signed))==signed,
                    "A local witness was serialized, a selector escaped or legacy delivery changed.");
            }
        });

        run("MissilePreview318 one source can yield three distinct local or remote outcomes",()=>
        {
            var v=FieldView();v.Meta.BridgeVersion="0.6.20";v.Map.ExploredHexTiles[3].VisibilityState="Detected";
            int calls=0;
            Task<StrikeAnswer?> Inspect(StrikeSelection q,CancellationToken ct)
            {
                calls++;
                Assert(q.Viewer==1 && q.Turn==127 && q.GameId==v.Meta.GameId && q.LoadId==v.Meta.LoadId &&
                    q.Parent==701 && q.Units is [73] && q.From==1 && q.Tile==2 && q.Operation=="missile_strike",
                    "A local refusal reached the inspector or selected a different unit.");
                return Task.FromResult<StrikeAnswer?>(null);
            }
            ToolProcessOutcome Select(string tile)=>LiveStrikePanel.ReadAsync(v,1,127,prefix+tile,null,Inspect,default)
                .GetAwaiter().GetResult();
            Assert(Select("3,0").Feedback==text && Select("4,0").Feedback==text &&
                Select("1,0").ErrorCode=="PreviewTargetUnconfirmed" && calls==0,
                "A detected, absent or unidentified cell triggered a lookup.");
            var r=Select("2,0");
            Assert(calls==1 && !r.Succeeded && r.ErrorCode=="PreviewUnavailable" &&
                r.Feedback.Contains("No verifiable preview returned") && !r.Feedback.Contains("No preview requested") &&
                r.AuditedActions.Count==0,"An unverified result was mislabeled as an unrequested preview.");
        });

        run("MissilePreview318 nuclear readiness and bombard previews stay separate",()=>
        {
            var legacy=new VisibilityProbe314("Detected");
            Assert(legacy.Read().PreviewVisibility==new PreviewVisibilityReceipt(1,120,4,3,"Detected") &&
                legacy.Result.ErrorCode=="CombatPreviewOutOfScope" && legacy.Result.Feedback.Contains("No range or target check ran."),
                "Nuclear readiness changed.");
            foreach(string selector in new[]{"bombard:nuclear_strike:701:73:3,0","bombard:air_strike:700:71:3,0"})
                Assert(Read(target:selector).Read().PreviewVisibility==null,
                    "A different strike preview produced a missile receipt.");
        });

        run("MissilePreview318 both coordinates must be valid before the visibility check",()=>
        {
            var v=FieldView();
            ToolProcessOutcome Select(string selector,int seat=1)=>LiveStrikePanel.ReadAsync(v,seat,127,selector,null,
                (_,_)=>throw new InvalidOperationException("Unexpected inspection."),default).GetAwaiter().GetResult();
            Assert(Select(prefix+"12,0").ErrorCode=="InvalidBombardSelector" &&
                Select(prefix+"3:0:1").ErrorCode=="InvalidBombardSelector" &&
                Select(prefix+"3").ErrorCode=="InvalidBombardSelector" &&
                Select("bombard:missile_strike:701:73,71:3,0").ErrorCode=="SelectUnit" &&
                Select(prefix+"3,0",2).ErrorCode=="PreviewUnavailable",
                "Invalid coordinates, excess members or a different seat received the local sight notice.");
        });

        run("MissilePreview318 accepted spellings with no canonical witness keep only the refusal",()=>
        {
            var selections=new[]{
                Read(bind:false),
                Read(target:"bombard:missile_strike:0701:73:3,0"),
                Read(target:"bombard:missile_strike:701:073:3,0"),
                Read(target:"bombard:MISSILE_STRIKE:701:73:3,0"),
                Read(target:prefix+"3, 0"),
                Read(target:prefix+"03,0"),
                Read(raw:s=>s.Insert(1,"\"page\":1,")),
                Read(raw:s=>s.Replace("military","\\u006dilitary"))
            };
            foreach(var p in selections)
                Assert(p.Read().PreviewVisibility==null,"A noncanonical, unbound or paged selection was credited.");
        });

        run("MissilePreview318 another query with equal text cannot replace the bound selection",()=>
        {
            var p=Read();var a=p.Read();
            var clone=new LlmToolCall{Name=p.Call.Name,Id=p.Call.Id,ArgumentsJson=p.Call.ArgumentsJson};
            Assert(a.PreviewVisibility!=null &&
                p.Row.Delivery!.WithPreviewVisibility(p.Run,p.Row,clone,p.Result,p.Page,p.Body,new(p.History),p.Slot)
                    .PreviewVisibility==null,"A replacement tool call was accepted.");
            var other=Read("Unknown");
            p.Result=other.Result with {UpdatedView=p.Page};
            Assert(other.Result.Feedback==text && other.Body==p.Body && p.Read().PreviewVisibility==null,
                "A different cell reused an equal body and input frame.");
        });

        static SquadronCompleteState Squad(VisibilityProbe314 p)=>p.Page.Military.OwnSquadrons[1];
        void Deny(string label,Action<VisibilityProbe314> change)
        {
            run("MissilePreview318 withhold on "+label,()=>
            {
                var p=Read();
                change(p);
                var proof=p.Read();
                Assert(proof.PreviewVisibility==null && ReferenceEquals(proof,p.Row.Delivery),
                    "An inconsistent input changed the original delivery: "+label);
            });
        }

        Deny("wrong slot",p=>p.Slot=0);
        Deny("duplicated slot id",p=>p.History[0].Id=p.Call.Id);
        Deny("altered slot arguments",p=>p.History[1].ArgumentsJson=p.History[0].ArgumentsJson);
        Deny("identical target in another call",p=>p.History[1].Id=p.Row.ToolCallId=p.Call.Id="other-id");
        Deny("modified argument bytes",p=>p.Arguments(p.Call.ArgumentsJson+" "));
        Deny("duplicate JSON key",p=>p.Arguments(p.Call.ArgumentsJson.Insert(1,"\"tab\":\"military\",")));
        Deny("different selection in every copy",p=>p.Arguments(p.Call.ArgumentsJson.Replace("3,0","4,0")));
        Deny("changed parent",p=>p.Arguments(p.Call.ArgumentsJson.Replace(":701:",":700:")));
        Deny("changed unit",p=>p.Arguments(p.Call.ArgumentsJson.Replace(":73:",":71:")));
        Deny("changed operation",p=>p.Arguments(p.Call.ArgumentsJson.Replace("missile_strike","nuclear_strike")));
        Deny("missing provider",p=>p.Row.ProviderCallSequence=null);
        Deny("missing round",p=>p.Row.Round=0);
        Deny("mismatched output",p=>p.Row.ErrorCode="CombatPreviewOutOfScope");
        Deny("not guarded by the real handler",p=>p.Result=new(false,text,new(),p.Page,code,"military"));
        Deny("precommitted row",p=>p.Row.OrderRows=0);
        Deny("order attached",p=>p.Result.AuditedActions.Add((new(),new())));
        Deny("simultaneous alert",p=>{p.Result=p.Result.PrependReadAlert("- Synthetic alert");p.Sign(p.Result.Feedback);});
        Deny("changed error text",p=>p.Sign(text+" Extra."));
        Deny("legacy text",p=>p.Sign("ERROR [PreviewPositionUnavailable] The chosen coordinates are outside your current live map information. No order sent."));
        Deny("extra bytes outside the signature",p=>p.Body+="\nExtra.");
        Deny("damaged body proof",p=>p.Row.Delivery=p.Row.Delivery! with {BodySha256=new string('0',64)});
        Deny("unrelated receipt fields",p=>p.Row.Delivery=p.Row.Delivery! with {MovePairVersion=1});
        Deny("wrong seat",p=>p.Row.EmpireIndex=2);
        Deny("wrong turn",p=>p.Row.Turn++);
        Deny("different game",p=>p.Run.GameId="other");
        Deny("reloaded campaign",p=>p.Run.LastLoadId="previous");
        Deny("changed empire",p=>p.Page.Meta.EmpireGuid++);
        Deny("inactive player",p=>p.Page.Meta.IsAlive=false);
        Deny("stale frame",p=>p.Page.Meta.SandboxFrame++);
        Deny("stale seat clock",p=>p.Page.Meta.SeatObservationSequence++);
        Deny("different global observation",p=>p.Page.Meta.ObservationSequence++);
        Deny("altered timestamp",p=>p.Page.Meta.CapturedAtUtc=p.Page.Meta.CapturedAtUtc.AddTicks(1));
        Deny("another returned page",p=>p.Result=p.Result with {UpdatedView=new VisibilityProbe314().Page});
        Deny("re-signed later observation",p=>{p.Page.Meta.SeatObservationSequence++;p.Sign(text);});
        Deny("different returned frame",p=>p.Row.Delivery=p.Row.Delivery! with {ReturnedFrame=p.Page.Meta.SandboxFrame+1});
        Deny("different returned observation",p=>p.Row.Delivery=p.Row.Delivery! with {ReturnedObservation=20});
        Deny("unavailable data",p=>p.Page.UnavailableSections.Add("Domain9.Military"));
        Deny("map warning",p=>p.Page.DiagnosticsWarnings.Add("Partial map."));
        Deny("partial map",p=>p.Page.Map.HexTilesIncluded=false);
        Deny("missing row",p=>p.Page.Map.ExploredHexTiles.RemoveAt(3));
        Deny("altered identity at equal totals",p=>p.Page.Map.ExploredHexTiles[3].VisibilityState="ExploredFogged");
        Deny("duplicate other tile",p=>p.Page.Map.ExploredHexTiles[1]=p.Page.Map.ExploredHexTiles[0]);
        Deny("wrong coordinates",p=>p.Page.Map.ExploredHexTiles[3].Column++);
        Deny("visible after rejection",p=>{p.Page.Map.ExploredHexTiles[3].VisibilityState="LiveVisible";p.Page.Map.VisibleTileCount++;});
        Deny("marker outside live sight",p=>p.Page.Map.ExploredHexTiles[3].VisibleArmyGuid=808);
        Deny("unknown layer",p=>p.Page.Map.ExploredHexTiles[0].VisibilityState="Other");
        Deny("no detector count",p=>p.Page.Map.DetectedTileCount=null);
        Deny("invalid detector coverage",p=>p.Page.Map.DetectedTileCount=5);
        Deny("foreign source",p=>Squad(p).OwnerEmpireIndex=2);
        Deny("duplicate source",p=>p.Page.Military.OwnSquadrons.Add(Squad(p)));
        Deny("moved source",p=>{Squad(p).TileIndex=2;Squad(p).Column=2;});
        Deny("misaligned source",p=>Squad(p).Column=0);
        Deny("unverified roster",p=>Squad(p).OwnRosterVerified=false);
        Deny("incomplete roster",p=>Squad(p).UnitCount++);
        Deny("unit replaced",p=>Squad(p).Units[0].UnitGuid=74);
        Deny("tag absent",p=>Squad(p).Units[0].OwnAbilityTags.Clear());
        Deny("unit listed twice",p=>p.Page.Military.OwnSquadrons[0].Units[0].UnitGuid=73);
        Deny("unit in two formations",p=>p.Page.Military.OwnArmies.Add(new(){ArmyGuid=44,OwnerEmpireIndex=1,
            Units={new(){UnitGuid=73}}}));
    }
}
