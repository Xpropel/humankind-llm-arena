using System.Text.Json;
using HumankindArena.Recording;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The index keeps only scalar identities. No snapshot, payload or open file
    // survives a read. A later user of the same path still verifies its bytes.
    sealed record IndexedActionPage(int Turn,int Seat,int Frame,int Bytes,string Hash,ActionPageStorage? Storage)
    {
        public bool Inspected { get; set; }
        public bool Matches(int t,int e,int frame,string hash)=>
            t==Turn && e==Seat && frame==Frame && Hash.Same(hash);
    }

    readonly Dictionary<string,IndexedActionPage> actionPages=new(StringComparer.Ordinal);

    static string ActionFileName(int turn,int seat,int seq,string stage,bool packed)=>
        FormattableString.Invariant($"action_views/T{turn:D4}_E{seat}_seq{seq:D4}_{stage}{ActionPageCodec.Suffix(packed)}");

    static bool ActionStage(string stage)=>stage.Length>0 &&
        stage.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    // Some diagnostics also run on in-memory rows. A filename suffix alone
    // must never substitute for a complete storage declaration.
    static bool CanonicalActionOwner(J row,int turn,int seat,int seq,string stage)
    {
        if(seq<1 || !ActionStage(stage) || !FieldFalse(row,"Deduplicated"))return false;
        try{
            return row.S("RelativePath")==ActionFileName(turn,seat,seq,stage,ActionPageCodec.Parse(row).HasValue);
        }catch(InvalidDataException){return false;}
    }

    static bool SameActionFile(J left,J right)
    {
        if(left.S("RelativePath")!=right.S("RelativePath"))return false;
        try{return ActionPageCodec.Parse(left)==ActionPageCodec.Parse(right);}
        catch(InvalidDataException){return false;}
    }

    void BindActionPages()
    {
        string reference=Child("scenario_reference.json");
        Require(!Directory.Exists(reference),"Invalid scenario reference");
        bool packed=ActionPageCodec.CheckedEncoding(m,File.Exists(reference));
        if(packed){
            ActionPageCodec.CheckReference(m,Parse(ReadPublishedBytes(reference)));
            // A completed native order has a pre-action snapshot. A turn
            // control, an inspection or a local decline alone need not have one.
            if(!live && views.Length==0)
                Require(!orders.Any(HasAppliedOrder),"Missing packed action evidence");
        }
        var owners=new Dictionary<(int Seat,string Hash),string>();
        int sequence=0;
        foreach(var row in views){
            var storage=ActionPageCodec.Parse(row);
            int turn=row.I("Turn"),seat=row.I("Seat"),frame=row.I("SandboxFrame"),bytes=row.I("Bytes");
            string rel=row.S("RelativePath"),hash=row.S("Sha256"),stage=row.S("Stage");
            if(!packed)rel=rel.Replace('\\','/');
            var identity=(seat,hash.ToLowerInvariant());
            Require(storage.HasValue==packed && DecisionKeys(row) && row.I("Seq")==++sequence &&
                turn>=0 && seat>=0 && frame>=0 && bytes>0 && hash.Length==64 && hash.All(char.IsAsciiHexDigit) &&
                ActionStage(stage),"Invalid action page declaration");
            if(row.B("Deduplicated")){
                // The stage can change between two uses of one observation.
                // Only the earlier physical owner supplies its name and seals.
                Require(owners.TryGetValue(identity,out string? source) && source==rel &&
                    actionPages.TryGetValue(rel,out var first) && first.Matches(turn,seat,frame,hash) &&
                    first.Bytes==bytes && first.Storage==storage,"Unbound action page alias");
                continue;
            }
            // Older recordings can retain more than one complete copy of an
            // observation. Only the original owner can supply an alias.
            Require(FieldFalse(row,"Deduplicated") && rel==ActionFileName(turn,seat,sequence,stage,packed) &&
                (owners.TryAdd(identity,rel) || !packed) && actionPages.TryAdd(rel,new(turn,seat,frame,bytes,hash,storage)),
                "Invalid or ambiguous action page owner");
        }
        // The writer publishes the page before its complete index line.
        // A running inspection only sees the captured index prefix.
        if(live)return;
        string folder=Child("action_views");
        if(!Directory.Exists(folder)){
            Require(!File.Exists(folder) && actionPages.Count==0,"Missing action page directory");
            return;
        }
        int found=0;
        foreach(string entry in Directory.EnumerateFileSystemEntries(folder)){
            if(!packed && !entry.EndsWith(".json",StringComparison.OrdinalIgnoreCase) &&
               !entry.EndsWith(".json.gz",StringComparison.OrdinalIgnoreCase))continue;
            Require(actionPages.ContainsKey("action_views/"+Path.GetFileName(entry)) &&
                (File.GetAttributes(entry)&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0,
                "Unindexed or unsafe action page");
            found++;
        }
        Require(found==actionPages.Count,"Missing indexed action page");
    }

    static bool HasAppliedOrder(J row)
    {
        string kind=row.S("OrderType");
        return row.S("Outcome")=="Applied" && row.S("PostOrderResponse")=="Valid" &&
            row.I("PostOrderResponseValue")==1 && kind.Length>5 && kind.StartsWith("Order",StringComparison.Ordinal) &&
            kind[5] is >= 'A' and <= 'Z';
    }

    // The final flag denotes an opening, regardless of action storage.
    // Only the opening gzip has an independent, non-indexed source of hashes.
    J ReadIndexedViewBody(string rel,int t,int e,int frame,string hash,bool opening,out IndexedActionPage? page)
    {
        page=null;
        if(opening){
            Require(rel==FormattableString.Invariant($"turns/turn_{t:D4}/empire_{e}/human_view.json.gz"),
                "Invalid opening page path");
            return VerifiedViewBody(ViewBytes(Child(rel),live,true),hash);
        }
        using var doc=OpenActionDocument(rel,t,e,frame,hash,out page);
        return doc.RootElement.Clone();
    }

    // Both ownership paths must open the physical page and verify its bytes
    // on every call. An alias is an index relation, never a DOM cache hit.
    JsonDocument OpenActionDocument(string rel,int t,int e,int frame,string hash,out IndexedActionPage? page)
    {
        if(rel.EndsWith(".json",StringComparison.Ordinal))rel=rel.Replace('\\','/');
        if(!actionPages.TryGetValue(rel,out page) || !page.Matches(t,e,frame,hash))
            throw new InvalidDataException("Unknown or conflicting action page");
        string file=Child(rel);
        if(page.Storage is {} stored)
            return JsonDocument.Parse(ActionPageCodec.Read(file,stored,page.Bytes,page.Hash,live));
        var raw=ViewBytes(file,live,false);
        Require(raw.Length==page.Bytes,"Action page size mismatch");
        return OpenVerifiedBody(raw,hash);
    }

    // Opt in only paths whose witnesses stay inside this one CompareActions
    // iteration. ArrivalBatch, PolicyLead and splitFollowups can outlive it.
    // Unknown operations retain detached pages until their consumers are audited.
    static bool UseScopedOrderPage(string tool,string action,bool arrivalWindow)=>(tool,action) switch {
        ("move_army","move_army")=>!arrivalWindow,
        ("battle_command","battle_tactical" or "confirm_battle" or "retreat_battle")=>true,
        ("acknowledge_report","ack_battle_aftermath")=>true,
        ("auto_explore","toggle_auto_explore")=>true,
        ("army_upkeep","further_actions")=>true,
        ("city_queue","enqueue_construction" or "reorder_construction" or "remove_construction")=>true,
        ("city_buyout","buyout_construction" or "buyout_available_construction")=>true,
        ("research_queue","enqueue_technology" or "move_technology" or "remove_technology_at")=>true,
        _=>false
    };

    // The caller keeps both documents open through all comparisons for the
    // order. A retained or unclassified read uses the original detached path.
    JsonDocument? OpenOrderPage(J row,int t,int e,string tool,string action,bool arrivalWindow,out J view)
    {
        string rel=row.S("RelativePath"),hash=row.S("Sha256");
        int frame=row.I("SandboxFrame");
        if(!UseScopedOrderPage(tool,action,arrivalWindow)){
            view=ReadView(rel,t,e,frame,hash,false);
            return null;
        }
        var doc=OpenActionDocument(rel,t,e,frame,hash,out var page);
        try{
            var root=ValidateDecodedPage(doc.RootElement,t,e,frame,page);
            view=InspectPlayerPage(root,t,e,frame,hash,false);
            return doc;
        }catch{
            doc.Dispose();
            throw;
        }
    }

    // A logical digest can already be present in an opening or panel cache.
    // Exercise the remaining packed owners without registering any observations.
    void CheckUnreadPackedPages()
    {
        foreach(var (rel,page) in actionPages){
            if(!page.Storage.HasValue || page.Inspected)continue;
            using var doc=OpenActionDocument(rel,page.Turn,page.Seat,page.Frame,page.Hash,out var owner);
            ValidateDecodedPage(doc.RootElement,page.Turn,page.Seat,page.Frame,owner);
        }
    }
}
