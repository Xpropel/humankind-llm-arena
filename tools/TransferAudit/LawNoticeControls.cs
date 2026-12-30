using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
internal sealed partial class Trial
{
    static void LawNoticeControls(Action<bool,string> check)
    {
        var start=DateTimeOffset.UnixEpoch.AddDays(1);
        var draft=PJ(new{MailboxEmpireIndex=1,MailboxLoadId="test",Turn=55,SenderEmpireIndex=2,RecipientEmpireIndex=1,
            IsPublicBroadcast=false,TelegramId=3,CreatedAtUtc=start.AddSeconds(1),Subject="sample",Message="example"});
        J View(int n)=>PJ(new{Meta=new{Turn=55,EmpireIndex=1,EmpireGuid=3,NumberOfMajorEmpires=4,
            WorldSeed=(int?)null,IsAlive=true,GameId="world",LoadId="test",BridgeVersion="0.6.20",SeatObservationSequence=31+n,
            SandboxFrame=11+n,CapturedAtUtc=start.AddSeconds(2*n),KnownFameStandings=new[]{new{EmpireIndex=2}}},
            UnavailableSections=Array.Empty<object>(),
            Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true}}},
            IncomingTelegrams=n==0?Array.Empty<J>():new[]{draft}});
        var req=PJ(new{Sender=2,EmpireIndex=2,Round=12,Turn=55,ToolCallId="a",ReceiptId="test",Succeeded=true,OrderRows=1,
            PendingVerification=false,TimestampUtc=start.AddSeconds(1.2),ToolName="send_message",
            ArgumentsJson=PJ(new{empireId=1,subject="sample",body="example"}).GetRawText()});
        var a=View(0);var b=View(1);var c=View(2);
        // Use the letter as encoded inside the signed view. A nested JsonElement can re-escape
        // an offset in a timestamp even when the parsed instant is identical.
        var mail=b.GetProperty("IncomingTelegrams")[0];
        bool Valid(J aa,J bb,J cc,J send,J row)=>OneInboxTransition(aa,bb,cc,send,row,1,55);
        check(Valid(a,b,c,req,mail),"203.mail-valid");
        check(draft.GetRawText()==mail.GetRawText() || !Valid(a,b,c,req,draft),"203.mail-bind-serialized");
        check(!Valid(b,b,c,req,mail) && !Valid(a,b,a,req,mail),"203.mail-clock");
        foreach(string key in new[]{"SenderEmpireIndex","RecipientEmpireIndex","MailboxEmpireIndex","IsPublicBroadcast","Turn",
            "MailboxLoadId","Message","Subject","CreatedAtUtc","TelegramId"}){
            var x=PE(mail,n=>n.AsObject().Remove(key));
            check(!Valid(a,b,c,req,x),"203.mail-"+key);
        }
        foreach(string key in new[]{"EmpireIndex","Turn","TimestampUtc","Succeeded","ToolCallId","ReceiptId","ToolName","OrderRows","PendingVerification"})
            check(!Valid(a,b,c,PE(req,n=>n.AsObject().Remove(key)),mail),"203.send-"+key);
        foreach(string key in new[]{"empireId","subject","body"}){
            var altered=JsonNode.Parse(req.GetProperty("ArgumentsJson").GetString()!)!;
            altered[key]="different";
            check(!Valid(a,b,c,PE(req,n=>n["ArgumentsJson"]=altered.ToJsonString()),mail),"203.send-args-"+key);
        }
        check(!Valid(PE(a,n=>n["IncomingTelegrams"]!.AsArray().Add(JsonNode.Parse(mail.GetRawText()))),b,c,req,mail),"203.already-received");
        check(!Valid(a,b,PE(c,n=>n["IncomingTelegrams"]![0]!["Message"]="changed"),req,mail),"203.after-changed");
        check(!Valid(a,b,PE(c,n=>n["Diplomacy"]!["MajorRelations"]![0]!["IsFullyKnown"]=false),req,mail),"203.contact");
        check(!Valid(a,b,c,PE(req,n=>n["TimestampUtc"]=start.AddSeconds(2.1)),mail),"203.late-send");
        check(!Valid(a,b,c,PE(req,n=>n["TimestampUtc"]=start.AddSeconds(0.9)),mail),"203.premature");
    }
}
