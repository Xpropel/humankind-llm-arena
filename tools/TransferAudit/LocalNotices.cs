using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The CLI may report transport recovery during its one turn. This does not
    // establish the usage or even the existence of any backend attempt.
    static bool NoticeProof(J c){
        var row=c.P("CodexNotices");
        if(row.ValueKind==JsonValueKind.Undefined)return true;
        if(!UniqueKeys(c) || !UniqueKeys(row) || row.ValueKind!=JsonValueKind.Object ||
            row.EnumerateObject().Count()!=7 || row.I("Schema")!=1 ||
            !UpperDigest(row.S("ParentSha256")) || row.S("ParentSha256")!=c.At("CodexWrite.EvidenceSha256").Value() ||
            !UpperDigest(row.S("Digest")) || row.S("Events") is not {Length:>0 and <=20} sequence)return false;
        int status=0,warning=0,retry=0;
        foreach(char code in sequence){
            switch(code){
                case 'S' when retry==0:status++;break;
                case 'W' when retry==0:warning++;break;
                case 'H':case 'C':case 'D':case 'O':case 'I':retry++;break;
                default:return false;
            }
        }
        if(status>8 || warning>8 || retry>4 || row.I("EarlyStatus")!=status || row.I("EarlyWarning")!=warning ||
            row.I("RetryNotices")!=retry || new[]{"EarlyStatus","EarlyWarning","RetryNotices","Schema"}.Any(n=>
               row.P(n).ValueKind!=JsonValueKind.Number || !row.P(n).TryGetInt32(out _)))return false;
        string expected=FormattableString.Invariant($"codex-notices-v1\n{status}\n{warning}\n{retry}\n{sequence}\n{row.S("ParentSha256")}");
        return row.S("Digest")==Digest(expected);
    }
    static void CheckNotices(Action<bool,string> check){
        string parent=Digest("verified");
        J Row(string seq,int s,int w,int r,bool linked=true,bool signed=true){
            string link=linked?parent:Digest("x");
            string sum=Digest(FormattableString.Invariant($"codex-notices-v1\n{s}\n{w}\n{r}\n{seq}\n{link}"));
            return JsonSerializer.SerializeToElement(new{
                CodexWrite=new{EvidenceSha256=parent},
                CodexNotices=new{Schema=1,EarlyStatus=s,EarlyWarning=w,RetryNotices=r,Events=seq,ParentSha256=link,Digest=signed?sum:Digest("tamper")}
            });
        }
        check(NoticeProof(JsonSerializer.SerializeToElement(new{})),"no notification (legacy)");
        check(!NoticeProof(JsonSerializer.SerializeToElement(new{CodexNotices=(string?)null})),"explicit null notification");
        foreach(var z in new[]{"S","W","SSW","WSWSHC","WSICDO","HHHH","C","D","I","O"}){
            int s=z.Count(k=>k=='S'),w=z.Count(k=>k=='W'),r=z.Length-s-w;
            check(NoticeProof(Row(z,s,w,r)),"bound notification "+z);
            check(!NoticeProof(Row(z,s,w,r,false)),"other receipt "+z);
            check(!NoticeProof(Row(z,s,w,r,true,false)),"wrong evidence "+z);
            check(!NoticeProof(Row(z,s,w,r+1)),"extra retry "+z);
        }
        foreach(var z in new[]{"","R","CS","OS","CW","IW","SSSSSSSSS","WWWWWWWWW","ODDDH","s","S W","WHZ"}){
            int s=z.Count(k=>k=='S'),w=z.Count(k=>k=='W');
            check(!NoticeProof(Row(z,s,w,z.Length-s-w)),"invalid notification "+z);
        }
    }
}
