using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMailbox19Tests(Action<string,Action> run)
    {
        RunDiplomaticWake19Tests(run);
        RunTelegramProvenanceTests(run);
        static EmpireCompleteHumanView View(int seat)
        {
            var v=FieldView(seat);
            int contact=(seat+1)%4;
            v.Meta.BridgeVersion="0.6.19";v.Meta.IsAlive=true;v.Meta.LoadId="current";
            v.Meta.KnownFameStandings=[new(){EmpireIndex=contact,IsAlive=true},new(){EmpireIndex=(seat+2)%4,IsAlive=true}];
            v.Diplomacy.MajorRelations=[
                new(){OtherEmpireIndex=contact,IsFullyKnown=true,OtherIsAlive=true,DiplomaticState="VassalToLiege"},
                new(){OtherEmpireIndex=(seat+2)%4,IsFullyKnown=false,OtherIsAlive=true,DiplomaticState="PartialyKnown"}];
            return v;
        }
        static DiplomaticTelegramDto Letter(int from,int to,string body,int turn=127)=>new(){
            SenderEmpireIndex=from,RecipientEmpireIndex=to,IsPublicBroadcast=to==-1,
            Turn=turn,Subject="Offer",Message=body};
        run("Audit19 All four inboxes distinguish private, public, pre-contact and reloaded messages",()=>{
            for(int seat=0;seat<4;seat++)
            {
                var v=View(seat);
                int peer=(seat+1)%4,partial=(seat+2)%4;
                var inbox=new PlayerTelegramHistory(seat,10,v.Meta.LoadId);
                var elsewhere=new PlayerTelegramHistory(peer,10,v.Meta.LoadId);
                var pub=Letter(peer,-1,"public line");
                inbox.Deliver(pub);inbox.Deliver(Letter(peer,seat,"private line"));
                inbox.Deliver(Letter(seat,-1,"my broadcast"));
                Assert(inbox.Deliver(Letter(peer,partial,"someone else"))==null &&
                    inbox.Deliver(elsewhere.Deliver(pub))==null,"A private letter or another receipt was delivered.");
                v.IncomingTelegrams=inbox.Read(new(){peer},0);
                string Read(string key)=>DiplomaticMailbox.Render(v,key,false);
                Assert(DiplomaticMailbox.Scoped(v) && Read("public").Contains("public line") &&
                    !Read("public").Contains("private line") && Read("private:"+peer).Contains("private line") &&
                    !Read("private").Contains("public line") && !Read("public:"+peer).Contains("my broadcast"),
                    "Channel, recipient, or sender filter mixed messages.");
                Assert(!DiplomaticMailbox.Supports(v,$"{peer}:{partial}",out _) &&
                    !DiplomaticMailbox.Supports(v,$"private:{partial}",out _) &&
                    !DiplomaticMailbox.Supports(v,"p1:p2",out _) && !DiplomaticMailbox.Supports(v,"private:",out _),
                    "Repeated and ambiguous selectors were silently replaced.");
                var saved=v.IncomingTelegrams[0];
                v.IncomingTelegrams[0]=elsewhere.Deliver(pub);
                Assert(!DiplomaticMailbox.Scoped(v) && !Read("public").Contains("public line"),"Wrong mailbox.");
                v.IncomingTelegrams[0]=saved;v.Meta.LoadId="reloaded";
                Assert(!DiplomaticMailbox.Scoped(v) && !Read("private").Contains("private line"),"Wrong load.");
                v.Meta.LoadId="current";v.Diplomacy.MajorRelations[0].OtherIsAlive=false;
                Assert(DiplomaticMailbox.Scoped(v) && !DiplomaticMailbox.CanSend(v,peer) && !DiplomaticMailbox.CanSend(v,-1),
                    "Archived messages disappeared or dead contacts could still receive.");
                v.Diplomacy.MajorRelations[0].IsFullyKnown=false;
                Assert(!DiplomaticMailbox.Scoped(v) && !Read("").Contains("private line"),"A partial contact remained eligible.");
                v.Diplomacy.MajorRelations.Clear();Assert(!DiplomaticMailbox.Scoped(v),"No current bilateral evidence.");
            }
        });
        run("Audit19 Message guidance never treats a fixed number as a contact",()=>{
            foreach (string file in new[]{
                "src/HumankindArena.CliHost/Panels/DiplomaticMailbox.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/InspectionAndMetaToolDefs.cs",
                "manuals/04_diplomacy_grievances_and_war_support.md"})
            {
                var text=V065Source(file);
                Assert(!System.Text.RegularExpressions.Regex.IsMatch(text,@"\b(?:private|public):\s*[-+]?\d"),
                    "Player guidance hardcodes a participant in "+file);
                if (file.StartsWith("manuals/",StringComparison.Ordinal))
                    Assert(text.Contains("private:<known numeric empire index>") &&
                        text.Contains("public:<known numeric empire index>"),"Manual must identify both filters as templates.");
            }
            var v=View(3);v.Meta.NumberOfMajorEmpires=4;v.Meta.GameId="g";v.Meta.Turn=127;v.Meta.SandboxFrame=80;
            v.Diplomacy.GrievanceViewerEmpireIndex=3;
            string Hint()=>DiplomaticMailbox.Render(v,"private:invalid",false);
            Assert(Hint().Contains("private:0") && Hint().Contains("public:0") && !Hint().Contains("private:1"),
                "Guidance omitted E0 or suggested a partial contact.");
            v.Diplomacy.MajorRelations[0].OtherIsAlive=false;
            Assert(!Hint().Contains("private:") && !Hint().Contains("public:"),"A dead contact was recommended.");
            v.Diplomacy.MajorRelations.Clear();
            Assert(!Hint().Contains("private:") && !Hint().Contains("public:"),"No contacts should suggest only channels.");
        });
        run("Audit19 No malformed address can become a broadcast or message from another seat",()=>{
            var v=View(1);
            GameActionCommandDto? Send(string target,string body="text",bool spoof=false)
            {
                var p=new Dictionary<string,string>{{"empireId",target},{"subject","Talk"},{"body",body}};
                if (spoof)p["from"]="3";
                return SimulationOrderToolHandler.TranslateToBridgeCommand("send","send_message",p,v).Cmd;
            }
            Assert(Send("2")?.Parameters["recipientEmpireIndex"]=="2" && Send("-1")?.Parameters["recipientEmpireIndex"]=="-1",
                "Legitimate contact or explicit public message blocked.");
            foreach(string value in new[]{"-01","-0"," 2","+2","","1","3","-2","2.0","2147483648","all"})
                Assert(Send(value)==null,"Invalid target "+value+" was accepted.");
            Assert(Send("2","   ")==null && Send("2","message",true)==null,"Missing message or sender override accepted.");
            v.Meta.IsAlive=false;Assert(Send("2")==null && Send("-1")==null,"Eliminated player sent a message.");
            var http=V065Code("src/HumankindLLMBridge/BridgeHttpServer.cs");
            var cli=V065Source("src/HumankindArena.CliHost/CliSessionAndActionCommands.cs");
            Assert(http.Contains("SendTelegram(body, expectedMailTurn, mailLoad, out bool contactBusy)") && http.Contains("mailGame!=SandboxAccess.GameId") &&
                cli.Contains("message.Headers.Add(\"X-Arena-Turn\",current.") &&
                V065Code("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs").Contains("currentTurn,activeCommand?.Load"),
                "An unscoped writer could address the new match.");
            var script=V065Code("src/HumankindLLMBridge/DiplomaticTelegramBus.cs");
            Assert(script.Contains("!senders[0].IsAlive") && script.Contains("!other.IsAlive") &&
                script.Contains("expectedLoad!=load") && script.Contains("SnapshotSyncHook.MatchesLoad(load)") &&
                script.Contains("SnapshotSyncHook.InvalidateCache()"),"Delivery skipped live eligibility, load pin or cache refresh.");
        });
        run("Audit19 Every model and dispatch parser rejects duplicate addresses and nested keys without losing typed lists",()=>{
            var publicLetter=new LlmToolCall{Name="send_message",Id="a",ArgumentsJson=
                """{"empireId":-1,"subject":"Offer","body":"Peace"}"""};
            var finished=new LlmToolCall{Name="end_turn",Id="b",ArgumentsJson="""{"summary":"done"}"""};
            var queue=new LlmToolCall{Name="city_queue",Id="c",ArgumentsJson=
                """{"items":[{"id":"a","pos":[1,2]},{"id":"b","pos":[3,4]}],"front":false}"""};
            Assert(TurnToolCatalog.TryParseArguments(queue.Name,queue.ArgumentsJson,out var parsed) &&
                parsed["items"]=="""[{"id":"a","pos":[1,2]},{"id":"b","pos":[3,4]}]""" && parsed["front"]=="false" &&
                EmpireTurnToolSession.ValidateRoundCalls([publicLetter,queue,finished],out var end,out _)==null && end==finished,
                "A legitimate nested array or explicit broadcast was damaged.");
            foreach(var json in new[]{"[]","null","false","2","{","", """{"empireId":2,"EmpireId":-1,"subject":"Offer","body":"x"}""",
                """{"empireId":2,"empireId":-1,"subject":"Offer","body":"x"}""",
                """{"empireId":2,"empire\u0049d":-1,"subject":"Offer","body":"x"}""",
                """{"empireId":"-01","subject":"Offer","body":"x"}""",
                """{"empireId":-1,"subject":{},"body":"x"}""", """{"empireId":-1,"subject":"Offer","body":[1]}""",
                """{"empireId":-1,"subject":"Offer","body":"x","sender":0}"""})
            {
                var bad=new LlmToolCall{Name="send_message",Id="bad",ArgumentsJson=json};
                Assert(!TurnToolCatalog.TryParseArguments(bad.Name,json,out var rejected) && rejected==null &&
                    EmpireTurnToolSession.ValidateRoundCalls([queue,bad,finished],out var terminal,out _)!=null && terminal==null,
                    "Malformed arguments replaced the destination or authorized end_turn.");
                try {TurnToolCatalog.ParseArgumentsToStringMap(bad.Name,json);throw new InvalidOperationException("Empty fallback.");}
                catch (System.Text.Json.JsonException){}
            }
            foreach(var json in new[]{"""{"items":[{"id":2,"ID":3}]}""","""{"args":{"to":3,"TO":-1}}""",
                """{"x":null}""","""{"cityId":1,"cityId ":2}"""})
                Assert(!TurnToolCatalog.TryParseArguments("city_queue",json,out _),"Nested duplicate or blank value accepted.");
        });
        run("Audit19 Follow-up deduplication survives unrelated traffic and resets for another turn",()=>{
            var v=View(1);var small=new PlayerTelegramHistory(1,2,v.Meta.LoadId);
            small.Deliver(Letter(1,2,"hello"));
            small.Deliver(Letter(2,1,"one"));small.Deliver(Letter(2,-1,"two"));
            Assert(small.Read(new(){2},0).Count==2 && small.SentThisTurn(127,2,"Offer","hello") &&
                !small.SentThisTurn(127,-1,"Offer","hello") && !small.SentThisTurn(128,2,"Offer","hello"),
                "Cached history dictated whether an outgoing duplicate was possible.");
            small.Deliver(Letter(1,2,"hello",128));
            Assert(small.SentThisTurn(128,2,"Offer","hello") && !small.SentThisTurn(127,2,"Offer","hello"),"Wrong turn.");
        });
    }
}
