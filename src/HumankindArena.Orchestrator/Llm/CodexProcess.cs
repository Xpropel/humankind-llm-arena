using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator.Llm;

internal static partial class CodexSeat
{
    // Only the selected local executable is launched. No prompt files, shell
    // command strings, caller credentials or game server ports are inherited.
    private static readonly string[] AllowedEnvironment=[
        "SYSTEMROOT","WINDIR","PATH","PATHEXT","TMP","TEMP","LOCALAPPDATA","APPDATA","USERPROFILE",
        "SYSTEMDRIVE","PROGRAMDATA","PROGRAMFILES","HOMEDRIVE","HOMEPATH","USERNAME","COMSPEC",
        "USERDOMAIN","PROCESSOR_ARCHITECTURE","ALLUSERSPROFILE","CODEX_HOME","LANG"];
    internal static ProcessStartInfo StartInfo(string exe,string folder)
    {
        Check(Path.IsPathFullyQualified(exe) && Path.GetFileName(exe).Equals("codex.exe",StringComparison.OrdinalIgnoreCase)
            && File.Exists(exe) && Path.IsPathFullyQualified(folder) && !Directory.EnumerateFileSystemEntries(folder).Any(),"CodexLocation");
        var p=new ProcessStartInfo{FileName=exe,WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardError=true,RedirectStandardOutput=true,RedirectStandardInput=true,
            StandardOutputEncoding=new UTF8Encoding(false,true),StandardInputEncoding=new UTF8Encoding(false,true)};
        p.Environment.Clear();
        foreach(var name in AllowedEnvironment)
            if(Environment.GetEnvironmentVariable(name) is {Length:>0} val)p.Environment[name]=val;
        p.ArgumentList.Add("app-server");p.ArgumentList.Add("--stdio");
        foreach(string feature in new[]{"shell_tool","unified_exec","apps","plugins","hooks","computer_use","image_generation",
            "view_image","goals","sleep_tool","tool_suggest","multi_agent","memories","apply_patch_freeform"}){
            p.ArgumentList.Add("--disable");p.ArgumentList.Add(feature);
        }
        p.ArgumentList.Add("-c");p.ArgumentList.Add("web_search=\"disabled\"");
        return p;
    }

    internal static string StartThread(string cwd)=>Json(new{method="thread/start",id=2,@params=new{
        model=Model,cwd,approvalPolicy="never",sandbox="read-only",ephemeral=true,isolatedDynamicTools=true,
        dynamicTools=Array.Empty<object>(),environments=Array.Empty<object>(),allowProviderModelFallback=false,
        experimentalRawEvents=false,developerInstructions=ContractText,baseInstructions=Base,
        config=new{model_reasoning_effort="max",model_context_window=Window,web_search="disabled"}}});
    internal static string StartTurn(string id,string source,Contract contract){
        using var schema=JsonDocument.Parse(contract.Schema);
        return Json(new{method="turn/start",id=3,@params=new{threadId=id,model=Model,effort="max",summary="none",
            input=new[]{new{type="text",text=source,text_elements=Array.Empty<object>()}},outputSchema=schema.RootElement}});
    }
    internal static async Task<Reply> SendAsync(string body,CancellationToken ct,CodexDeadlineProbe? probe=null)
    {
        ct.ThrowIfCancellationRequested();
        Check(body.Length<=InputCharacterLimit,"CodexInputTooLong");
        Check(TryContract(body,out var contract),"CodexNotBound");
        var exe=Environment.GetEnvironmentVariable("ARENA_CODEX_CLI_EXE");
        Check(!string.IsNullOrWhiteSpace(exe),"CodexLocation");
        var folder=Directory.CreateTempSubdirectory("arena-seat-");
        try{
            var info=StartInfo(exe!,folder.FullName);
            probe?.At(CodexDeadlineStage.Image);
            using var image=File.Open(exe!,FileMode.Open,FileAccess.Read,FileShare.Read);
            string imageSha=Convert.ToHexString(await SHA256.HashDataAsync(image,ct));
            if(Environment.GetEnvironmentVariable("ARENA_CODEX_CLI_SHA256") is {Length:>0} pin)
                Check(imageSha==pin,"CodexUpdated");
            using var inputHash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var proc=new Process{StartInfo=info};
            long bytes=0;int lines=0,events=0;long totalChars=0;
            var conversation=new Exchange(body,contract!,folder.FullName);
            var sw=Stopwatch.StartNew();
            probe?.At(CodexDeadlineStage.Launch);
            Check(proc.Start(),"CodexStart");
            try{
                probe?.At(CodexDeadlineStage.Initialize);
                using var scope=ct.Register(()=>Stop(proc));
                var drain=proc.StandardError.BaseStream.CopyToAsync(Stream.Null,ct);
                var pipe=proc.StandardInput.BaseStream;
                async Task Send(string message,bool turn=false){
                    var data=Encoding.UTF8.GetBytes(message+"\n");
                    if(turn)probe?.At(CodexDeadlineStage.WriteTurn);
                    await pipe.WriteAsync(data,ct);await pipe.FlushAsync(ct);
                    if(turn)probe?.At(CodexDeadlineStage.WaitTurn);
                    inputHash.AppendData(data);bytes+=data.Length;lines++;
                }
                async Task Read(bool closing=false){
                    while(true){
                        string? line=await proc.StandardOutput.ReadLineAsync(ct);
                        if(line==null){Check(closing,"CodexShortRead");return;}
                        Check(++events<=262144 && (totalChars+=line.Length)<=134217728,"CodexExcessEvents");
                        bool accepted=conversation.Receive(line,sw.Elapsed.TotalMilliseconds);
                        if(!closing && probe!=null)conversation.ObserveDeadline(probe);
                        if(accepted){
                            Check(!closing,"CodexLateResult");return;
                        }
                    }
                }
                await Send(Json(new{method="initialize",id=1,@params=new{
                    clientInfo=new{name="arena_local_seat",title="Arena game seat",version="1.0.0"},
                    capabilities=new{experimentalApi=true}}}));
                await Read();
                probe?.At(CodexDeadlineStage.StartThread);
                await Send(Json(new{method="initialized",@params=new{}}));
                await Send(StartThread(folder.FullName));await Read();
                await Send(StartTurn(conversation.ThreadId,body,contract!),turn:true);
                await Read();
                probe?.At(CodexDeadlineStage.WaitEvents);
                await Read();
                probe?.At(CodexDeadlineStage.CloseInput);
                proc.StandardInput.Close();
                using var close=CancellationTokenSource.CreateLinkedTokenSource(ct);
                close.CancelAfter(TimeSpan.FromSeconds(20));
                using var lifetime=close.Token.Register(()=>Stop(proc));
                try{
                    probe?.At(CodexDeadlineStage.DrainOutput);
                    await Read(true).WaitAsync(close.Token);
                    probe?.At(CodexDeadlineStage.WaitExit);
                    await proc.WaitForExitAsync(close.Token);
                    probe?.Exited();
                    probe?.At(CodexDeadlineStage.DrainError);
                    await drain.WaitAsync(close.Token);
                    close.Token.ThrowIfCancellationRequested();
                }catch(OperationCanceledException){
                    if(close.IsCancellationRequested && !ct.IsCancellationRequested)probe?.CloseOnly();
                    throw;
                }
                probe?.At(CodexDeadlineStage.VerifyExit);
                var reply=conversation.Finish(proc.ExitCode,imageSha,Convert.ToHexString(inputHash.GetHashAndReset()),bytes,lines);
                probe?.At(CodexDeadlineStage.Return);
                return reply;
            }
            finally{Stop(proc,probe);}
        }
        finally{
            // Remove only our own empty temporary directory.
            try{folder.Delete(false);}
            catch(Exception e) when (e is IOException or UnauthorizedAccessException){
                Trace.TraceWarning("CodexSeat temporary directory retained ({0}).",e.GetType().Name);
            }
        }
    }
    static void Stop(Process p,CodexDeadlineProbe? probe=null){
        try{if(!p.HasExited)p.Kill(entireProcessTree:true);else probe?.Exited();}
        catch(InvalidOperationException){Trace.TraceInformation("CodexSeat process ended during close.");}
        catch(System.ComponentModel.Win32Exception e){Trace.TraceWarning("CodexSeat process close failed ({0}).",e.NativeErrorCode);}
    }
}
