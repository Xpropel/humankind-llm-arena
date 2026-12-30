using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunQueryFaultTests(Action<string,Action> run)
    {
        var view=new EmpireCompleteHumanView {Meta=new(){Turn=149,EmpireIndex=2,SandboxFrame=347}};
        ToolProcessOutcome Ok()=>new(true,"visible",new(),view);
        Task<ToolProcessOutcome> Query(string name,Func<Task<ToolProcessOutcome>> handler,CancellationToken ct=default,string? descriptor=null)=>
            EmpireTurnToolSession.ExecuteQueryAsync(new(){Name=name,Id="one"},new(){Name=descriptor??name},view,handler,ct);
        static Task<ToolProcessOutcome> Fail(Exception fault)=>Task.FromException<ToolProcessOutcome>(fault);
        const string privateDetail="private diagnostic data";
        foreach(var (fault,code) in new (Exception,string)[]{
            (new FormatException(privateDetail),"ReadOnlyDataFailure"),(new OverflowException(privateDetail),"ReadOnlyDataFailure"),
            (new JsonException(privateDetail),"ReadOnlyDataFailure"),(new InvalidOperationException(privateDetail),"ReadOnlyProjectionFailure"),
            (new NullReferenceException(privateDetail),"ReadOnlyProjectionFailure"),(new KeyNotFoundException(privateDetail),"ReadOnlyLookupFailure"),
            (new IndexOutOfRangeException(privateDetail),"ReadOnlyLookupFailure"),(new ArgumentException(privateDetail),"ReadOnlyLookupFailure"),
            (new HttpRequestException(privateDetail),"ReadOnlyTransportFailure"),(new TimeoutException(privateDetail),"ReadOnlyTimeout"),
            (new TaskCanceledException(privateDetail),"ReadOnlyTimeout")
        }){
            run("Only the failed query is withheld "+fault.GetType().Name,()=>{
                int n=0;
                var calls=new[]{"map_route","map_hex","map_route","view_panel","view_panel","view_panel","inspect_definition"};
                var group=Task.WhenAll(calls.Select((key,i)=>Query(key,async ()=>{
                    Interlocked.Increment(ref n);
                    await Task.Yield();
                    if(i==4)throw fault;
                    return Ok();
                }))).GetAwaiter().GetResult();
                Assert(group.Length==calls.Length && n==calls.Length,"one pass");
                Assert(group.Where((_,index)=>index!=4).All(r=>r.Succeeded && r.Feedback=="visible"),"neighbors");
                var bad=group[4];
                Assert(!bad.Succeeded && bad.ErrorCode==code && !bad.Feedback.Contains(privateDetail) &&
                    bad.AuditedActions.Count==0 && ReferenceEquals(bad.UpdatedView,view),"individual failure");
            });
        }
        foreach(string name in new[]{"end_turn","move_army","trade_buy","city_queue","save_notes","send_message","send_feedback","bogus"}){
            run("Query handler cannot cover "+name,()=>{
                int called=0;bool rejected=false;
                try{ Query(name,()=>{called++;return Task.FromResult(Ok());}).GetAwaiter().GetResult(); }
                catch(InvalidOperationException){rejected=true;}
                Assert(called==0 && rejected,"mutating or external");
            });
        }
        run("Query descriptor substitution rejected",()=>{
            int calls=0; bool refused=false;
            try{ Query("map_route",()=>{calls++;return Task.FromResult(Ok());},default,"move_army").GetAwaiter().GetResult();}
            catch(InvalidOperationException){refused=true;}
            Assert(refused && calls==0,"unbound");
        });
        foreach(Exception severe in new Exception[]{new IOException(),new InvalidDataException(),new ObjectDisposedException("closed"),
            new OperationCanceledException(),new UnauthorizedAccessException()}){
            run("Preserve hard failure "+severe.GetType().Name,()=>{
                Exception? result=null;
                try{Query("view_panel",()=>Fail(severe)).GetAwaiter().GetResult();}
                catch(Exception e){result=e;}
                Assert(ReferenceEquals(severe,result),"unchanged exception");
            });
        }
        run("Cancellation before query dispatch",()=>{
            int n=0;bool cancelled=false;
            try{Query("inspect_definition",()=>{n++;return Task.FromResult(Ok());},new CancellationToken(true)).GetAwaiter().GetResult();}
            catch(OperationCanceledException){cancelled=true;}
            Assert(cancelled && n==0,"cancelled");
        });
        run("External cancellation during query",()=>{
            using var cancel=new CancellationTokenSource();bool done=false;
            try{Query("map_route",()=>{cancel.Cancel();return Fail(new TaskCanceledException());},cancel.Token).GetAwaiter().GetResult();}
            catch(OperationCanceledException){done=true;}
            Assert(done,"cancel not transformed");
        });
        run("Synchronous lookup throw also recorded",()=>{
            var item=Query("map_hex",()=>throw new KeyNotFoundException(privateDetail)).GetAwaiter().GetResult();
            Assert(!item.Succeeded && item.ErrorCode=="ReadOnlyLookupFailure" && !item.Feedback.Contains(privateDetail),"sync");
        });
    }
}
