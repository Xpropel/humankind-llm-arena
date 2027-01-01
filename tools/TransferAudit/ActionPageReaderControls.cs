using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Recording;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Use the same constructor, ledger prefix capture and real file reader as the audit.
    // All files are synthetic and confined to a fresh child of the exercise output.
    static void ActionPageReaderControls(string output,Action<bool,string> check)
    {
        void Test(bool ok,string label)=>check(ok,"R309.action-page."+label);
        void Reject(string label,Action action)
        {
            bool rejected=false;
            try{action();}
            catch(InvalidDataException){rejected=true;}
            Test(rejected,label);
        }
        static J Edit(J obj,Action<JsonObject> change)
        {
            var copy=JsonNode.Parse(obj.GetRawText())!.AsObject();
            change(copy);
            return JsonSerializer.SerializeToElement(copy);
        }

        const string file="action_views/T0003_E1_seq0001_pre_action.json";
        const string packedName=file+".gz",another="action_views/T0003_E1_seq0003_post_settle.json.gz";
        const string opening="turns/turn_0003/empire_1/human_view.json.gz";
        string folder=Path.Combine(output,$".page-{Guid.NewGuid():N}");
        Require(!Path.Exists(folder),"Action page control directory already exists");
        string input=Path.Combine(folder,"input"),result=Path.Combine(folder,"reports");
        string At(string relative)=>Path.Combine(input,relative);
        string manifest=At("match_manifest.json"),index=At("action_view_index.jsonl");
        J head=JsonSerializer.SerializeToElement(new{RunId="exercise",GameId="game",LastLoadId="load",
            Status="Completed",ActionViewEncoding="gzip1",RedactedConfig=new{CompactActionViews=true}});
        string reference=At("scenario_reference.json");
        string actions=At("action_audit.jsonl");
        const string validReference="""{"GameId":"game","LoadId":"load"}""";
        void SaveManifest(J m)=>File.WriteAllText(manifest,m.GetRawText());
        void Rows(params J[] rows)=>File.WriteAllText(index,string.Concat(rows.Select(x=>x.GetRawText()+"\n")));
        Trial Open()=>new(input,result);
        byte[] raw=Encoding.UTF8.GetBytes(" \n"+"""{"Meta":{"Turn":3,"EmpireIndex":1,"GameId":"game","LoadId":"load","SandboxFrame":27},"Sample":[1.00,1E-3,"\u00e9"]}"""+"\r\n");
        string logical=Digest(raw).ToLowerInvariant();
        var (encoded,stored)=ActionPageCodec.Encode(raw);
        J Plain(int n,bool alias)=>JsonSerializer.SerializeToElement(new{Turn=3,Seat=1,SandboxFrame=27,Seq=n,
            Stage=alias?"post_unsubmitted":"pre_action",RelativePath=file,Deduplicated=alias,
            Sha256=logical,Bytes=raw.Length,TimestampUtc=DateTimeOffset.UnixEpoch.AddSeconds(n)});
        J Stored(J source,string rel,ActionPageStorage stamp)=>Edit(source,n=>{
            n["RelativePath"]=rel;n["StoredBytes"]=stamp.StoredBytes;n["StoredSha256"]=stamp.StoredSha256;
        });
        J owner=Stored(Plain(1,false),packedName,stored),alias=Stored(Plain(2,true),packedName,stored);
        J Read(Trial trial)=>trial.DecodeVerifiedView(packedName,3,1,27,logical,false);
        void InvalidRows(string label,params J[] rows){Rows(rows);Reject(label,()=>Open());}
        Directory.CreateDirectory(At("action_views"));
        Directory.CreateDirectory(Path.GetDirectoryName(At(opening))!);
        try{
            SaveManifest(head);
            File.WriteAllText(reference,validReference);
            J applied=JsonSerializer.SerializeToElement(new{Outcome="Applied",OrderType="OrderGoTo",
                PostOrderResponse="Valid",PostOrderResponseValue=1});
            void Order(J value)=>File.WriteAllText(actions,value.GetRawText()+"\n");
            Test(Open().views.Length==0,"empty-before-first-action");
            Order(applied);
            Reject("missing-index-after-application",()=>Open());
            Rows();
            Reject("empty-index-after-application",()=>Open());
            Directory.Delete(At("action_views"));
            Reject("absent-pages-and-empty-index",()=>Open());
            File.Delete(index);
            Reject("absent-pages-and-index",()=>Open());
            foreach(string status in new[]{"TurnControl","NotGameOrder","Rejected","PendingOrUnverified"}){
                Order(Edit(applied,n=>n["Outcome"]=status));
                Test(Open().views.Length==0,"insufficient-order-evidence-"+status);
            }
            Order(Edit(applied,n=>n["OrderType"]="PreFlightValidation"));
            Test(Open().views.Length==0,"no-native-order");
            SaveManifest(Edit(head,n=>{n.Remove("ActionViewEncoding");n.Remove("RedactedConfig");}));
            Order(applied);
            Test(Open().views.Length==0,"legacy-action-without-views");
            File.Delete(actions);
            Directory.CreateDirectory(At("action_views"));
            SaveManifest(head);
            File.WriteAllBytes(At(packedName),encoded);
            using(var zipped=new GZipStream(File.Create(At(opening)),CompressionLevel.Fastest))
                zipped.Write(raw);
            Reject("unindexed-file",()=>Open());
            Rows(owner,alias);
            string pending=At("action_view_index.pending");
            File.WriteAllBytes(pending,[42]);
            Reject("uncommitted-complete-line",()=>Open());
            Test(File.ReadAllBytes(pending) is [42],"reader-preserves-marker");
            File.Delete(pending);
            File.Delete(reference);
            Reject("missing-reference",()=>Open());
            Directory.CreateDirectory(reference);
            Reject("reference-directory",()=>Open());
            Directory.Delete(reference);
            foreach(string field in new[]{"GameId","LoadId"}){
                File.WriteAllText(reference,validReference.Replace(field,field.ToLowerInvariant()));
                Reject("reference-wrong-case-"+field,()=>Open());
                File.WriteAllText(reference,validReference.Replace(field+"\":","alias\":\"x\",\""+field+"\":")
                    .Replace("alias",field.ToLowerInvariant()));
                Reject("reference-duplicate-"+field,()=>Open());
            }
            File.WriteAllText(reference,validReference.Replace("\"load\"","\"old\""));
            Reject("reference-load",()=>Open());
            File.WriteAllText(reference,validReference);
            foreach(string field in new[]{"Status","RunId","GameId","LastLoadId","RedactedConfig"}){
                SaveManifest(Edit(head,n=>n[field.ToLowerInvariant()]=n[field]!.DeepClone()));
                Reject("manifest-case-"+field,()=>Open());
            }
            SaveManifest(head);
            const string extra="action_views/orphan.partial";
            File.WriteAllText(At(extra),"unindexed");
            Reject("unindexed-extension",()=>Open());
            File.Delete(At(extra));
            Directory.CreateDirectory(At(extra));
            Reject("nested-directory",()=>Open());
            Directory.Delete(At(extra));
            string valid=owner.GetRawText();
            string[] malformed=[valid,valid+"\r",valid+"\n\n",valid+"\r\r\n",valid+"\r"+valid+"\n",
                valid+"\n  \n","\uFEFF"+valid+"\n"];
            for(int i=0;i<malformed.Length;i++){
                File.WriteAllText(index,malformed[i]);
                Reject("index-framing-"+i,()=>Open());
            }
            File.WriteAllBytes(index,[0xff,0x0a]);
            Reject("non-utf8",()=>Open());
            File.WriteAllText(index,valid+"\r\n");
            Test(Open().views.Length==1,"closed-crlf");
            Rows(owner,alias);
            J[] invalid=[Edit(head,n=>n.Remove("ActionViewEncoding")),
                Edit(head,n=>n.Remove("RedactedConfig")),
                Edit(head,n=>n["RedactedConfig"]!["CompactActionViews"]=false),
                Edit(head,n=>n["RedactedConfig"]!["CompactActionViews"]=null),
                Edit(head,n=>n["RedactedConfig"]!["CompactActionViews"]=1),
                Edit(head,n=>n["RedactedConfig"]!["compactactionviews"]=true),
                Edit(head,n=>n["RedactedConfig"]!["CompactActionViews "]=true),
                Edit(head,n=>n["ActionViewEncoding"]=null),Edit(head,n=>n["ActionViewEncoding"]="GZIP1"),
                Edit(head,n=>n["ActionViewEncoding"]=true),Edit(head,n=>n["actionviewencoding"]="gzip1")];
            for(int i=0;i<invalid.Length;i++){
                SaveManifest(invalid[i]);
                Reject("manifest-"+i,()=>Open());
            }
            SaveManifest(head);
            var audit=Open();
            ActionNameControls(check);
            ActionPageLifetimeControls(Open(),Open(),owner,alias,"packed",check);
            Test(audit.actionPages.Count==1 && audit.views.Length==2 &&
                CanonicalActionOwner(owner,3,1,1,"pre_action") && SameActionFile(owner,alias) &&
                audit.PausedExplorePage(alias),"owner-and-cross-stage-alias");
            audit.hasDecisionMarkers=true;
            var first=audit.ReadView(opening,3,1,27,logical,true);
            Test(audit.fieldViews.SetEquals([("TurnOpening",logical)]) && !audit.actionPages[packedName].Inspected,
                "opening-hash-does-not-cover-storage");
            audit.CheckUnreadPackedPages();
            Test(audit.actionPages[packedName].Inspected && audit.checks.Count==0 && audit.fieldViews.Count==1 &&
                audit.decisionImages.Count==1,"unread-owner-has-no-score-or-clock-effects");
            var shown=audit.ReadView(packedName,3,1,27,logical,false);
            Test(first.GetRawText()==shown.GetRawText() && shown.GetRawText()==Parse(raw).GetRawText() &&
                audit.fieldViews.SetEquals([("TurnOpening",logical),("ActionView",logical)]) &&
                audit.decisionImages.Count==2 && audit.decisionImages.Count(p=>!p.Opening && p.Digest==logical)==1,
                "same-bytes-separate-lanes");
            Reject("opening-as-action",()=>audit.DecodeVerifiedView(opening,3,1,27,logical,false));
            Reject("action-as-opening",()=>audit.DecodeVerifiedView(packedName,3,1,27,logical,true));
            Reject("unindexed-path",()=>audit.DecodeVerifiedView(file,3,1,27,logical,false));
            Reject("different-caller-seat",()=>audit.DecodeVerifiedView(packedName,3,2,27,logical,false));
            Reject("different-caller-turn",()=>audit.DecodeVerifiedView(packedName,4,1,27,logical,false));
            Reject("different-caller-frame",()=>audit.DecodeVerifiedView(packedName,3,1,28,logical,false));
            Reject("different-caller-digest",()=>audit.DecodeVerifiedView(packedName,3,1,27,Digest("other"),false));
            Reject("path-spelling",()=>audit.DecodeVerifiedView("./"+packedName,3,1,27,logical,false));
            File.WriteAllBytes(At(packedName),[0]);
            Reject("changed-after-read",()=>Read(audit));
            Reject("changed-after-read-scoped",()=>{
                using var held=audit.OpenOrderPage(alias,3,1,"battle_command","battle_tactical",false,out _);
            });
            File.WriteAllBytes(At(packedName),encoded);
            InvalidRows("alias-before-owner",alias,owner);
            InvalidRows("missing-owner",Edit(alias,n=>n["Seq"]=1));
            InvalidRows("duplicate-position",owner,alias,alias);
            InvalidRows("gap",owner,Edit(alias,n=>n["Seq"]=3));
            InvalidRows("owner-case",Edit(owner,n=>n["RelativePath"]=packedName.ToUpperInvariant()));
            InvalidRows("owner-escape",Edit(owner,n=>n["RelativePath"]="../"+packedName));
            InvalidRows("owner-variant",Edit(owner,n=>n["RelativePath"]=packedName.Replace('/','\\')));
            InvalidRows("unsafe-stage",Edit(owner,n=>n["Stage"]="../pre_action"));
            InvalidRows("renamed-stage",Edit(owner,n=>n["Stage"]="post_accept"));
            InvalidRows("missing-flag",Edit(owner,n=>n.Remove("Deduplicated")));
            InvalidRows("case-alias",Edit(owner,n=>n["relativepath"]=packedName));
            InvalidRows("stored-key-alias",Edit(owner,n=>n["storedbytes"]=stored.StoredBytes));
            InvalidRows("half-storage",Edit(owner,n=>n.Remove("StoredSha256")));
            InvalidRows("missing-storage",Edit(owner,n=>{n.Remove("StoredBytes");n.Remove("StoredSha256");}));
            InvalidRows("size-type",Edit(owner,n=>n["StoredBytes"]="1"));
            InvalidRows("missing-raw-size",Edit(owner,n=>n.Remove("Bytes")));
            InvalidRows("alias-storage",owner,Edit(alias,n=>n["StoredSha256"]=Digest("wrong")));
            InvalidRows("alias-length",owner,Edit(alias,n=>n["StoredBytes"]=stored.StoredBytes+1));
            InvalidRows("alias-hash",owner,Edit(alias,n=>n["Sha256"]=Digest("wrong")));
            InvalidRows("alias-size",owner,Edit(alias,n=>n["Bytes"]=raw.Length+1));
            InvalidRows("alias-turn",owner,Edit(alias,n=>n["Turn"]=4));
            InvalidRows("alias-seat",owner,Edit(alias,n=>n["Seat"]=2));
            InvalidRows("alias-frame",owner,Edit(alias,n=>n["SandboxFrame"]=28));
            InvalidRows("alias-relocation",owner,Edit(alias,n=>n["RelativePath"]=another));
            InvalidRows("mixed-mode",owner,Plain(2,true));
            InvalidRows("plain-in-packed",Plain(1,false));

            byte[] other=Encoding.UTF8.GetBytes(Parse(raw).GetRawText());
            var distinct=ActionPageCodec.Encode(other);
            File.WriteAllBytes(At(another),distinct.Data);
            J third=Stored(Edit(owner,n=>{n["Seq"]=3;n["Stage"]="post_settle";}),another,distinct.Storage);
            InvalidRows("two-owners-one-logical-hash",owner,alias,third);
            Rows(owner,alias,Edit(third,n=>{n["Sha256"]=Digest(other);n["Bytes"]=other.Length;}));
            var dual=Open();
            dual.CheckUnreadPackedPages();
            Test(dual.actionPages.Count==2 && dual.actionPages.Values.All(p=>p.Inspected) &&
                dual.fieldViews.Count==0 && dual.checks.Count==0,"same-frame-distinct-original-bytes");
            File.Delete(At(another));
            ActionPageStopControls(Open,Order,Rows,owner,alias,check);
            File.Delete(actions);
            Rows(owner,alias);

            void BadPayload(string label,byte[] payload,J indexRow)
            {
                File.WriteAllBytes(At(packedName),payload);
                Rows(indexRow);
                Reject(label,()=>Open().CheckUnreadPackedPages());
            }
            void BadStream(string label,byte[] payload)=>BadPayload(label,payload,
                Stored(owner,packedName,new(payload.Length,Digest(payload).ToLowerInvariant())));
            BadPayload("wrong-physical-size",encoded,Edit(owner,n=>n["StoredBytes"]=encoded.Length+1));
            BadPayload("wrong-physical-hash",encoded,Edit(owner,n=>n["StoredSha256"]=Digest("wrong")));
            BadPayload("wrong-logical-hash",encoded,Edit(owner,n=>n["Sha256"]=Digest(other)));
            BadPayload("logical-overrun",encoded,Edit(owner,n=>n["Bytes"]=raw.Length-1));
            BadPayload("logical-short",encoded,Edit(owner,n=>n["Bytes"]=raw.Length+1));
            BadStream("truncated",encoded[..^1]);
            BadStream("trailing",[..encoded,0]);
            BadStream("concatenated",[..encoded,..encoded]);
            void BadDocument(string label,string json)
            {
                byte[] data=Encoding.UTF8.GetBytes(json);
                var packed=ActionPageCodec.Encode(data);
                BadPayload(label,packed.Data,Stored(Edit(owner,n=>{n["Sha256"]=Digest(data);n["Bytes"]=data.Length;}),
                    packedName,packed.Storage));
            }
            string text=Parse(raw).GetRawText();
            BadDocument("meta-case-alias",text.Replace("\"Meta\":","\"meta\":{},\"Meta\":"));
            BadDocument("meta-space-alias",text.Replace("\"Meta\":","\"Meta \":{},\"Meta\":"));
            BadDocument("turn-case-alias",text.Replace("\"Turn\":3","\"Turn\":3,\"turn\":99"));
            BadDocument("seat-space-alias",text.Replace("\"EmpireIndex\":1","\"EmpireIndex\":1,\" EmpireIndex\":2"));
            BadDocument("load-case-alias",text.Replace("\"LoadId\":","\"loadID\":\"stale\",\"LoadId\":"));
            BadDocument("wrong-game",text.Replace("\"game\"","\"other\""));
            BadDocument("wrong-load",text.Replace("\"load\"","\"other\""));
            BadDocument("wrong-seat",text.Replace("\"EmpireIndex\":1","\"EmpireIndex\":2"));
            BadDocument("duplicate-view-key",text.Replace("\"Meta\":","\"Meta\":{},\"Meta\":"));

            // A real diagnostic reads both lanes and only one action per spelling.
            var epoch=DateTimeOffset.UnixEpoch;
            byte[] StampAt(int n)=>JsonSerializer.SerializeToUtf8Bytes(new{
                Meta=new{Turn=3,EmpireIndex=1,EmpireGuid=37,GameId="game",LoadId="load",SandboxFrame=27,
                    SeatObservationSequence=n,CapturedAtUtc=epoch.AddMilliseconds(n),NumberOfMajorEmpires=4,
                    BridgeVersion="0.6.20",IsAlive=true},UnavailableSections=Array.Empty<string>()});
            byte[] initial=StampAt(3),action=StampAt(4);
            var zippedAction=ActionPageCodec.Encode(action);
            using(var zipped=new GZipStream(File.Create(At(opening)),CompressionLevel.Fastest))
                zipped.Write(initial);
            File.WriteAllBytes(At(packedName),zippedAction.Data);
            J Page(J row)=>Stored(Edit(row,n=>{n["Sha256"]=Digest(action);n["Bytes"]=action.Length;}),
                packedName,zippedAction.Storage);
            Rows(Page(owner),Page(alias));
            var era=Open();
            era.openings[(3,1)]=27;
            era.signOpeningHashes[(3,1)]=Digest(initial);
            era.expectedPlayers.Add((3,1));
            era.CheckValue("SeatCoverage",3,-1,0,27,"Declared","bound","bound");
            Test(era.EraEntrySources(new(1,1,3,1,0,27,4),era.DecodeVerifiedView) is
                [{Source:"Opening"},{Source:"ActionView"}] && era.checks.Count==1 && era.fieldViews.Count==0,
                "era-entry-with-packed-alias");

            J Site(J row)=>Edit(row,n=>{
                n["ActionId"]="item_0";n["BatchId"]="item_0";n["ToolName"]="city_queue";
                n["ActionType"]=PlaceShared;n["NativeOrder"]=PlaceNative;
                n["ItemIndex"]=1;n["BatchTotal"]=1;
                n["Disposition"]=row.B("Deduplicated")?"not_submitted":"pre_action";
            });
            var tool=JsonSerializer.SerializeToElement(new{Turn=3,EmpireIndex=1,Round=1,ProviderCallSequence=7,
                ToolName="city_queue",ToolCallId="item",ErrorCode=ProjectSelectionStop,Succeeded=false,
                PendingVerification=false,IsEndTurnGate=false,OrderRows=0,VerifiedActions=0,
                ReceiptId=(string?)null,Observation=(string?)null,
                Delivery=new{Schema=1,InputFrame=27,ReturnedFrame=27,InputObservation=4,ReturnedObservation=4,
                    InputCapturedAtUtc=epoch.AddMilliseconds(4),ReturnedCapturedAtUtc=epoch.AddMilliseconds(4)}});
            var stop=Edit(tool,n=>n["ErrorCode"]="InvalidWonderPlacementSite");
            J start=Site(Page(owner)),end=Site(Page(alias));
            Test(ProjectStopPair(tool,[tool],[],[start,end])!=null &&
                UnconfirmedSiteStopPair(stop,[stop],[],[start,end])!=null,"both-project-forms");
            var forged=Edit(end,n=>n["StoredSha256"]=Digest("other"));
            Test(ProjectStopPair(tool,[tool],[],[start,forged])==null &&
                UnconfirmedSiteStopPair(stop,[stop],[],[start,forged])==null,"project-alias-storage");
            var prior=Edit(start,n=>{n["ActionId"]="prior";n["BatchId"]="prior";});
            var reused=Edit(start,n=>{n["Seq"]=2;n["Deduplicated"]=true;});
            var final=Edit(end,n=>n["Seq"]=3);
            Test(UnconfirmedSiteStopPair(stop,[stop],[],[prior,reused,final])!=null &&
                ProjectStopPair(tool,[tool],[],[prior,reused,final])==null,"keep-distinct-prior-owner-rules");

            File.WriteAllBytes(At(packedName),encoded);
            File.WriteAllBytes(At(file),raw);
            Rows(owner);
            Reject("closed-unindexed-sibling",()=>Open());
            SaveManifest(Edit(head,n=>n["Status"]="Running"));
            File.WriteAllBytes(pending,[]);
            Reject("live-pending-line",()=>Open());
            File.Delete(pending);
            File.WriteAllText(index,owner.GetRawText());
            var prefix=Open();
            Test(prefix.views.Length==0,"live-unterminated-owner");
            Reject("live-unindexed-no-fallback",()=>Read(prefix));
            File.WriteAllText(index,owner.GetRawText()+"\n"+alias.GetRawText()[..10]);
            using(var writer=new FileStream(At(packedName),FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete)){
                var running=Open();
                Test(running.views.Length==1 && Read(running).GetRawText()==text,"live-shared-complete-prefix");
            }
            ActionPageLifetimeControls(Open(),Open(),owner,owner,"shared",check);
            File.WriteAllBytes(At(packedName),[0]);
            Reject("live-broken-owner-no-plain-fallback",()=>Read(Open()));
            File.Delete(At(packedName));
            File.Delete(reference);
            SaveManifest(Edit(head,n=>n.Remove("ActionViewEncoding")));
            Rows(Plain(1,false),Plain(2,true));
            Test(Open().actionPages.Count==1,"ordinary-opt-in-ignored");
            File.WriteAllText(reference,validReference);
            J legacy=Edit(head,n=>{n.Remove("ActionViewEncoding");n.Remove("RedactedConfig");});
            SaveManifest(legacy);
            var old=Open();
            ActionPageLifetimeControls(Open(),Open(),Plain(1,false),Plain(2,true),"legacy",check);
            Test(old.DecodeVerifiedView(file,3,1,27,logical,false).GetRawText()==text &&
                old.PausedExplorePage(old.views[1]),"legacy-alias");
            SaveManifest(Edit(legacy,n=>n["ActionViewEncoding"]=null));
            Test(Open().DecodeVerifiedView(file,3,1,27,logical,false).GetRawText()==text,"legacy-null");
            const string oldOther="action_views/T0003_E1_seq0002_pre_action.json";
            File.WriteAllBytes(At(oldOther),raw);
            var oldOwner=Edit(Plain(1,false),n=>n["RelativePath"]=file.Replace('/','\\'));
            var oldCopy=Edit(Plain(2,false),n=>n["RelativePath"]=oldOther);
            Rows(oldOwner,oldCopy,Plain(3,true));
            var repeated=Open();
            Test(repeated.DecodeVerifiedView(file.Replace('/','\\'),3,1,27,logical,false).GetRawText()==text &&
                repeated.DecodeVerifiedView(oldOther,3,1,27,logical,false).GetRawText()==text,"legacy-repeated-owners");
            InvalidRows("legacy-alias-must-bind-first",oldOwner,oldCopy,Edit(Plain(3,true),n=>n["RelativePath"]=oldOther));
            File.Delete(At(oldOther));
            InvalidRows("stored-fields-on-plain",Edit(owner,n=>n["RelativePath"]=file));
            InvalidRows("explicit-null-storage",Edit(Plain(1,false),n=>{n["StoredBytes"]=null;n["StoredSha256"]=null;}));
        }
        finally{
            foreach(string path in new[]{manifest,index,actions,reference,At(packedName),At(file),At(another),At(opening)})File.Delete(path);
            Directory.Delete(At("turns/turn_0003/empire_1"));
            Directory.Delete(At("turns/turn_0003"));
            Directory.Delete(At("turns"));
            Directory.Delete(At("action_views"));
            Directory.Delete(input);
            Directory.Delete(folder);
        }
    }
}
