using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// A response-only session can close directly after the last obligation is
// resolved. Only receipts unsent when that session closed cross into a later
// session. There is no independent order dispatch or game state mutation here.
internal sealed class WakeToolReceipts(SignedLevelHistory agreements,RoundExitHistory battles,int seat,int turn)
{
    private SignedLevelReceipt[] prior=[];
    private readonly List<SignedLevelReceipt> atExit=[];
    private RoundExitReceipt? lastRound;
    private RoundExitReceipt? roundAtExit;
    private OwnWakeMove? moveAtExit;
    private int battleCalls;
    private int diplomaticReplies;
    private ReturnedCounter? pendingCounter;
    private ReturnedCounter? openingCounter;
    private OwnWakeCounter? firstCounter;
    private CounterAtMove? jointCounter;
    private int observed;

    internal string? BattleId=>lastRound?.SourceReceipt;
    internal string[]? AgreementIds=>openingCounter!=null?[openingCounter.Id]:SignedLevelHistory.SourceIds(prior);
    internal SignedLevelReceipt? OnlyWakeSignature=>observed==1 && atExit is [var item] ? item : null;
    internal SignedLevelReceipt? OnlyOpeningSignature=>lastRound==null && openingCounter==null && prior is [var item] ? item : null;

    internal string Append(string prompt,EmpireCompleteHumanView view,bool normalOpening=false)
    {
        if(normalOpening && !prompt.Contains(OwnWakeMove.Header,StringComparison.Ordinal) &&
           battles.OwnMoves.Opening(view,seat,turn,
               !prompt.Contains(OwnWakeCounter.Header,StringComparison.OrdinalIgnoreCase) &&
               !prompt.Contains("[Earlier agreement result",StringComparison.OrdinalIgnoreCase) &&
               !prompt.Contains("[Earlier battle result",StringComparison.OrdinalIgnoreCase) &&
               !prompt.Contains("[Earlier queue result",StringComparison.OrdinalIgnoreCase)) is {} history)prompt+="\n"+history+"\n";
        prior=agreements.For(view,seat,turn);
        foreach(var receipt in prior)prompt+="\n"+receipt.HistoricalLine+"\n";
        lastRound=battles.For(view,seat,turn);
        if(lastRound!=null)prompt+="\n"+lastRound.HistoricalLine+"\n";
        openingCounter=null;
        if(normalOpening && agreements.Returned.Take(view,seat,turn) is {} item &&
            prior.Length==0 && lastRound==null && !prompt.Contains(OwnWakeMove.Header,StringComparison.Ordinal) &&
            !prompt.Contains("[Earlier agreement result",StringComparison.OrdinalIgnoreCase) &&
            !prompt.Contains("[Earlier battle result",StringComparison.OrdinalIgnoreCase) &&
            !prompt.Contains("[Earlier queue result",StringComparison.OrdinalIgnoreCase) &&
            !prompt.Contains(item.Id,StringComparison.OrdinalIgnoreCase)){
            prompt+="\n"+item.HistoricalLine+"\n";
            openingCounter=item;
        }
        return prompt;
    }

    // A one- or two-call limit can add a notice to the initial user message.
    // Move only that appended notice before the receipt suffix prepared by the host.
    internal static void KeepReceiptTail(List<LlmChatMessage> messages,string original,int offset,int round,int limit)
    {
        if(round!=1 || limit is not (1 or 2) || offset<0 || offset>=original.Length ||
            messages is not [_,{Role:"user",Content:{} amended}] || amended==original)return;
        var prefix=original.TrimEnd();
        if(offset>=prefix.Length || original[offset]!='\n' || !amended.StartsWith(prefix,StringComparison.Ordinal) ||
            !amended[prefix.Length..].StartsWith($"\n\n[RoundCapNotice:1/{limit}]\n",StringComparison.Ordinal))return;
        messages[1].Content=original[..offset]+amended[prefix.Length..]+prefix[offset..];
    }

    internal void Delivered()
    {
        agreements.Delivered(prior);
        prior=[];
        atExit.Clear();
        openingCounter=pendingCounter=null;
        diplomaticReplies=0;
        observed=0;
        firstCounter=null;
        jointCounter=null;
        battles.Delivered(lastRound);
        lastRound=null;
        roundAtExit=null;
        moveAtExit=null;
        battleCalls=0;
    }

    internal void Observe(string? tool,string? receipt,EmpireCompleteHumanView? input,ToolProcessOutcome outcome,bool manual,
        string? callId=null,long sequence=0)
    {
        observed++;
        if(observed==1 && tool=="diplomacy" && manual)
            firstCounter=OwnWakeCounter.Capture(receipt,callId,sequence,seat,turn,input,outcome);
        if(tool=="diplomacy")
            pendingCounter=++diplomaticReplies==1 && sequence>0
                ?ReturnedCounter.Capture(receipt,callId,seat,turn,input,outcome):null;
        if(tool=="diplomacy" && SignedLevelReceipt.Capture(receipt,seat,turn,input,outcome) is {} signed)
            atExit.Add(signed);
        if(tool=="battle_command" && manual)
        {
            roundAtExit=SimulationOrderToolHandler.WakeEndRound(receipt,seat,turn,input,outcome)??roundAtExit;
            moveAtExit=++battleCalls==1
                ?SimulationOrderToolHandler.WakeMove(receipt,callId,sequence,seat,turn,input,outcome):null;
            if(observed==2 && moveAtExit!=null)
                jointCounter=firstCounter?.Pair(moveAtExit,callId,input);
        }
    }

    internal void KeepUndelivered(bool allowMove=false)
    {
        if(allowMove && atExit.Count==0 && battleCalls==0 && roundAtExit==null && pendingCounter!=null)
            agreements.Returned.Keep(pendingCounter);
        agreements.Keep(atExit);
        battles.Keep(roundAtExit);
        if(allowMove && battleCalls==1 && roundAtExit==null && moveAtExit!=null){
            if(observed==2 && diplomaticReplies==1 && atExit.Count==0 && pendingCounter==null && jointCounter!=null)
                moveAtExit=moveAtExit with{Counter=jointCounter};
            battles.OwnMoves.Keep(moveAtExit);
        }
    }
}
