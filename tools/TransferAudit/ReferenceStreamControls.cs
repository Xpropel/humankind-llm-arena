using System.Text;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Only synthetic bytes. A visible length smaller than the backing array models
    // a concurrent append. A nonzero origin models the last block of a large file.
    sealed class ReferenceProbe(byte[] data,long visible,int step=19,long origin=0,
        Action<byte[]>? onRewind=null) : Stream
    {
        long cursor;
        public int LengthReads {get;private set;}
        public override long Length {get {LengthReads++;return visible;}}
        public override long Position {
            get=>cursor;
            set {
                if(value==0 && cursor!=0)onRewind?.Invoke(data);
                cursor=value;
            }
        }
        public override int Read(Span<byte> target){
            if(cursor<origin || cursor+target.Length>visible)
                throw new InvalidOperationException("Read escaped the initial reference window.");
            int at=checked((int)(cursor-origin));
            int count=Math.Min(Math.Min(target.Length,step),data.Length-at);
            if(count<=0)return 0;
            data.AsSpan(at,count).CopyTo(target);
            cursor+=count;
            return count;
        }
        public override int Read(byte[] buffer,int offset,int count)=>Read(buffer.AsSpan(offset,count));
        public override bool CanRead=>true;
        public override bool CanWrite=>false;
        public override bool CanSeek=>true;
        public override void Flush() { }
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }

    static void ReferenceStreamControls(Action<bool,string> check)
    {
        void Test(bool pass,string key)=>check(pass,"R308.reference."+key);
        const string marker="00000000000000000000000000000001";
        static DateTimeOffset Clock(int tick)=>DateTimeOffset.UnixEpoch.AddTicks(tick);
        string Sample(int revision,int start,int end,int reading,int frame=70,int scale=1000)=>
            JsonSerializer.Serialize(new {
                Game="synthetic",Load="initial",Token=marker,Process=7,Version=1,DetailSchema=3,
                Turn=6,Frame=frame,One=scale,Tiles=24,Revision=revision,BeganUtc=Clock(start),Utc=Clock(end),
                Seats=Enumerable.Range(0,4).Select(i=>new {Seat=i,Reading=reading})
            });
        Trial Load(Stream bytes,bool isLive){
            var trial=new Trial(new TransitControl([],[]),"synthetic","initial");
            trial.ReadSampleRows(bytes,isLive,7,marker);
            return trial;
        }
        static byte[] Utf8(string text)=>Encoding.UTF8.GetBytes(text);
        void Reject<T>(byte[] data,bool isLive,string key,long? size=null,Action<byte[]>? rewind=null) where T:Exception
        {
            using var src=new ReferenceProbe(data,size??data.Length,onRewind:rewind);
            try { Load(src,isLive); }
            catch(T) { Test(true,key);return; }
            Test(false,key);
        }

        string a=Sample(0,10,20,7),b=Sample(1,30,40,8),c=Sample(0,50,60,9,71);
        // The legacy reader used the last LF for publication, then ReadLine
        // for decoding. A bare CR inside that prefix still separates records.
        foreach(string sep in new[]{"\r","\r\n","\n"}){
            string key=sep=="\r"?"cr":sep=="\n"?"lf":"crlf";
            byte[] raw=Utf8(a+sep+b+sep+c+" \t\n");
            using var input=new ReferenceProbe(raw,raw.Length,1);
            var loaded=Load(input,false);
            var group=loaded.revisions[(6,70)];
            Test(input.LengthReads==1 && input.Position==raw.Length && loaded.referenceDigest==Digest(raw) &&
                loaded.samples.Count==2 && group.Count==2 && loaded.samples[(6,70)].Equals(group[0]) &&
                group[0].GetRawText()==a && group[1].GetRawText()==b && loaded.samples[(6,71)].GetRawText()==c,key);
            Test(RevisionFor(group,Clock(19))==-1 && RevisionFor(group,Clock(20))==0 &&
                RevisionFor(group,Clock(29))==0 && RevisionFor(group,Clock(30))==-1 &&
                RevisionFor(group,Clock(39))==-1 && RevisionFor(group,Clock(40))==1,key+".as-of");
        }
        byte[] clean=Utf8(a+"\n"),bom=[0xef,0xbb,0xbf];
        byte[] prefixed=[..bom,..clean];
        using(var input=new ReferenceProbe(prefixed,prefixed.Length,1)){
            var t=Load(input,true);
            Test(t.referenceDigest==Digest(prefixed) && t.referenceDigest!=Digest(clean) &&
                t.samples[(6,70)].GetRawText()==a,"keep-bom-in-digest");
        }
        byte[] extended=[..clean,..Utf8(b+"\n")];
        using(var input=new ReferenceProbe(extended,clean.Length)){
            var t=Load(input,true);
            Test(input.LengthReads==1 && t.referenceDigest==Digest(clean) &&
                t.revisions[(6,70)].Count==1,"ignore-appended-row");
        }
        byte[] tail=[..Utf8(b+"\r"+new string('x',18000)),0xf0,0x9f];
        using(var input=new ReferenceProbe([..clean,..tail],clean.Length+tail.Length)){
            var t=Load(input,true);
            Test(input.Position==clean.Length && t.referenceDigest==Digest(clean) &&
                t.revisions[(6,70)].Count==1,"long-unpublished-tail");
        }
        // Appending a newline publishes the preceding bytes, even when malformed.
        byte[] broken=[..clean,..Utf8("{\"Label\":\""),0xe2,0x82];
        using(var input=new ReferenceProbe(broken,broken.Length))
            Test(Load(input,true).referenceDigest==Digest(clean),"ignore-partial-scalar");
        Reject<DecoderFallbackException>([..broken,0x0a],true,"reject-published-partial-scalar");
        const string glyph="\U0001F331";
        string head=a[..^1]+",\"Label\":\"";
        string full=head+glyph+"\"}";
        // Split a scalar and a CRLF across the actual 64 KiB decoder buffer.
        foreach(bool splitCr in new[]{false,true}){
            string row=splitCr?a:full;
            int prefix=65535-Utf8(splitCr?row:head).Length;
            var raw=Utf8(new string(' ',prefix)+row+"\r\n"+b+"\n");
            using var input=new ReferenceProbe(raw,raw.Length,109);
            var t=Load(input,false);
            Test(t.referenceDigest==Digest(raw) && t.revisions[(6,70)].Count==2 &&
                t.samples[(6,70)].GetRawText()==row,splitCr?"split-crlf":"split-unicode");
        }
        byte[] sparse=new byte[8192];sparse[^1]=(byte)'\n';
        long origin=(long)int.MaxValue+37;
        using(var input=new ReferenceProbe(sparse,origin+sparse.Length,107,origin))
            Test(ReferenceEnd(input,false)==origin+sparse.Length && input.LengthReads==1,"long-byte-offset");

        Reject<InvalidDataException>([],true,"empty");
        Reject<InvalidDataException>(Utf8(a+"\r"),true,"no-published-row");
        Reject<InvalidDataException>([..clean,..tail],false,"closed-truncated");
        Reject<EndOfStreamException>(clean,true,"short-source",clean.Length+1);
        Reject<InvalidDataException>(clean.ToArray(),true,"lost-final-lf",rewind:x=>x[^1]=(byte)' ');
        Reject<JsonException>(Utf8(a+"\n\n"),true,"blank-record");
        Reject<JsonException>(Utf8(a+"\n{\n"),true,"published-invalid-json");
        byte[] invalid=[..Utf8(head),0xc3,0x28,..Utf8("\"}\n")];
        Reject<DecoderFallbackException>(invalid,true,"invalid-utf8");
        Reject<DecoderFallbackException>([..bom,..invalid],false,"invalid-utf8-with-bom");
        Reject<DecoderFallbackException>([0xfe,0xff,..Encoding.BigEndianUnicode.GetBytes(a+"\n")],false,"utf16-be");
        Reject<InvalidDataException>(Utf8(a+"\n"+Sample(1,20,40,8)+"\n"),true,"overlapping-revision");
        Reject<InvalidDataException>(Utf8(a+"\n"+Sample(2,30,40,8)+"\n"),false,"revision-gap");
        Reject<InvalidDataException>(Utf8(a+"\n"+Sample(1,30,40,7)+"\n"),false,"unchanged-revision");
        Reject<InvalidDataException>(Utf8(a.Replace("\"Seat\":2","\"Seat\":1")+"\n"),false,"duplicate-seat");
        Reject<InvalidDataException>(Utf8(a+"\n"+Sample(0,50,60,8,69)+"\n"),true,"frame-regression");
        Reject<InvalidDataException>(Utf8(a+"\n"+Sample(0,50,60,9,71,1)+"\n"),false,"changed-scale");
        Reject<InvalidDataException>(Utf8(a.Replace("initial","other")+"\n"),true,"wrong-load");
        Reject<InvalidDataException>(Utf8("{\"Turn\":6,"+a[1..]+"\n"),false,"duplicate-key");
    }
}
