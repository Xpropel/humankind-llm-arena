namespace HumankindArena.WebDashboard;

internal static class WatchEndpoints
{
    public static void MapWatch(this WebApplication app)
    {
        var readOnly=app.MapGroup("/api/watch");
        readOnly.AddEndpointFilter(async (ctx,next)=>
        {
            var headers=ctx.HttpContext.Response.Headers;
            headers.CacheControl="private, no-store";
            headers["X-Content-Type-Options"]="nosniff";
            headers["Cross-Origin-Resource-Policy"]="same-origin";
            try {return await next(ctx);}
            catch(OperationCanceledException) when (ctx.HttpContext.RequestAborted.IsCancellationRequested)
            {
                throw;
            }
            catch(Exception ex) when(ex is IOException or HttpRequestException or InvalidDataException or
                System.Text.Json.JsonException or OperationCanceledException or FormatException or UnauthorizedAccessException)
            {
                return Results.Json(new{error="This view is unavailable. Choose another record or refresh."},statusCode:409);
            }
        });
        readOnly.MapGet("/status",(WatchLibrary svc)=>Results.Ok(new{service="HumankindArena.WebDashboard",version=ArenaRelease.Current,readOnly=true,diagnostics=svc.GetDiagnostics()}));
        readOnly.MapGet("/catalog",async (WatchLibrary svc,CancellationToken ct)=>
        {
            var live=await svc.LiveAsync(ct);
            return Results.Ok(new{live=live?.Match,render=live?.Mode,minimized=live?.Minimized,
                matches=svc.List().Select(x=>x.Match)});
        });
        readOnly.MapGet("/points",(string source,WatchLibrary svc)=>
        {
            var record=svc.List().FirstOrDefault(a=>a.Match.Id==source);
            return record==null?Results.NotFound():Results.Ok(svc.Points(record).Select(x=>x.Point));
        });
        readOnly.MapGet("/series",(string source,string scope,WatchLibrary svc)=>
        {
            var archive=svc.List().FirstOrDefault(a=>a.Match.Id==source);
            if(archive==null)return Results.NotFound();
            if(!WatchLibrary.Viewer(scope,archive.Match.Count,out int seat))return Results.BadRequest();
            var series=svc.Series(archive,seat);
            return series==null?Results.NotFound():Results.Ok(new{scope,lines=series});
        });
        readOnly.MapGet("/frame",async (string source,string point,string scope,WatchLibrary svc,CancellationToken ct)=>
        {
            WatchFrame? frame;
            if(source.StartsWith("live-",StringComparison.Ordinal))
            {
                var live=await svc.LiveAsync(ct);
                if(live==null || source!=live.Match.Id || point!="now")return Results.Conflict();
                if(!WatchLibrary.Viewer(scope,live.Match.Count,out int seat))return Results.BadRequest();
                frame=await svc.CurrentAsync(live,seat,ct);
            }
            else
            {
                var record=svc.List().FirstOrDefault(a=>a.Match.Id==source);
                if(record==null)return Results.NotFound();
                if(!WatchLibrary.Viewer(scope,record.Match.Count,out int seat))return Results.BadRequest();
                frame=await svc.ArchiveAsync(record,point,seat,ct);
            }
            return frame==null?Results.NotFound():Results.Ok(frame);
        });
    }
}
