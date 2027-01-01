using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// The movement range is a source of candidate cells. A specific move
// needs its own player cursor. Never issue orders or examine hidden targets.
internal static class LiveBattleMoves
{
    internal static bool Actor(EmpireCompleteHumanView v,int seat,int turn,ulong battle,ulong who) =>
        HumankindArena.CliHost.BattleMoveInspection.Actor(v,seat,turn,battle,who);

    // Both selectors start with a range read. No destination cursor has run at this point.
    internal static string UnconfirmedRange(ulong? battle)
    {
        string roster=battle is ulong id ? FormattableString.Invariant($"battle:{id}:roster") : "the military panel";
        return "No current movement range confirmed. No destination checked. "+
            $"Do not infer a blocker or repeat this range on this frame. Check {roster}.";
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view,int seat,int turn,
        string[] parts,string? page,Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>>? inspect,
        CancellationToken ct,Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>>? batch)
    {
        const string unavailable="BattleCellUnavailable";
        ToolProcessOutcome Fail(string detail,string code=unavailable)=>
            new(false,$"ERROR [{code}] {detail} No order sent.",new(),view,code,"military");
        if(parts is not {Length:5} || !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) ||
            !parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) ||
            !parts[4].Equals("moves",StringComparison.OrdinalIgnoreCase) || inspect==null ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ulong battle) ||
            !ulong.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out ulong who) ||
            !Actor(view,seat,turn,battle,who) || TacticalRules.Select(view,battle,who,-1,"inspect") is not {} range)
            return Fail("Use a current deployed, movable unit during your own round. Refresh the battle roster. No preview requested.");
        int width=view.Meta.WorldWidth,frame=view.Meta.SandboxFrame;
        var observation=view.Meta.SeatObservationSequence;
        var stamp=view.Meta.CapturedAtUtc;int height=view.Meta.WorldHeight;
        const int size=LiveBattleChoices.Size;
        if(!int.TryParse(page?.Trim()??"1",NumberStyles.None,CultureInfo.InvariantCulture,out int index) ||
            index<1 || index>1+((long)width*view.Meta.WorldHeight-1)/size)
            return Fail("Choose a positive page in this map. No preview requested.","InvalidPage");
        var snapshot=TacticalRules.Select(view,battle,who,-1,"inspect");
        bool StillCurrent()=>view.Meta.SandboxFrame==frame && observation==view.Meta.SeatObservationSequence &&
            stamp==view.Meta.CapturedAtUtc && view.Meta.WorldWidth==width && view.Meta.WorldHeight==height &&
            Actor(view,seat,turn,battle,who) && TacticalRules.Same(snapshot,TacticalRules.Select(view,battle,who,-1,"inspect"));
        ct.ThrowIfCancellationRequested();
        var cursor=await inspect(range,ct);
        ct.ThrowIfCancellationRequested();
        bool bound=StillCurrent() && TacticalRules.Same(snapshot,range);
        if(!bound || cursor==null || cursor.SandboxFrame!=frame ||
            !TacticalRules.SafeAnswer(view,range,cursor))
            return Fail(UnconfirmedRange(bound ? battle : null));
        var options=new List<int>();
        foreach(int cell in cursor.Reachable){
            var q=TacticalRules.Select(view,battle,who,cell,TacticalRules.Move);
            if(q is {Target:"open"} && TacticalRules.Same(q,TacticalRules.Select(view,battle,who,cell,"inspect")))
                options.Add(cell);
        }
        if(options.Count==0)return Fail("No visible open movement candidate returned. Check the unit roster before another selection.");
        int pages=1+(options.Count-1)/size;
        if(index>pages)return Fail($"Current movement pages 1–{pages}. No single-cell check made.","InvalidPage");
        var cells=options.Skip((index-1)*size).Take(size).ToArray();
        var requests=cells.Select(t=>TacticalRules.Select(view,battle,who,t,"inspect")).ToArray();
        if(requests.Any(q=>q is not {Target:"open"}))return Fail("The selection changed. Refresh your unit.");
        var answers=await LiveBattleChoices.InspectPageAsync(requests,inspect,ct,batch);
        ct.ThrowIfCancellationRequested();
        if(!StillCurrent())return Fail("The unit, phase or frame changed. Inspect the current unit again.");
        string At(int pos)=>$"({pos%width},{pos/width})";
        var text=new StringBuilder($"Battle {battle} | E{seat} T{turn} F{frame} round {range.Round} | own battleUnitId={who} at {At(range.From)} | movement page {index}/{pages}\n");
        int confirmed=0;
        for(int i=0;i<cells.Length;i++){
            var q=TacticalRules.Select(view,battle,who,cells[i],TacticalRules.Move);var a=answers[i];
            if(q is {Target:"open"} && TacticalRules.Same(requests[i],q) &&
                a is {Action:TacticalRules.Move,Forecast:null} && a.SandboxFrame==frame &&
                TacticalRules.SafeAnswer(view,q,a)){
                text.AppendLine($"{At(cells[i])} move_unit | path {string.Join(" → ",a.Path.Select(At))}");
                confirmed++;
            }else text.AppendLine($"{At(cells[i])} unconfirmed");
        }
        if(index<pages)text.AppendLine($"More candidates with page={index+1}.");
        text.Append($"Confirmed moves {confirmed}/{cells.Length} on this page. Never infer a blocker from an unconfirmed cell. ");
        text.Append($"Do not retry unconfirmed cells on this frame. Refresh battle:{battle}:roster after changes. Read only.");
        if(confirmed==0)return Fail($"No current move confirmed. (reason=no_usable_cursor) {text}");
        return new(true,text.Append(" No order sent.").ToString(),new(),view,TargetKey:"military");
    }
}
