using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public static partial class FiveColumnEvidenceExporter
{
    private static bool OneKeyEach(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            return value.EnumerateArray().All(OneKeyEach);
        if (value.ValueKind != JsonValueKind.Object) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(p => seen.Add(p.Name) && OneKeyEach(p.Value));
    }

    // Same three fixed-width component digests as ProviderToolReceipt.Digests.
    private static string ToolDigest(string id, string name, string args)
    {
        static string Stamp(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        return Stamp(Stamp(id) + Stamp(name) + Stamp(args));
    }

    private sealed record ToolCallIndexEntry(string ToolName, int? OrderRows, bool Succeeded,
        long? ProviderSequence = null, string Receipt = "", string Id = "", string Args = "",
        int? Round = null, JsonElement Observation = default, bool Complete = false, bool CleanRead = false);

    private sealed partial class OpeningEvidence
    {
        private sealed record CallProof(long Seq, int Round, int Subphase, string Phase, string Model, HashSet<string> Digests);
        private readonly Dictionary<(int Turn,int Seat,string Hash),CallProof> calls = new();
        private readonly HashSet<(int,int,string)> ambiguous = new();
        private readonly HashSet<long> sequences = new(), duplicateSequences = new();
        private readonly HashSet<string> receipts = new(StringComparer.Ordinal), repeatedReceipts = new(StringComparer.Ordinal);
        private readonly Dictionary<(int,int,long), (CallProof Call,HashSet<string> Names)> wire = new();
        private readonly List<(int Turn,int Seat,long Sequence,string Id)> deliveries = new();
        private readonly List<(string Tool,string Order)> aligned = new();
        private readonly List<(string Model,string Field,EvidenceWitness Proof)> effects = new();

        public void Call(JsonElement call,int turn,int seat,long seq)
        {
            if (seq <= 0) return;
            if (!sequences.Add(seq)) duplicateSequences.Add(seq);
            string hash = ReadOptString(call,"RequestSha256").ToUpperInvariant();
            string model = ReadOptString(call,"RequestedModel"), phase = ReadOptString(call,"PhaseKind");
            if (seat < 0 || turn < 0 || !IsHex64(hash) || !OneKeyEach(call) ||
                ReadOptBool(call,"Succeeded")!=true || ReadOptBool(call,"ParseSucceeded")!=true ||
                ReadOptBool(call,"WireMatches")!=true || ReadOptBool(call,"StreamRequested")!=false ||
                ReadOptInt(call,"SseChunkCount")!=0 || ReadOptInt(call,"HttpStatusCode")!=200 ||
                string.IsNullOrWhiteSpace(model) || model!=ReadOptString(call,"ServedModel") ||
                ReadOptInt(call,"Round") is not int round || round<=0 ||
                ReadOptInt(call,"SubPhaseIndex") is not int subphase || subphase<1 ||
                phase!=(subphase==1?"Interactive":"WakeUp")) return;
            var digests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (call.TryGetProperty("ReturnedToolDigests",out var ds) && ds.ValueKind==JsonValueKind.Array)
                foreach (var d in ds.EnumerateArray())
                    if (d.ValueKind!=JsonValueKind.String || !IsHex64(d.GetString()!) || !digests.Add(d.GetString()!))
                        return;
            var key=(turn,seat,hash);
            if (!calls.TryAdd(key,new(seq,round,subphase,phase,model,digests))) ambiguous.Add(key);
        }

        public ToolCallIndexEntry Tool(JsonElement row,string name,int? count,bool ok,long? seq,string id)
        {
            var receipt=ReadOptString(row,"ReceiptId");
            if (receipt.Length>0 && !receipts.Add(receipt)) repeatedReceipts.Add(receipt);
            JsonElement observation=default;
            if (name=="battle_command" && row.TryGetProperty("Observation",out var obs)) observation=obs.Clone();
            return new(name,count,ok && OneKeyEach(row),seq,receipt,id,ReadOptString(row,"ArgumentsJson"),
                ReadOptInt(row,"Round"),observation,ReadOptBool(row,"PendingVerification")==false &&
                ReadOptInt(row,"VerifiedActions")>0,
                ok && count==0 && name=="map_hex" && OneKeyEach(row) &&
                ReadOptBool(row,"PendingVerification")==false && ReadOptInt(row,"VerifiedActions")==0 &&
                receipt.Length==0 && ReadOptString(row,"ErrorCode").Length==0);
        }

        public long? Request(string run,int turn,int seat,string rel,JsonElement doc,Stream stream,
            Dictionary<(string Model,string Field),FieldAccumulator> fields)
        {
            if (ReadOptBool(doc,"stream")!=false || !doc.TryGetProperty("messages",out var msgs) ||
                msgs.ValueKind!=JsonValueKind.Array || !OneKeyEach(doc))return null;
            stream.Position=0;
            var key=(turn,seat,Convert.ToHexString(SHA256.HashData(stream)));
            if (ambiguous.Contains(key) || !calls.TryGetValue(key,out var call) || duplicateSequences.Contains(call.Seq) ||
                ReadOptString(doc,"model")!=call.Model) return null;
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in Rows(doc,"tools"))
            {
                if (ReadOptString(t,"type")!="function" || !t.TryGetProperty("function",out var f) ||
                    f.ValueKind!=JsonValueKind.Object || string.IsNullOrWhiteSpace(ReadOptString(f,"name")) ||
                    !names.Add(ReadOptString(f,"name")))return null;
            }
            if (!wire.TryAdd((turn,seat,call.Seq),(call,names)))return null;
            if (call.Round==1 && call.Subphase==1)
                MatchOpening(run,turn,seat,call.Seq,rel,doc,names,fields);
            foreach (var msg in Rows(doc,"messages"))
                if (ReadOptString(msg,"role")=="tool" && msg.TryGetProperty("content",out var text) &&
                    text.ValueKind==JsonValueKind.String && !string.IsNullOrWhiteSpace(text.GetString()))
                {
                    var k=(turn,seat,call.Seq,ReadOptString(msg,"tool_call_id"));
                    deliveries.Add(k);
                    if(!mapReplies.TryAdd(k,ParseCenter(text.GetString()!,turn,seat,run,rel)))mapReplies[k]=null;
                }
            return call.Seq;
        }

        private CallProof? Source(int turn,int seat,ToolCallIndexEntry tool)
        {
            if (tool.ProviderSequence is not long seq || tool.Id.Length==0 ||
                !wire.TryGetValue((turn,seat,seq),out var origin) || !origin.Names.Contains(tool.ToolName) ||
                origin.Call.Round!=tool.Round || !origin.Call.Digests.Contains(ToolDigest(tool.Id,tool.ToolName,tool.Args)))return null;
            return origin.Call;
        }

        public void CountDeliveries(Dictionary<(int Turn,int Seat,string Id,string Receipt),ToolCallIndexEntry> index,
            Dictionary<string,ToolAccumulator> toolAcc, RunScanSummary summary,
            Dictionary<(string Model,string Field),FieldAccumulator> fields)
        {
            var grouped = index.ToLookup(k=>(k.Key.Turn,k.Key.Seat,k.Key.Id), k=>k.Value);
            foreach(var d in deliveries)
            {
                var next=wire[(d.Turn,d.Seat,d.Sequence)].Call;
                var eligible=grouped[(d.Turn,d.Seat,d.Id)].Where(tool=>
                    Source(d.Turn,d.Seat,tool) is {} source && source.Seq<d.Sequence &&
                    source.Subphase==next.Subphase && source.Round<next.Round).Take(2).ToArray();
                if(eligible.Length!=1)continue; // History with reused IDs has no unique delivery attribution.
                if(eligible[0].Succeeded && grouped[(d.Turn,d.Seat,d.Id)].Count()==1)
                    ReadOnlyResult(d.Turn,d.Seat,d.Sequence,eligible[0],fields);
                summary.ToolResultMessagesDelivered++;
                GetOrAddTool(toolAcc,eligible[0].ToolName).ToolResultDeliveredCount++;
            }
        }

        public void Applied(RunParsedState entry,JsonElement action,int turn,int seat,ToolCallIndexEntry tool)
        {
            if (!tool.Succeeded || !tool.Complete || tool.OrderRows is not >0 ||
                !Guid.TryParseExact(tool.Receipt,"N",out var receipt) || receipt==Guid.Empty ||
                repeatedReceipts.Contains(tool.Receipt) || ReadOptString(action,"ReceiptId")!=tool.Receipt ||
                Source(turn,seat,tool) is not {} source || !OneKeyEach(action) ||
                ReadOptInt(action,"Round")!=source.Round || ReadOptInt(action,"SubPhaseIndex")!=source.Subphase ||
                ReadOptString(action,"PhaseKind")!=source.Phase || ReadOptString(action,"Outcome")!="Applied" ||
                ReadOptBool(action,"Succeeded")!=true || ReadOptBool(action,"IsTimeout")!=false ||
                ReadOptString(action,"OrderResponse")!="Valid" || ReadOptString(action,"PostOrderResponse")!="Valid" ||
                ReadOptInt(action,"PostOrderResponseValue")!=1 || ReadOptString(action,"FailureCode").Length>0 ||
                (action.TryGetProperty("EngineFailureFlags",out var flags) && flags.ValueKind!=JsonValueKind.Null &&
                    (flags.ValueKind!=JsonValueKind.Array || flags.GetArrayLength()!=0)) ||
                ReadOptInt(action,"ValidationFrame") is not int frame || frame<0 ||
                !action.TryGetProperty("Parameters",out var p) || p.ValueKind!=JsonValueKind.Object)return;
            string order=ReadOptString(action,"OrderType"), kind=ReadOptString(action,"ActionType"),
                id=ReadOptString(action,"ActionId");
            if (string.IsNullOrWhiteSpace(order) || string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(id))return;
            JsonElement args;
            try {using var a=JsonDocument.Parse(tool.Args); args=a.RootElement.Clone();}
            catch(JsonException) {return;}
            if(args.ValueKind!=JsonValueKind.Object || !OneKeyEach(args))return;
            var proof=new EvidenceWitness(entry.RunKey,turn,seat,frame,source.Seq,"action_audit.jsonl");
            bool payment=MatchPurchase(entry,action,p,args,tool,turn,seat);
            if (tool.ToolName=="develop_deposit" && !payment) return;
            if (tool.ToolName=="battle_command" && (id!=tool.Id || !MatchBattle(kind,order,p,args)))return;
            if (tool.ToolName=="move_army" && (id!=tool.Id || kind!="move_army" || order!="OrderGoTo" ||
                Parameter(args,"armyId").Length==0 || Parameter(args,"armyId")!=ReadOptString(p,"armyGuid")))return;
            if (tool.ToolName=="city_queue" && ReadOptString(args,"cityId")!=ReadOptString(p,"settlementGuid"))return;
            aligned.Add((tool.ToolName,order));

            // No free-form confirmedFields or blind object traversal. Only typed,
            // independently matched observations can certify individual receipt fields.
            if (payment)
                foreach (var field in action.GetProperty("ObservedBuyout").EnumerateObject())
                    if (field.Value.ValueKind!=JsonValueKind.Null) effects.Add(("OwnBuyoutCompletionDto",field.Name,proof));
            if (!openings.TryGetValue((turn,seat),out var opening) || frame<opening.Frame ||
                !selectable.TryGetValue((turn,seat,source.Seq),out var cues))return;
            foreach (var cue in cues)
                if (cue.Tool==tool.ToolName && MatchesCue(entry,action,p,args,tool,cue,payment,turn,seat,opening.Frame,frame))
                    effects.Add((cue.Model,cue.Field,proof));
        }

        public void Commit(Dictionary<(string Model,string Field),FieldAccumulator> fields,
            Dictionary<string,ToolAccumulator> tools, Dictionary<string,OrderAccumulator> orders,RunScanSummary summary)
        {
            foreach (var pair in aligned)
            {
                summary.AlignedAppliedOrders++;
                GetOrAddTool(tools,pair.Tool).AlignedAppliedOrders++;
                orders[pair.Order].AlignedAppliedCount++;
            }
            foreach (var item in effects)
                if (fields.TryGetValue((item.Model,item.Field),out var field)) field.RecordReceiptHit(item.Proof);
        }
    }
}
