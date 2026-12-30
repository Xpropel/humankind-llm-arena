using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTelegramProvenanceTests(Action<string,Action> run)
    {
        static DiplomaticTelegramDto Letter(long id,int turn=8)=>new(){
            TelegramId=id,Turn=turn,SenderEmpireIndex=0,RecipientEmpireIndex=1,
            Subject="fixture",Message="fixture",CreatedAtUtc=DateTimeOffset.UnixEpoch};
        static TelegramFeedDto Feed()=>new(){
            GameId="g",LoadId="l",Audience="Observer",TotalCount=2,Turn=8,SinceTurn=7,
            NumberOfMajorEmpires=4,Telegrams=[Letter(1,7),Letter(2)]};
        static void Refused(Action probe)
        {
            try{probe();}catch(Exception e)when(e is InvalidDataException or JsonException){return;}
            throw new Exception("A mismatched message was accepted.");
        }
        run("Telegram provenance. An observer receipt cannot come from another game, load or player mailbox",()=>{
            static void Check(TelegramFeedDto f)=>TelegramWire.RequireObserver(f,"g","l",8,7,4);
            var crossing=Feed();crossing.Turn=9;Check(crossing);
            foreach(var mutate in new Action<TelegramFeedDto>[]{
                x=>x.GameId="new",x=>x.LoadId="new",x=>x.Audience="Mailbox",x=>x.ViewerEmpireIndex=0,
                x=>x.SinceTurn=6,x=>x.Turn=7,x=>x.Turn=10,x=>x.NumberOfMajorEmpires=1,x=>x.TotalCount=1,
                x=>x.Telegrams[0].MailboxEmpireIndex=0,x=>x.Telegrams[0].MailboxLoadId="l",
                x=>x.Telegrams[0].SenderEmpireIndex=-1,x=>x.Telegrams[0].SenderEmpireIndex=1,
                x=>x.Telegrams[0].RecipientEmpireIndex=4,x=>x.Telegrams[0].RecipientEmpireIndex=-1,
                x=>x.Telegrams[0].IsPublicBroadcast=true,x=>x.Telegrams[0].Turn=6,
                x=>x.Telegrams[1].TelegramId=1,x=>x.Telegrams[1].TelegramId=3,x=>x.Telegrams[1].Turn=9,
                x=>x.Telegrams[0].Turn=8,x=>x.Telegrams[0].CreatedAtUtc=default})
            {
                var f=Feed();mutate(f);
                if (f.Telegrams[0].Turn==8) f.Telegrams[1].Turn=7;
                Refused(()=>Check(f));
            }
            var raw=JsonSerializer.Serialize(Feed());
            Check(TelegramWire.ReadFeed(raw));
            Refused(()=>TelegramWire.ReadFeed(raw.Replace("\"SenderEmpireIndex\":0,","")));
            Refused(()=>TelegramWire.ReadFeed(raw.Replace("\"SenderEmpireIndex\":0",
                "\"senderEmpireIndex\":1,\"SenderEmpireIndex\":0")));
            Refused(()=>TelegramWire.ReadFeed(raw.Replace("\"LoadId\":\"l\"","\"loadId\":\"other\",\"LoadId\":\"l\"")));
        });
        run("Telegram provenance. An explicit mailbox selector cannot receive the observer sequence or a private letter for others",()=>{
            var feed=Feed();
            void Check()=>TelegramWire.RequireMailbox(feed,"g","l",8,7,4,0);
            Refused(Check);
            feed.Audience="Mailbox";feed.ViewerEmpireIndex=0;
            Refused(Check);
            foreach(var t in feed.Telegrams){t.MailboxEmpireIndex=0;t.MailboxLoadId="l";}
            feed.Telegrams[1].TelegramId=long.MaxValue;
            Check();
            Refused(()=>TelegramWire.RequireObserver(feed,"g","l",8,7,4));
            Refused(()=>TelegramWire.RequireMailbox(feed,"g","old",8,7,4,0));
            Refused(()=>TelegramWire.RequireMailbox(feed,"g","l",8,7,4,1));
            feed.Telegrams[1].SenderEmpireIndex=2;Refused(Check);
            feed.Telegrams[1].RecipientEmpireIndex=-1;feed.Telegrams[1].IsPublicBroadcast=true;
            Check();
            feed.Telegrams[1].MailboxLoadId="x";Refused(Check);
        });
        run("Telegram provenance. A stale message cannot rewind the sender or be rendered from a duplicate sequence",()=>{
            var view=FieldView(1);
            view.Meta.BridgeVersion="0.6.19";view.Meta.LoadId="l";view.Meta.Turn=8;view.Meta.NumberOfMajorEmpires=4;
            view.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsAlive=true}];
            view.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=0,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState="Peace"}];
            var box=new PlayerTelegramHistory(1,4,"l");
            box.Deliver(Letter(301,7));box.Deliver(Letter(411,8));
            Assert(box.Deliver(Letter(537,6))==null,"The mailbox rewound.");
            var rows=view.IncomingTelegrams=box.Read([0],0);
            Assert(DiplomaticMailbox.Scoped(view)&&rows.Select(x=>x.TelegramId).SequenceEqual(new long[]{1,2}),
                "Local mailbox lost seat zero or copied the observer sequence.");
            bool Hidden()=>!DiplomaticMailbox.Scoped(view) &&
                !DiplomaticMailbox.Render(view,"private",false).Contains("fixture");
            rows[1].TelegramId=1;Assert(Hidden(),"Duplicate sequence was printed.");
            rows[1].TelegramId=5;Assert(DiplomaticMailbox.Scoped(view),"Filtering may leave gaps.");
            rows[1].Turn=6;Assert(Hidden(),"A prior turn appeared after a later one.");
        });
        run("Telegram provenance. Retry is idempotent and a changed or truncated journal never reopens as a fresh mailbox",()=>{
            var tmp=Directory.CreateTempSubdirectory("bound-observer-");
            try
            {
                var cfg=new ArenaMatchConfig{RunsOutputDirectory=tmp.FullName};
                var recorder=new MatchTelemetryRecorder(cfg);
                recorder.UpdateGameMetadata(new(){GameId="g",LoadId="l",NumberOfMajorEmpires=4,Turn=8});
                recorder.RecordNewTelegrams(Feed(),8);recorder.RecordNewTelegrams(Feed(),8);
                var path=Path.Combine(recorder.RunDirectory,"diplomacy_telegrams.jsonl");
                var original=File.ReadAllText(path);
                Assert(File.ReadAllLines(path).Length==2,"Retry was recorded twice.");
                var resumed=new MatchTelemetryRecorder(cfg,resumeRunDirectory:recorder.RunDirectory);
                var changed=Feed();changed.Telegrams[1].Message="different";
                Refused(()=>resumed.RecordNewTelegrams(changed,8));
                Assert(File.ReadAllText(path)==original,"Rejected batch changed the journal.");
                foreach(var bad in new[]{original.TrimEnd(),original+"{\n",original.Replace("\"LoadId\":\"l\"","\"LoadId\":\"other\""),""})
                {
                    File.WriteAllText(path,bad);
                    Refused(()=>_ = new MatchTelemetryRecorder(cfg,resumeRunDirectory:recorder.RunDirectory));
                }
            }
            finally{tmp.Delete(true);}
        });
    }
}
