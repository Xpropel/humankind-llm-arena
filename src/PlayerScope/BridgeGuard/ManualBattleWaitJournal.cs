#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Operator diagnostics only. These counters are never used to decide
    // whether to wait. Missing input or a lost binding cannot sustain a window.
    public sealed class ManualBattleWaitJournal
    {
        private readonly object gate=new object();
        private readonly ManualBattleWaitStatusDto tally=new ManualBattleWaitStatusDto();

        private void Close()
        {
            if (tally.WaitingAtLastCheck==true)
            {
                tally.Released++;
                tally.WaitingAtLastCheck=false;
            }
        }

        public void Observe(int turn,bool waited,bool readFailure)
        {
            if (turn<0)return;
            lock (gate)
            {
                if (turn<tally.LastCheckedTurn)return;
                if (turn!=tally.LastCheckedTurn || !waited)Close();
                tally.Checks++;
                if (readFailure)tally.ReadFailures++;
                if (waited)
                {
                    tally.WaitPasses++;
                    if (tally.WaitingAtLastCheck!=true)tally.Windows++;
                }
                tally.WaitingAtLastCheck=waited;
                tally.LastCheckedTurn=turn;
            }
        }

        public void ObserveForcedRelease()
        {
            lock (gate)tally.ObservedForcedReleases++;
        }

        public ManualBattleWaitStatusDto Read(bool bound,bool enabled,int turn)
        {
            lock (gate)
            {
                if (!bound || !enabled || turn>tally.LastCheckedTurn)Close();
                return new ManualBattleWaitStatusDto
                {
                    HookBound=bound,Enabled=bound && enabled,Checks=tally.Checks,
                    Windows=tally.Windows,Released=tally.Released,WaitPasses=tally.WaitPasses,
                    LastCheckedTurn=tally.LastCheckedTurn,WaitingAtLastCheck=tally.WaitingAtLastCheck,
                    ReadFailures=tally.ReadFailures,ObservedForcedReleases=tally.ObservedForcedReleases
                };
            }
        }
    }
}
