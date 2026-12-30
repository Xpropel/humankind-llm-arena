using System.Text.Json;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void ControlAudit19Tests(Action<string,Action> run)
    {
        RunReplyLatency11Tests(run);
        RunEliminationGuardTests(run);
        RunResolvedReadyOrderTests(run);
        RunCombatWaitEvidenceTests(run);
        run("Returned tools bind exact provider arguments without adding prompt text to the receipt",()=>
        {
            var call=new LlmToolCall {Id="shared",Name="end_turn",ArgumentsJson="""{"summary":"ok"}"""};
            var result=new LlmStreamCallResult {ToolCalls=[call]};
            string Digest()=>ProviderToolReceipt.Digests(result).Single();
            string initial=Digest();
            Assert(initial=="36858DDCFFE539C18B504D12CC5C9D350A4BCEC1D36E3CF9BE78AD796D32E759","Offline digest mismatch.");
            call.ArgumentsJson+=" ";Assert(initial!=Digest(),"Changed arguments preserved the original digest.");
            var before=Digest();call.Name="other";Assert(before!=Digest(),"Different tool label.");
            before=Digest();call.Id="other";Assert(before!=Digest(),"Different response id.");
        });
        run("A manual player turn requires an installed wait hook and the current live input reservation",()=>
        {
            var b=new TurnBarrierStatusDto {BarrierEnabled=true,Config=new(){Enabled=true,RequireManualBattles=true,
                EnableTacticalBattles=true,AutoDelegateActiveBattlesOnEndTurn=false}};
            bool Ok()=>PlayerControlAudit.CurrentManualControl(b);
            Assert(!Ok(),"Missing wait hook.");
            b.ManualBattleWait=new(){HookBound=false,Enabled=true};Assert(!Ok(),"Unbound hook.");
            b.ManualBattleWait.HookBound=true;Assert(Ok(),"Active and bound manual control.");
            b.ManualBattleWait.Enabled=false;Assert(!Ok(),"Inactive load.");
            b.ManualBattleWait.Enabled=true;b.Config.AutoDelegateActiveBattlesOnEndTurn=true;Assert(!Ok(),"Delegated control.");
        });
        run("Player turn evidence binds the actual loading session, living seats and AI settings",()=>{
            var players=new Dictionary<int,EmpireCompleteHumanView>{{0,FieldView(0)},{2,FieldView(2)}};
            var meta=players[0].Meta;
            var g=new GameOverviewDto{GameId=meta.GameId,LoadId=meta.LoadId,IsInGame=true,CapturedAtUtc=meta.CapturedAtUtc,
                WorldWidth=meta.WorldWidth,WorldHeight=meta.WorldHeight,NumberOfMajorEmpires=3,SandboxFrame=meta.SandboxFrame,
                Turn=meta.Turn,MajorEmpires=[new(){EmpireIndex=0,IsAlive=true},new(){EmpireIndex=1},new(){EmpireIndex=2,IsAlive=true}],
                Spectator=new(){AllAiAutoPlay=true}};
            foreach(var player in players.Values)
            {
                player.Meta.CapturedAtUtc=g.CapturedAtUtc;player.Meta.IsAlive=true;
                player.Meta.NumberOfMajorEmpires=3;player.Meta.WorldSeed=null;
            }
            var b=new TurnBarrierStatusDto{GameId=g.GameId,LoadId=g.LoadId,SandboxFrame=g.SandboxFrame,
                BarrierEnabled=true,Turn=g.Turn,Config=new(){Enabled=true,HoldTurnUntilLlmReady=true,
                    LlmControlledEmpireIndices=[0,1,2],SuppressNativeAiBrainOnLlmEmpires=true,EnableTacticalBattles=true}};
            foreach(var e in g.MajorEmpires)b.Empires.Add(new(){EmpireIndex=e.EmpireIndex,IsAlive=e.IsAlive,IsLlmControlled=true});
            bool Check()
            {
                try {PlayerControlAudit.Validate(g,b,players,[0,1,2],new());return true;}
                catch(InvalidDataException){return false;}
            }
            Assert(Check(),"Eliminated player blocked the living seats.");
            string Stamp()=>JsonSerializer.Serialize(PlayerControlAudit.HashViews(players));
            string old=Stamp();players[0].Meta.Turn++;
            Assert(!Check() && old!=Stamp(),"Unrelated or changed player input.");players[0].Meta.Turn--;
            b.LoadId="different";Assert(!Check(),"Stale reload.");b.LoadId=g.LoadId;
            b.SandboxFrame--;Assert(!Check(),"Stale authorization.");b.SandboxFrame++;
            b.Config.SuppressNativeAiBrainOnLlmEmpires=false;Assert(!Check(),"Native player interference.");
            b.Config.SuppressNativeAiBrainOnLlmEmpires=true;b.Config.AutoDelegateActiveBattlesOnEndTurn=true;
            Assert(!Check(),"Delegation without a choice.");b.Config.AutoDelegateActiveBattlesOnEndTurn=false;
            b.Empires[1].IsAlive=true;Assert(!Check(),"Missing living player.");b.Empires[1].IsAlive=false;
            b.Empires[0].IsLlmControlled=false;Assert(!Check(),"Native player treated as an LLM.");
            b.Empires[0].IsLlmControlled=true;players[2].Meta.WorldSeed=0;Assert(!Check(),"World seed in player data.");
        });
    }
}
