using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Own, bounded, historical observation only. Keep no command, target, battle or
// formation ID, position, free text, enemy data, or current-action recommendation.
internal sealed record OwnWakeMove(Guid Receipt,long Sequence,string Game,string Load,string Version,
    int Seat,ulong Empire,int Turn,int Start,int End,long Observation,DateTimeOffset Captured,
    int Width,int Height,bool Wrap,int Majors,decimal Before,decimal After)
{
    internal CounterAtMove? Counter {get;init;}
    internal const string Header="[Earlier own action T";
    internal string Line=>FormattableString.Invariant(
        $"{Header}{Turn} E{Seat} F{End}] Your move_attack was recorded. Your unit had {Before*100:G29}% HP at F{Start} and {After*100:G29}% at F{End}. Historical only. No action requested.");

    internal bool Next(EmpireCompleteHumanView? view,int seat,int turn)=>
        seat==Seat && (long)Turn+1==turn && view?.Meta is {IsAlive:true,WorldSeed:null} m &&
        m.EmpireIndex==Seat && m.Turn==turn && m.EmpireGuid==Empire && m.NumberOfMajorEmpires==Majors &&
        m.GameId==Game && m.LoadId==Load && m.BridgeVersion==Version && m.WorldWidth==Width &&
        m.WorldHeight==Height && m.WorldWrap==Wrap && m.SandboxFrame>End && m.CapturedAtUtc>Captured &&
        m.SeatObservationSequence>Observation && view.UnavailableSections is {Count:0};
}

// A single offer at the next ordinary opening. Nothing on disk can populate this
// cache. No acknowledgement or score is earned by formatting or consuming a line.
internal sealed class OwnWakeMoveHistory
{
    private sealed record Slot(OwnWakeMove Value,bool Closed);
    private readonly Dictionary<int,Slot> items=[];
    internal void Keep(OwnWakeMove note)
    {
        lock(items){
            if(items.TryGetValue(note.Seat,out var previous)){
                var old=previous.Value;
                if(note.Receipt==old.Receipt || note.Sequence<=old.Sequence || note.Turn<old.Turn)return;
                if(note.Turn==old.Turn){
                    // More than one eligible episode would make an anonymous summary ambiguous.
                    items[note.Seat]=new(note,true);
                    return;
                }
            }
            items[note.Seat]=new(note,false);
        }
    }
    internal string? Take(EmpireCompleteHumanView? view,int seat,int turn)=>Opening(view,seat,turn,false);
    internal string? Opening(EmpireCompleteHumanView? view,int seat,int turn,bool allowCounter)
    {
        lock(items){
            if(!items.TryGetValue(seat,out var item) || item.Closed)return null;
            if(!item.Value.Next(view,seat,turn)){
                if(turn>item.Value.Turn && item.Value.Counter!=null)
                    items[seat]=item with{Value=item.Value with{Counter=null}};
                return null;
            }
            items[seat]=item with{Closed=true};
            if(allowCounter && item.Value.Counter is {} c && view?.Meta?.IsReady==false &&
               SignedLevelReceipt.Read(view,c.Peer)!=null)
                return c.Line(item.Value)+"\n\n"+item.Value.Line;
            return item.Value.Line;
        }
    }
}
