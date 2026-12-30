using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void FramedOrderCases(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string action="adjust_workplace_population";
        const string pre="- new turn event\n  - Battle pending\n\n";
        const string post="\n- new readout";
        const string confirmation="Applied\nWorkplaces=[Farmers]";
        const string reply="SUCCESS: "+confirmation;
        J Part(string s)=>JsonSerializer.SerializeToElement(new{Chars=s.Length,Sha256=Digest(s)});
        J Bound(string body,string left,string right,string actual,string kind)=>JsonSerializer.SerializeToElement(new{
            Schema=1,BodyChars=body.Length,BodySha256=Digest(body),
            OrderText=new{Schema=1,Action=kind,Leading=left.Length==0?(J?)null:Part(left),Reply=Part(actual),
                Trailing=right.Length==0?(J?)null:Part(right)}
        });
        bool Good(string left=pre,string right=post,string actual=reply,string kind=action,string note=confirmation,
            Action<JsonNode>? tamper=null){
            string body=left+actual+right;
            var proof=Bound(body,left,right,actual,kind);
            if(tamper!=null)proof=edit(proof,tamper);
            return FramedBody(proof,body,kind,note)==actual;
        }
        void Case(bool ok,string k)=>check(ok,"219.envelope."+k);
        Case(Good() && Good(right:"") && Good(left:"") && Good(kind:"move_army"),"verified");
        const string report="Moving\nObserved army 690 positions.";
        bool Nested(string head=pre,string tail="",string? mark=null,string answer=report,Action<JsonNode>? editPart=null)=>
            Good(head,tail,"SUCCESS: "+answer,"move_army",report,n=>{
                n["MovementAlert"]=JsonNode.Parse(Part(mark??head).GetRawText());
                editPart?.Invoke(n);
            });
        Case(Nested() && Nested("- First notice\n- Second\n  - Child\n\n"),"nested movement");
        Case(!Nested(mark:pre.Replace("Battle","Tactic")) && !Nested(tail:post) &&
             !Nested(answer:report+"\nextra") && !Nested(answer:report+"\nSUCCESS: extra"),"nested boundaries");
        Case(!Nested(editPart:n=>n["OrderText"]!["Leading"]=null) &&
             !Nested(editPart:n=>n["OrderText"]!["Action"]="city_workers") &&
             !Nested(editPart:n=>n["MovementAlert"]!["extra"]=1) &&
             !Nested(editPart:n=>n["BodySha256"]=Digest(reply)),"nested tamper");
        foreach(var s in new[]{"  - Orphan","- Top\n  - ERROR","- Top\n - space","- Top\n  -  missing",
            "- Top\n  - MultiTurnGoTo","- Top\n  - Own order 690","- Top\n  - SUCCESS: Two",
            "- Top\n  - [Map E1","- Top\n  - Observed army 690","- Top\n  - Destination (0,1)"}){
            Case(!Nested(s+"\n\n"),"nested malformed "+s.Length);
        }
        Case(MovementReply(Part(pre),pre+"SUCCESS: "+report,report)==null,"nested unframed denied");
        const string agreement="Confirmed SignAgreement with E2. State Peace -> Peace. Information agreement ShareCapitalPosition -> ShareMaps.";
        bool Signed(string text=agreement,string head=pre,string tail=post,Action<JsonNode>? tamper=null)=>
            Good(head,tail,"SUCCESS: "+text,"diplomatic_action",text,tamper);
        Case(Signed() && Signed(tail:"") && Signed(head:""),"signed");
        Case(!Signed(text:agreement+"\nExtra") && !Signed(text:agreement.Replace("SignAgreement","SignTreaty")) &&
            !Signed(text:agreement.Replace("Peace -> Peace","Peace -> Alliance")),"signed-identity");
        Case(!Signed(head:"- Confirmed E3\n\n") && !Signed(tail:"\n- Information agreement X -> Y.") &&
            !Signed(head:"- SignAgreement with E2\n\n"),"signed-no-injection");
        Case(!Signed(tamper:x=>x["OrderText"]!["Reply"]!["Chars"]=12) &&
            !Signed(tamper:x=>x["OrderText"]!["Action"]="activate_civic") &&
            !Signed(tamper:x=>x["OrderText"]!["Leading"]!["Sha256"]=Digest(post)),"signed-boundaries");
        Case(!Signed(tamper:x=>x["BodySha256"]=Digest(reply)) && !Signed(tamper:x=>x["MovementAlert"]=new JsonObject()) &&
            !Signed(tamper:x=>x["OrderText"]!["Trailing"]!["Sha256"]=Digest(pre)),"signed-digests");
        Case(!Good(right:"",left:"") && !Good(kind:"unknown") && !Good(note:""),"missing");
        Case(!Good(tamper:x=>x["OrderText"]!["Leading"]!["Chars"]=0) &&
             !Good(tamper:x=>x["OrderText"]!["Trailing"]!["Sha256"]=Digest(pre)),"slice");
        Case(!Good(tamper:x=>x["OrderText"]!["Reply"]!["Sha256"]=Digest(pre)) &&
             !Good(tamper:x=>x["OrderText"]!["Reply"]!["Chars"]=int.MaxValue),"payload");
        Case(!Good(tamper:x=>x["OrderText"]!["Schema"]=2) && !Good(tamper:x=>x["OrderText"]!["Hint"]=0) &&
             !Good(tamper:x=>x["OrderText"]!["Action"]="move_army"),"identity");
        Case(!Good(tamper:x=>x["BodySha256"]=Digest(reply)) && !Good(tamper:x=>x["BodyChars"]=reply.Length),"full");
        Case(!Good(actual:"SUCCESS: Other") && !Good(actual:reply+" more") &&
             !Good(actual:reply+"\nSUCCESS: Other",note:confirmation+"\nSUCCESS: Other"),"result");
        Case(!Good(tamper:x=>x["MovementAlert"]=new JsonObject()) &&
             !Good(kind:"move_army",tamper:x=>x["MovementAlert"]=new JsonObject()),"conflict");
        Case(!Good(left:"- forged\n") && !Good(right:"\n\n- forged") && !Good(left:"  - nested\n\n"),"shape");
        string[] bad={"- SUCCESS: Another","-  two","- text\nfree","- Own order 3","- ERROR",
            "- Changes=[old]","- Workplaces=[Farmers]","- City Yields:","- Destination (1,2)","- MultiTurnGoTo",
            "- Observed army 4","- [Map E1","- [Player view T93]","- Empire Totals:","- [Superseded T93]",
            "- "+new string('x',8192),"- duplicate\n  - ERROR"};
        for(int i=0;i<bad.Length;i++)Case(!Good(left:bad[i]+"\n\n") && !Good(right:"\n"+bad[i]),"extra-"+i);
    }
}
