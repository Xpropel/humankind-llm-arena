using System.IO.Compression;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunNativeJourneyTests(Action<string,Action> Run)
    {
        Run("Native replay separates phases and rejects wrong loads, incomplete seats and altered battle digests",()=>
        {
            string root=Directory.CreateTempSubdirectory("arena-replay-").FullName;
            try
            {
                string id=Guid.NewGuid().ToString("N");
                var rows=Enumerable.Range(0,4).ToDictionary(i=>i,i=>FieldView(i));
                var header=new {Schema=1,Mode="NativeObservation",PreparationId=id,SeatCount=4,SourceTurn=127,TargetTurn=127};
                string startHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(header)));
                var end=new {Schema=1,PreparationId=id,GameId="unit-test",LoadId="current",SourceTurn=127,RequestedTurn=127,StartSha256=startHash,
                    LastTurn=127,ReachedBarrier=true,Frames=new Dictionary<int,int>{{127,332}},AdditionalFrames=1};
                File.WriteAllText(Path.Combine(root,"recording.json"),JsonSerializer.Serialize(header));
                File.WriteAllText(Path.Combine(root,"journey.json"),JsonSerializer.Serialize(end));
                byte[] Note(int frame,string load,string? battle=null) => JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Schema=1, Mode="NativeObservation",PreparationId=id,GameId=end.GameId,LoadId=load,NumberOfMajorEmpires=4,
                    Turn=127,SandboxFrame=frame,PluginVersion="0.6.17",FingerprintVersion=OpeningDecisions.Version,
                    AdditionalFrame=frame!=332,ObservedDigest=ScenarioPlan.Fingerprint(rows),ArchiveSeatSha256=OpeningArchive.SeatHashes(rows),BattleDigest=battle
                });
                var note=Note(332,"current");
                OpeningArchive.PublishFiles(root,127,rows,"observation.json",note);
                foreach (var r in rows.Values) r.Meta.SandboxFrame=335;
                OpeningArchive.PublishFiles(root,127,rows,"observation.json",Note(335,"current"),335);
                Assert(NativeReplay.Inputs(root,false,default).Count()==4 && NativeReplay.Inputs(root,true,default).Count()==4,
                    "Phase and turn samples were merged.");
                bool Denied()
                {
                    try { _=NativeReplay.Inputs(root,false,default).ToList(); return false; }
                    catch (InvalidDataException) { return true; }
                }
                string origin=Path.Combine(root,"recording.json");
                File.AppendAllText(origin," ");
                Assert(Denied(),"Changed opening marker was accepted.");
                File.WriteAllText(origin,JsonSerializer.Serialize(header));
                string path=Path.Combine(root,"turns","turn_0127","observation.json");
                foreach(var r in rows.Values) r.Meta.SandboxFrame=332;
                File.WriteAllBytes(path,Note(332,"another")); Assert(Denied(),"Wrong load accepted.");
                File.WriteAllBytes(path,Note(332,"current","bad")); Assert(Denied(),"Changed battle digest accepted.");
                File.WriteAllBytes(path,note);
                Directory.Move(Path.Combine(root,"turns","turn_0127","empire_2"),Path.Combine(root,"quarantine"));
                Assert(Denied(),"Missing seat accepted.");
            }
            finally { Directory.Delete(root,true); }
        });
        Run("Native recording excludes previous games, quick saves, multiplayer, duplicates and incomplete saves",()=>
        {
            string root=Directory.CreateTempSubdirectory("arena-journey-").FullName;
            try
            {
                string input=Directory.CreateDirectory(Path.Combine(root,"active")).FullName;
                string output=Path.Combine(root,"journey");
                string Dest(string title)=>Path.Combine(output,"saves",title+".ctr");
                string Make(string title,int turn,bool solo=true,bool complete=true)
                {
                    string path=Path.Combine(input,title+".ctr");
                    using var container=ZipFile.Open(path,ZipArchiveMode.Create);
                    void FileOf(string entry,string body)
                    {
                        using var file=new StreamWriter(container.CreateEntry(entry).Open());
                        file.Write(body);
                    }
                    FileOf("Meta.xml",$"<Root><Key>GameSaveMetadata::Title</Key><Value>{title}</Value><Key>GameSaveMetadata::Turn</Key><Value>{turn}</Value><Key>GameSaveMetadata::IsSoloSave</Key><Value>{solo}</Value></Root>");
                    FileOf("Sandbox.bin","fixture");
                    FileOf("SaveDescriptor.bin","fixture");
                    if (complete)FileOf("AI.bin","fixture");
                    return path;
                }
                string old=Make("auto-save 100",302);
                var id=Guid.NewGuid().ToString("N");
                var r=new NativeJourney(output,input,new ScenarioPlan{SeatCount=4,SourceTurn=300,TargetTurn=302},id);
                var quick=Make("quick-save",301);
                Make("auto-save 101",300);
                Make("auto-save 102",301,false);
                string writing=Make("auto-save 103",301,true,false);
                var real=Make("auto-save 104",302);
                Make("auto-save 105",303);
                r.CollectSaves(301);
                Assert(!Directory.EnumerateFiles(Path.Combine(output,"saves")).Any(),"A stale, incomplete or future checkpoint was included.");
                File.Delete(writing);
                Make("auto-save 103",301);Make("auto-save 106",302);
                r.CollectSaves(302);
                Assert(File.Exists(Dest("auto-save 103")) && File.ReadAllBytes(real).SequenceEqual(File.ReadAllBytes(Dest("auto-save 104"))) &&
                    File.Exists(quick) && File.Exists(old) && Directory.EnumerateFiles(Path.Combine(output,"saves")).Count()==2,
                    "Expected verified copies and no modification to active saves.");
                bool protectedRoot=false;
                try {NativeJourney.Check(output);}catch(IOException){protectedRoot=true;}
                Assert(protectedRoot,"Existing recording overwrite.");
                r.Finish(false);
                using var info=JsonDocument.Parse(File.ReadAllText(Path.Combine(output,"journey.json")));
                Assert(!info.RootElement.GetProperty("ReachedBarrier").GetBoolean() &&
                    info.RootElement.GetProperty("Checkpoints").EnumerateObject().Count()==2,"An unfinished observation was marked ready.");
            }
            finally {Directory.Delete(root,true);}
        });
    }
}
