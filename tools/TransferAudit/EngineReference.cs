using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    readonly Dictionary<(int turn,int frame),J> samples = [];
    readonly HashSet<(int turn,int seat,int frame,string digest)> sampledViews = [];
    readonly HashSet<(int turn,int seat,int frame)> paired = [];
    string? referenceDigest;
    string? referenceToken;

    void LoadSamples(string file)
    {
        string full = Path.GetFullPath(file);
        Require(!full.StartsWith(path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
            && !File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint), "Operator sample must be separate");
        var scope = Parse(ReadPublishedBytes(full+".scope.json"));
        int pid=scope.I("Process");
        string marker=scope.S("Token");
        Require(UniqueKeys(scope) && pid>0 && Guid.TryParseExact(marker,"N",out _) && scope.S("Game")==game &&
            scope.S("Load")==load && scope.S("PreparationId")!="" &&
            Path.GetFileName(full)=="reference-"+marker+".jsonl","Mismatched observer scope");
        if(preparation)Require(id==scope.S("PreparationId"),"Wrong held opening");
        else{
            var sc=Parse(ReadPublishedBytes(Child("scenario_reference.json")));
            Require(UniqueKeys(sc) && sc.B("Verified") && sc.S("GameId")==game && sc.S("LoadId")==load &&
                sc.S("Id")==scope.S("PreparationId"),"Wrong observer preparation");
        }
        using var archive=new FileStream(full,FileMode.Open,FileAccess.Read,
            live ? FileShare.ReadWrite|FileShare.Delete : FileShare.Read,bufferSize:1);
        ReadSampleRows(archive,live,pid,marker);
    }

    // Fix the publication boundary on the original handle before decoding any bytes.
    // A partial live row may contain an incomplete UTF-8 character or even a bare CR.
    static long ReferenceEnd(Stream archive,bool isLive)
    {
        long end=archive.Length;
        Span<byte> tail=stackalloc byte[8192];
        while(end>0){
            int n=(int)Math.Min(tail.Length,end);
            archive.Position=end-n;
            archive.ReadExactly(tail[..n]);
            int lf=tail[..n].LastIndexOf((byte)'\n');
            if(!isLive && lf!=n-1)break;
            if(lf>=0)return end-n+lf+1;
            end-=n;
        }
        throw new InvalidDataException("Incomplete observer record");
    }

    // The decoder and the digest see the very same prefix, including any UTF-8 BOM
    // and original line separators. The caller owns both the file and the hash.
    sealed class ReferencePrefix(Stream source,long end,IncrementalHash hash) : Stream
    {
        long read;
        public override int Read(Span<byte> buffer)
        {
            int n=(int)Math.Min(buffer.Length,end-read);
            if(n==0)return 0;
            var data=buffer[..n];
            source.ReadExactly(data);
            read+=n;
            Require(read<end || data[^1]=='\n',"Incomplete observer record");
            hash.AppendData(data);
            return n;
        }
        public override int Read(byte[] buffer,int offset,int count)=>Read(buffer.AsSpan(offset,count));
        public override long Position { get=>read; set=>throw new NotSupportedException(); }
        public override long Length=>end;
        public override bool CanRead=>true;
        public override bool CanWrite=>false;
        public override bool CanSeek=>false;
        public override void Flush() { }
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }

    void ReadSampleRows(Stream archive,bool isLive,int pid,string marker)
    {
        long end=ReferenceEnd(archive,isLive);
        archive.Position=0;
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var prefix=new ReferencePrefix(archive,end,hash);
        // Strip a UTF-8 preamble only for parsing. Never switch codecs or replace invalid bytes.
        using var input=new StreamReader(prefix,new UTF8Encoding(true,true),detectEncodingFromByteOrderMarks:false,bufferSize:65536);
        referenceToken=marker;
        int last=-1,previous=-1,scale=0,economy=-1,cityFaith=-1,fameVersion=-1,bilateral=-1,command=-1,travel=-1,pooled=-1,funding=-1,personal=-1,stars=-1,modes=-1,policies=-1,spawnVersion=-1,facilities=-1,regionalCulture=-1,knownContacts=-1,researchOffers=-1,civicOffers=-1,minorAgreements=-1,actionFlags=-1,commitments=-1,wonders=-1,technology=-1,priority=-1;
        while(input.ReadLine() is string line)
        {
            var row=Parse(line);
            int t=row.I("Turn"),frame=row.I("Frame");
            int version=EconomyVersion(row);
            Require(version>=0 && (economy<0 || economy==version),"Inconsistent economy readback version");
            economy=version;
            int bonus=FameSampleVersion(row);
            Require(bonus>=0 && (fameVersion<0 || bonus==fameVersion),"Inconsistent fame modifier readback");
            fameVersion=bonus;
            int meter=CityFaithVersion(row);
            Require(meter>=0 && (cityFaith<0 || cityFaith==meter),"Inconsistent city faith readback version");
            cityFaith=meter;
            int terms=BilateralVersion(row);
            Require(terms>=0 && (bilateral<0 || terms==bilateral),"Inconsistent diplomatic readback version");
            bilateral=terms;
            int current=CommandVersion(row);
            Require(current>=0 && (command<0 || current==command),"Inconsistent command readback version");
            command=current;
            int routes=TravelVersion(row);
            Require(routes>=0 && (travel<0||travel==routes),"Inconsistent movement readback version");
            travel=routes;
            int shared=ProjectVersion(row);
            Require(shared>=0 && (pooled<0 || pooled==shared),"Inconsistent shared project readback version");
            pooled=shared;
            int termsVersion=FundingVersion(row);
            Require(termsVersion>=0 && (funding<0 || funding==termsVersion),"Inconsistent funding readback version");
            funding=termsVersion;
            int notice=PersonalVersion(row);
            Require(notice>=0 && (personal<0 || personal==notice),"Inconsistent personal readback version");
            personal=notice;
            int awards=AwardSchema(row);
            Require(awards>=0 && (stars<0 || stars==awards),"Inconsistent star witness version");
            stars=awards;
            int rates=ModeSchema(row);
            Require(rates>=0 && (modes<0 || modes==rates),"Inconsistent city mode readback version");
            modes=rates;
            int stamp=AssignmentVersion(row);
            Require(stamp>=0 && (policies<0 || policies==stamp),"Inconsistent workforce witness version");
            policies=stamp;
            int spawn=SpawnSchema(row);
            Require(spawn>=0 && (spawnVersion<0 || spawnVersion==spawn),"Inconsistent spawn readback version");
            spawnVersion=spawn;
            int tier=ExtractorSchema(row);
            Require(tier>=0 && (facilities<0 || facilities==tier),"Inconsistent extractor readback version");
            facilities=tier;
            int dominance=DominanceSchema(row);
            Require(dominance>=0 && (regionalCulture<0 || regionalCulture==dominance),"Inconsistent culture readback version");
            regionalCulture=dominance;
            int contact=ContactSchema(row);
            Require(contact>=0 && (knownContacts<0 || knownContacts==contact),"Changed contact channel");
            knownContacts=contact;
            int offer=OfferSchema(row);
            Require(offer>=0 && (researchOffers<0 || researchOffers==offer),"Inconsistent science offer channel");
            researchOffers=offer;
            int tree=TechnologyVersion(row);
            Require(tree>=0 && (technology<0 || technology==tree),"Mixed or incomplete technology readback versions");
            technology=tree;
            int civic=CivicOfferSchema(row);
            Require(civic>=0 && (civicOffers<0 || civicOffers==civic),"Inconsistent civic offer channel");
            civicOffers=civic;
            int treaties=MinorSchema(row);
            Require(treaties>=0 && (minorAgreements<0 || minorAgreements==treaties),"Inconsistent minor treaty channel");
            minorAgreements=treaties;
            int flags=BattleActionSchema(row);
            Require(flags>=0 && (actionFlags<0 || actionFlags==flags),"Inconsistent own battle action channel");
            actionFlags=flags;
            int population=PopulationSchema(row);
            Require(population>=0 && (commitments<0 || commitments==population),"Inconsistent population channel");
            commitments=population;
            int wonder=WonderVersion(row);
            Require(wonder>=0 && (wonders<0 || wonders==wonder),"Inconsistent pending wonder readback");
            wonders=wonder;
            int pass=PriorityVersion(row);
            Require(pass>=0 && (priority<0 || priority==pass),"Invalid or mixed poll versions");
            priority=pass;
            Require(UniqueKeys(row) && row.I("Version")==1 && row.S("Game")==game && row.S("Load")==load &&
                row.S("Token")==marker && row.I("Process")==pid && row.I("Tiles") is >0 and <=1000000 &&
                t>0 && t>=previous && frame>=0 && frame>=last && row.I("One")>0 &&
                (scale==0 || row.I("One")==scale) && row.List("Seats").Select(s=>s.I("Seat")).Order().SequenceEqual([0,1,2,3]) &&
                row.I("DetailSchema") is -1 or 1 or 2 or 3 && RegisterSample(row),"Ambiguous or invalid observer sample");
            RecordCostWindow(row);
            last=frame;previous=t;scale=row.I("One");
        }
        Require(samples.Count>0,"Missing observer samples");
        Require(prefix.Position==end,"Incomplete observer record");
        referenceDigest=Convert.ToHexString(hash.GetHashAndReset());
    }

    static bool MergeRosterEntries(J mapped,string key,J extra,string extraKey,int seat,out (J Row,string Id)[] combined)
    {
        combined=mapped.EnumerateArray().Select(x=>(x,x.P(key).Value())).ToArray();
        if(extra.ValueKind!=JsonValueKind.Array || extra.GetArrayLength()==0 || extraKey=="")return true;
        var extraRows=extra.EnumerateArray().ToArray();
        var merged=new List<(J Row,string Id)>(combined.Length+extraRows.Length);
        merged.AddRange(combined);
        var seen=new HashSet<string>(combined.Select(x=>x.Id),StringComparer.Ordinal);
        bool valid=true;
        foreach(var x in extraRows){
            string id=x.P(extraKey).Value();
            if(id.Length==0 || id=="0" || !seen.Add(id) ||
               (x.P("OwnerEmpireIndex").ValueKind!=JsonValueKind.Undefined && x.I("OwnerEmpireIndex")!=seat))
                valid=false;
            merged.Add((x,id));
        }
        combined=merged.ToArray();
        return valid;
    }

    // Require projection fields only where a living modern seat and the paired channel agree on scope.
    static bool RequiredProjectionMeter(J sample,J own,J view,string channel)
    {
        var m=view.P("Meta");var sim=own.P("Simulation");int seat=m.I("EmpireIndex");
        return sample.I("DetailSchema")==3 && sample.I(channel)==1 && sim.I(channel)==1 &&
            m.S("BridgeVersion")=="0.6.20" && m.B("IsAlive") && own.B("IsAlive") &&
            seat>=0 && own.I("Seat")==seat && sim.I("Seat")==seat && m.I("Turn")==sample.I("Turn") &&
            m.I("SandboxFrame")==sample.I("Frame") && PublishedAt(sim.I("Frame"),m.I("SandboxFrame"));
    }

    void CompareSample(J v,int turn,int seat,int frame,string hash)
    {
        if(referenceToken==null || !sampledViews.Add((turn,seat,frame,hash)))return;
        int sampleStart=checks.Count;
        bool found=ReferenceAt(turn,seat,frame,Stamp(v.P("Meta"),"CapturedAtUtc"),"SeatObservation",out var native,out string basis);
        CheckValue("EngineFrame",turn,seat,0,frame,"SeatObservation","as-of",found?basis:"",basis=="AsOf"?"Match":basis);
        if(!found)return;
        bool first=paired.Add((turn,seat,frame));
        // Distinct views of the same seat/frame can carry different capture timestamps.
        // Recheck each unique digest but keep repeat observations out of the primary score.
        var e=native.List("Seats").Single(s=>s.I("Seat")==seat);
        int one=native.I("One");
        void Compare(string stage,string key,string actual,string shown,string? disposition=null)=>
            CheckValue(first?stage:stage+"Repeat",turn,seat,0,frame,key,actual,shown,disposition);
        string Fixed(J x)=>x.D() is decimal raw && raw>int.MinValue && raw<int.MaxValue && raw==decimal.Truncate(raw)
            ? Number(raw/one):"";
        foreach(var (source,target) in new[]{
            ("IsAlive","Meta.IsAlive"),("Era","EraAndCulture.CurrentEraIndex"),("Faction","EraAndCulture.CurrentFactionName"),
            ("CityCap","Economy.CityCap"),("CombatStrength","Military.TotalCombatStrength"),
            ("Stability","Economy.Stability"),("Visible","Map.VisibleTileCount"),("Explored","Map.ExploredTileCount")})
            Compare("NativeFacts",source,e.P(source).Value(),v.At(target).Value());
        foreach(string name in new[]{"MoneyStock","InfluenceStock","ResearchNet","MoneyNet","InfluenceNet","Fame"})
            Compare("NativeFacts",name,Fixed(e.P(name)),v.At(name=="Fame"?"Meta.OwnFameExact":"Economy."+name+"Exact").Value());
        // Presentation rows do not carry the AI frame. Preserve drift as a separate observation.
        var ui=e.P("DelayedUi");
        if(ui.Known())foreach(string field in new[]{"MoneyStock","InfluenceStock","ResearchNet"}){
            string a=Fixed(e.P(field)),b=Fixed(ui.P(field));
            Compare("DelayedUI",field,a,b,a==b&&a!=""?"SameUnclocked":"UnclockedDifference");
        }
        if(ui.Known() && native.I("DetailSchema")==3)
            foreach(var (field,visible) in new[]{("Cities","CityCount"),("Occupied","OccupiedCityCount"),("Captured","CapturedCityCount")}){
                string left=Fixed(ui.P(field)),right=v.At("Economy.CityCounts").P(visible).Value();
                Compare("DelayedCityUI",field,left,right,left!="" && left==right?"SameUnclocked":"UnclockedDifference");
            }
        CompareEntities("Army",e.P("OwnArmies"),v.At("Military.OwnArmies"),"ArmyGuid",["TileIndex","TerritoryIndex"],
            v.At("Military.OwnSquadrons"),"SquadronGuid");
        CompareEntities("Site",e.P("OwnSites"),v.P("Settlements"),"SettlementGuid",["TileIndex","Column","Row","Status"]);
        void CompareEntities(string label,J rows,J mapped,string key,string[] fields,J extra=default,string extraKey=""){
            if(rows.ValueKind!=JsonValueKind.Array || mapped.ValueKind!=JsonValueKind.Array){
                Compare("NativeRoster",label,"array","","Missing");return;
            }
            bool extraSafe=MergeRosterEntries(mapped,key,extra,extraKey,seat,out var current);
            var trueRows=rows.EnumerateArray().ToArray();
            var ids=trueRows.Select(x=>x.P("Id").Value()).ToArray();
            bool safe=ids.All(id=>id.Length>0 && id!="0") && ids.Distinct().Count()==ids.Length;
            Compare("NativeRoster",label+"Count",trueRows.Length.ToString(),current.Length.ToString());
            Compare("NativeRoster",label+"IDs","bound",safe&&extraSafe&&ids.Order().SequenceEqual(current.Select(x=>x.Id).Order())?"bound":"different");
            foreach(var row in trueRows){
                string id=row.P("Id").Value();
                var matches=current.Where(x=>x.Id==id).ToArray();
                if(matches.Length!=1 || !safe || !extraSafe)continue;
                foreach(string f in fields)Compare("NativeRoster",label+id+"."+f,row.P(f).Value(),matches[0].Row.P(f).Value());
            }
        }
        if(native.I("DetailSchema") is 2 or 3)FirstSubsequentRoster(v,native,seat,turn,frame,hash);
        if(native.I("DetailSchema") is 2 or 3)CompareDetails(v,e,turn,seat,frame,one,first,
            RequiredProjectionMeter(native,e,v,"CityFaithReadback"));
        if(native.I("DetailSchema")==3)CompareDirect(v,e,turn,seat,frame,one,first);
        if(native.I("ExtractorReadback")==1)CompareFacilities(v,e.P("Simulation"),turn,seat,frame,one,first,basis=="AsOf",native.I("SuspendedIdentityReadback")==1);
        if(EconomyVersion(native)==1)EconomicReadback(v,e.P("Simulation"),turn,seat,frame,one,first);
        if(BilateralVersion(native)==1)CompareDecisions(v,e.P("Simulation"),turn,seat,frame,one,first);
        if(TravelVersion(native)==1)CompareTravel(v,e.P("Simulation"),turn,seat,frame,one,first);
        if(CommandVersion(native)==1)CompareCommandState(v,e.P("Simulation"),turn,seat,frame,first);
        if(native.I("DetailSchema")==3)CompareNativeChoices(v,e,turn,seat,frame,first,
            RequiredProjectionMeter(native,e,v,"PopulationReadback"));
        if(native.I("ModeReadback")==1){
            if(basis!="AsOf")Compare("NativeModes","Clock","AsOf",basis,"OffClock");
            else{
                CompareModeReadings(v,e,turn,seat,frame,one,first,false);
                CompareModeReadings(v,e.P("Simulation"),turn,seat,frame,one,first,true);
            }
        }
        if(native.I("AssignmentReadback")==1){
            if(basis=="AsOf")CompareAssignment(v,e.P("Simulation"),turn,seat,frame,first);
            else Compare("SimulationWeights","Clock","AsOf",basis,"OffClock");
        }
        if(native.I("StarReadback")==1){
            CompareAwards(v,e,turn,seat,frame,one,first,false);
            CompareAwards(v,e.P("Simulation"),turn,seat,frame,one,first,true);
        }
        if(native.I("DetailSchema")==3)DetectionDetails(v,e,turn,seat,frame,native.I("Tiles"),first);
        CompareMasks(v,native.I("Tiles"),e,(key,a,b)=>Compare("NativeFog",key,a,b));
        if(native.I("DetailSchema") is 2 or 3)CompareTerrain(v,e,turn,seat,frame,native.I("Tiles"),first);
        if(native.I("TechnologyReadback")==1)CompareResearchBook(v,e.P("Simulation"),turn,seat,frame,one,first,basis);
        RegisterDirect(native,e.P("Simulation"),v.P("Meta"),hash,turn,seat,frame,one,basis);
        if(directByView.ContainsKey(hash)){
            projectionByView[hash]=e;
            CompareOwnActionFlags(v,e.P("Simulation"),turn,seat,frame,first);
            ComparePopulation(v,e.P("Simulation"),turn,seat,frame,one,first,hash);
            RecordFaithClocks(native,v,turn,seat,frame,one,hash,first);
        }
        ProjectRows(native,e,v,turn,seat,frame,one,basis,hash,first);
        ObserveFunding(native,e,v,turn,seat,frame,one,basis,first);
        if(CityFaithVersion(native)==1)ObserveCityFaith(e.P("Simulation"),v,turn,seat,frame,one,basis,first);
        if(native.I("FameModifierReadback")==1)CompareFameModifier(e.P("Simulation"),v,turn,seat,frame,one,basis,first);
        RecordDiscrepancies(native,e,v,basis,hash,sampleStart);
        observationProof[hash]=SampleQuality(turn,seat,frame,basis,checks.Skip(sampleStart));
        RecordReadbackMatches(observationProof[hash],checks.Skip(sampleStart));
        queueSampleRanges[observationProof[hash]]=(sampleStart,checks.Count);
        NoteQueueSources(native,e,v,basis,hash,first);
        NoteStudyMoment(native,e,v,basis,hash);
    }
}
