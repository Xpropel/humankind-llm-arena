using System;
using System.Collections;
using System.Reflection;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class BattleReportL1Reader
    {
        private static FieldInfo _fiBattleIsFinished;
        private static PropertyInfo _piEmpirePlaying;

        private static bool EnsureLiveWaitMembers()
        {
            if (!EnsureInit() || _tryGetContender==null || _fiBattleRepository==null || _fiBattles==null || _battleType==null)
                return false;
            if (_fiBattleIsFinished==null)
                _fiBattleIsFinished=AccessTools.Field(_battleType,"IsFinished");
            if (_piEmpirePlaying==null)
                _piEmpirePlaying=AccessTools.Property(_battleType,"EmpirePlaying");
            return _fiBattleIsFinished!=null && _piEmpirePlaying!=null && _phase!=null && _contenderEmpire!=null && _forceAI!=null;
        }

        // Pure read-only simulation-thread inspection of live Sandbox.BattleRepository.Battles
        // for a single reserved LLM seat. Produces only a stopwatch-reset boolean: zero DTO
        // output, zero FoW leakage, zero LocalEmpire reads, and zero order construction.
        internal static bool WaitingForLiveParticipant(int seat,object empire,out bool readError)
        {
            readError=false;
            if (seat<0 || empire==null || !EnsureLiveWaitMembers())
            {
                readError=true;
                return false;
            }
            var repo=_fiBattleRepository.GetValue(null);
            if (repo==null)
            {
                readError=true;
                return false;
            }
            var battles=ReadRaw(repo,_fiBattles) as IList;
            if (battles==null)
            {
                readError=true;
                return false;
            }
            for (int i=0;i<battles.Count;i++)
            {
                object live=battles[i];
                if (live==null)continue;
                ulong battleGuid=ReadUlong(live,_fiBattleGuid);
                if (battleGuid==0)continue;
                bool? finished=ReadBool(live,_fiBattleIsFinished);
                if (finished!=false)continue;
                string phase=ReadEnumName(live,_phase);
                if (phase!=BattlePhase.StateConfirmation && phase!=BattlePhase.StateDeployment &&
                    phase!=BattlePhase.StateContenderRound && phase!=BattlePhase.StateResult &&
                    phase!=BattlePhase.StateResultAcknowledge)continue;
                object[] args={seat,null};
                if (!(_tryGetContender.Invoke(live,args) is bool found) || !found || args[1]==null)continue;
                int? contenderSeat=ReadInteger(args[1],_contenderEmpire);
                bool? forceAI=ReadBool(args[1],_forceAI);
                if (contenderSeat!=seat || forceAI!=false)continue;
                bool? confirmationReady=null;
                bool? deploymentReady=null;
                bool isEmpirePlaying=false;
                bool? hasAck=null;
                bool? allowed=null;
                if (phase==BattlePhase.StateConfirmation)
                {
                    confirmationReady=ReadViewerReady(live,_confirmationReady,seat);
                    allowed=OwnBattleEligibility.CanFinishInput(seat,battleGuid,phase);
                }
                else if (phase==BattlePhase.StateDeployment)
                {
                    deploymentReady=ReadViewerReady(live,_deploymentReady,seat);
                    allowed=OwnBattleEligibility.CanFinishInput(seat,battleGuid,phase);
                }
                else if (phase==BattlePhase.StateContenderRound)
                {
                    var actor=_piEmpirePlaying.GetValue(live,null);
                    isEmpirePlaying=ReferenceEquals(actor,empire);
                    allowed=isEmpirePlaying ? OwnBattleEligibility.CanFinishInput(seat,battleGuid,phase) : (bool?)false;
                }
                else
                {
                    hasAck=_hasEmpireAcknowledged?.Invoke(live,new object[]{seat}) as bool?;
                    allowed=hasAck==false ? (bool?)true : (bool?)false;
                }
                if (ManualBattleWindow.LiveActionable(seat,battleGuid,phase,finished,contenderSeat,forceAI,
                        confirmationReady,deploymentReady,isEmpirePlaying,hasAck,allowed))
                    return true;
            }
            return false;
        }

        internal static bool IsLiveControlledParticipant(object battle,int seat)
        {
            if (battle==null || seat<0 || !EnsureLiveWaitMembers())return false;
            if (ReadBool(battle,_fiBattleIsFinished)!=false)return false;
            object[] args={seat,null};
            if (!(_tryGetContender.Invoke(battle,args) is bool found) || !found || args[1]==null)return false;
            return ReadInteger(args[1],_contenderEmpire)==seat && ReadBool(args[1],_forceAI)==false &&
                ObservedGroup(battle,seat)!=null;
        }

        // Use the exact ID already published to this player. No global roster,
        // foreign choices, unit details or newly discovered battle IDs are read.
        internal static bool WaitingForParticipant(BattleCompleteState shown,int seat,object empire)
        {
            if (!EnsureInit() || _tryGetContender==null || _fiBattleRepository==null || shown==null || empire==null)return false;
            var repo=_fiBattleRepository.GetValue(null);
            if (repo==null)return false;
            var get=AccessTools.Method(repo.GetType(),"GetBattle",new[]{typeof(ulong)});
            var live=get?.Invoke(repo,new object[]{shown.BattleGuid});
            if (live==null || ReadUlong(live,_fiBattleGuid)!=shown.BattleGuid ||
                ReadBool(live,AccessTools.Field(_battleType,"IsFinished"))!=false ||
                ReadEnumName(live,_phase)!=shown.BattleState)return false;
            object[] args={seat,null};
            if (!(_tryGetContender.Invoke(live,args) is bool found) || !found || args[1]==null)return false;
            int? playing=null;
            if (shown.BattleState==BattlePhase.StateContenderRound)
            {
                var actor=AccessTools.Property(_battleType,"EmpirePlaying")?.GetValue(live,null);
                if (!ReferenceEquals(actor,empire))return false;
                playing=seat;
            }
            return ManualBattleWindow.Current(shown,seat,ReadUlong(live,_fiBattleGuid),ReadEnumName(live,_phase),
                ReadInteger(live,_turn),ReadInteger(live,_fiCurrentRound),
                ReadBool(live,AccessTools.Field(_battleType,"IsFinished")),ReadInteger(args[1],_contenderEmpire),
                ObservedGroup(live,seat),ReadBool(args[1],_forceAI),ReadViewerReady(live,_confirmationReady,seat),
                ReadViewerReady(live,_deploymentReady,seat),playing,
                OwnBattleEligibility.CanFinishInput(seat,shown.BattleGuid,shown.BattleState));
        }
    }
}
