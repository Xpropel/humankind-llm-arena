using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Recording;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only in-memory selections and encoded pages. No production capture is
    // required, and a failed check never appends to the scoring tables.
    static void StrikeInputControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string id="demo-formation",receipt="00000000000000000000000000000009";
        const string file="preflight/action_views/T0009_E1_C0007_S00.json.gz";
        const string d="2025-01-01T00:00:00Z",sent="2025-01-01T00:00:01Z",at="2025-01-01T00:00:02Z";
        const string decided="2025-01-01T00:00:03Z",done="2025-01-01T00:00:04Z";
        void Test(bool ok,string label)=>verify(ok,"317.preflight."+label);
        J page=Data(new{
            Meta=new{Turn=9,EmpireIndex=1,EmpireGuid=19,GameId="synthetic",LoadId="fixture",IsAlive=true,
                BridgeVersion="0.6.20",WorldWidth=3,WorldHeight=1,SandboxFrame=12,SeatObservationSequence=5,CapturedAtUtc=at},
            UnavailableSections=Array.Empty<string>(),
            Military=new{OwnSquadrons=new[]{new{SquadronGuid=7,OwnerEmpireIndex=1,TileIndex=0,Column=0,Row=0,OwnRosterVerified=true,
                UnitCount=2,Units=new[]{new{UnitGuid=8},new{UnitGuid=9}}}}},
            Map=new{HexTilesIncluded=true,TotalWorldTiles=3,ExploredTileCount=2,ExploredHexTiles=new[]{
                new{TileIndex=0,Column=0,Row=0,VisibilityState="LiveVisible"},
                new{TileIndex=2,Column=2,Row=0,VisibilityState="ExploredFogged"}}}
        });
        byte[] raw=System.Text.Encoding.UTF8.GetBytes(page.GetRawText());
        var packed=ActionPageCodec.Encode(raw);
        string sha=Digest(raw).ToLowerInvariant();
        string args=JsonSerializer.Serialize(new{op="missile_strike",squadronId="7",units="8",x=2,y=0});
        string digest=ToolDigest(id,"air_command",args);
        var proof=new{Schema=1,Slot=0,ActionType="missile_strike",ToolDigest=digest,RelativePath=file,
            Bytes=raw.Length,Sha256=sha,packed.Storage.StoredBytes,packed.Storage.StoredSha256};
        var delivered=new{Schema=1,InputFrame=12,ReturnedFrame=12,InputObservation=5,ReturnedObservation=5,
            InputCapturedAtUtc=at,ReturnedCapturedAtUtc=at,BodyChars=7,BodySha256=Digest("refused")};
        J tool=Data(new{ToolCallId=id,ToolName="air_command",ArgumentsJson=args,ProviderCallSequence=7,
            ReceiptId=receipt,Turn=9,EmpireIndex=1,Round=2,OrderRows=1,TimestampUtc=done,
            Succeeded=false,VerifiedActions=0,PendingVerification=false,IsEndTurnGate=false,ErrorCode="OperationUnavailable",
            PreflightInput=proof,Delivery=delivered,Observation=new{Turn=9,EmpireIndex=1,GameId="synthetic",LoadId="fixture",
                InputFrame=12,ActionIds=new[]{id},Input=new{UnavailableSections=Array.Empty<string>()}}});
        J order=Data(new{ActionId=id,ToolCallId=id,ReceiptId=receipt,Turn=9,EmpireIndex=1,SubPhaseIndex=1,
            Round=2,SubPhase=2,PhaseKind="Interactive",ActionType=proof.ActionType,OrderType="PreFlightValidation",
            Outcome="Rejected",OrderResponse="OperationUnavailable",IsTimeout=false,Succeeded=false,TimestampUtc=decided,
            Parameters=new{squadronGuid="7",unitGuid="8",tileIndex="2"}});
        J source=Data(new{Turn=9,EmpireIndex=1,CallSequence=7,Round=2,CallIndexWithinTurn=2,SubPhaseIndex=1,
            TimestampUtc=sent,SubPhase=1,TotalElapsedMs=300,PhaseKind="Interactive",ReturnedToolDigests=new[]{digest},
            DecisionView=new{Schema=1,Turn=9,Seat=1,Frame=11,SeatObservation=4,CapturedAtUtc=d}});
        var info=StrikeDeclaration(tool,"synthetic","fixture");
        Test(info!=null,"declared");
        if(info==null)return;
        Test(StrikeLedger(source,[tool],tool,info,order),"local-refusal");
        Test(!StrikeLedger(source,[tool,tool],tool,info,order),"duplicate");
        Test(!StrikeLedger(edit(source,x=>x["DecisionView"]!["Frame"]=13),[tool],tool,info,order),"late-decision");
        Test(!StrikeLedger(edit(source,x=>x["ReturnedToolDigests"]![0]=Digest("another")),[tool],tool,info,order),"slot-digest");
        Test(!StrikeLedger(edit(source,x=>x["CallSequence"]=9),[tool],tool,info,order),"call-sequence");
        Test(!StrikeLedger(edit(source,x=>x["SubPhase"]=2),[tool],tool,info,order),"provider-subphase");
        Test(!StrikeLedger(edit(source,x=>x["TimestampUtc"]=decided),[tool],tool,info,order),"prior-execution");
        Test(!StrikeLedger(edit(source,x=>x["TotalElapsedMs"]=1000),[tool],tool,info,order),"short-margin");
        Test(!StrikeLedger(edit(source,x=>x["TotalElapsedMs"]=0),[tool],tool,info,order),"zero-duration");
        string? Visibility(J p)=>StrikeCell(info,tool,order,p,3,1,19);
        var decoded=ActionPageCodec.Decode(packed.Data,info.Storage,info.Bytes,info.Sha);
        using(var doc=OpenVerifiedBody(decoded,sha)){
            ActionPageCodec.CheckIdentity(doc.RootElement,1,9,12,"synthetic","fixture");
            Test(Visibility(doc.RootElement)=="ExploredFogged","packed-visibility");
        }
        Test(Visibility(edit(page,x=>x["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="Detected"))=="Detected","detection");
        Test(Visibility(edit(page,x=>x["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="LiveVisible"))=="LiveVisible","current");
        Test(StrikeCell(info,tool,order,page,3,1,29)==null,"owner");
        void Tool(string key,Action<JsonNode> change)=>
            Test(StrikeDeclaration(edit(tool,change),"synthetic","fixture")==null,key);
        Tool("legacy",x=>x.AsObject().Remove("PreflightInput"));
        Tool("path",x=>x["PreflightInput"]!["RelativePath"]="../"+file);
        Tool("prefix",x=>x["PreflightInput"]!["RelativePath"]="action_views/T0009_E1_C0007_S00.json.gz");
        Tool("suffix",x=>x["PreflightInput"]!["RelativePath"]=file+".gz");
        Tool("unknown",x=>x["PreflightInput"]!["Other"]=4);
        Tool("digest",x=>x["PreflightInput"]!["Sha256"]=sha.ToUpperInvariant());
        Tool("truncated",x=>x["PreflightInput"]!["StoredBytes"]=8);
        Tool("oversize",x=>x["PreflightInput"]!["Bytes"]=ActionPageCodec.MaxBytes+1);
        Tool("wrong-tool",x=>x["PreflightInput"]!["ToolDigest"]=Digest("read"));
        Tool("next-slot",x=>x["PreflightInput"]!["Slot"]=1);
        Tool("verified",x=>x["VerifiedActions"]=1);
        Tool("pending",x=>x["PendingVerification"]=true);
        Tool("clock",x=>x["Delivery"]!["InputCapturedAtUtc"]=sent);
        Tool("observed",x=>x["Delivery"]!["InputObservation"]=4);
        Tool("same-frame-later",x=>x["Delivery"]!["ReturnedObservation"]=6);
        Tool("wrong-load",x=>x["Observation"]!["LoadId"]="other");
        Tool("wrong-seat",x=>x["Observation"]!["EmpireIndex"]=2);
        Tool("post-page",x=>x["Observation"]!["ReturnedFrame"]=12);
        Tool("action",x=>x["Observation"]!["ActionIds"]![0]="different");
        Tool("ambiguous-action",x=>x["Observation"]!["ActionIds"]!.AsArray().Add(id));
        void Reject(string key,Action<JsonNode> change)=>
            Test(!StrikeLedger(source,[tool],tool,info,edit(order,change)),key);
        Reject("cross-ticket",x=>x["ReceiptId"]="other");
        Reject("native",x=>x["OrderType"]="OrderFlyTo");
        Reject("subphase",x=>x["SubPhase"]=1);
        Reject("timeout",x=>x["IsTimeout"]=true);
        Reject("wrong-operation",x=>x["ActionType"]="air_strike");
        Reject("sent",x=>x["PostOrderResponse"]="Valid");
        Reject("engine-frame",x=>x["ValidationFrame"]=12);
        Reject("not-yet-issued",x=>x["TimestampUtc"]=d);
        Reject("wake",x=>x["PhaseKind"]="WakeUp");
        void Omit(string key,Action<JsonNode> change)=>Test(Visibility(edit(page,change))==null,key);
        Omit("clock-input",x=>x["Meta"]!["SeatObservationSequence"]=6);
        Omit("frame-input",x=>x["Meta"]!["SandboxFrame"]=11);
        Omit("time-input",x=>x["Meta"]!["CapturedAtUtc"]=sent);
        Omit("incomplete",x=>x["UnavailableSections"]!.AsArray().Add("Map"));
        Omit("unexplored",x=>{x["Map"]!["ExploredHexTiles"]!.AsArray().RemoveAt(1);x["Map"]!["ExploredTileCount"]=1;});
        Omit("wrong-x",x=>x["Map"]!["ExploredHexTiles"]![1]!["Column"]=1);
        Omit("double-cell",x=>x["Map"]!["ExploredHexTiles"]![0]!["TileIndex"]=2);
        Omit("unknown-state",x=>x["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="unverified");
        Omit("foreign-owner",x=>x["Military"]!["OwnSquadrons"]![0]!["OwnerEmpireIndex"]=2);
        Omit("other-member",x=>x["Military"]!["OwnSquadrons"]![0]!["Units"]![0]!["UnitGuid"]=10);
        Omit("duplicate-member",x=>x["Military"]!["OwnSquadrons"]![0]!["Units"]![0]!["UnitGuid"]=9);
        Omit("unchecked-roster",x=>x["Military"]!["OwnSquadrons"]![0]!["OwnRosterVerified"]=false);
        Omit("invalid-origin",x=>x["Military"]!["OwnSquadrons"]![0]!["Column"]=1);
        Omit("no-origin",x=>x["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="Detected");
        Omit("reused-member",x=>{
            var items=x["Military"]!["OwnSquadrons"]!.AsArray();
            var copy=items[0]!.DeepClone();
            copy["SquadronGuid"]=19;
            items.Add(copy);
        });
        Omit("non-player",x=>x["Meta"]!["WorldSeed"]=0);
    }
}
