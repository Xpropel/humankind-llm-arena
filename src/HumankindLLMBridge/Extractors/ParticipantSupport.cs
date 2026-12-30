using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using SimGuid=Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    // Use the human battle panel's collection filters on a fresh, detached cursor.
    // Never start/stop the shared UI, change a selection or read other seats' orders.
    internal static class ParticipantSupport
    {
        private static readonly Type Snapshot=typeof(BattleExternalSupportSnapshot);
        private static readonly MethodInfo Ground=AccessTools.Method(Snapshot,"SynchronizeArmies");
        private static readonly MethodInfo Air=AccessTools.Method(Snapshot,"SynchronizeSquadrons");

        private static IEnumerable<BattleExternalSupport> Read(object cursor,object empire,object battle,
            string field,MethodInfo sync)
        {
            object collections=AccessTools.Field(empire.GetType(),field)?.GetValue(empire);
            if (collections==null || sync==null || sync.GetParameters().Length!=7)
                throw new InvalidOperationException();
            var data=new BattleExternalSupportSnapshot.Data { SelectedUnitGuids=Array.Empty<SimGuid>() };
            object[] args={data,empire,collections,battle,Array.Empty<BattleExternalSupport>(),0,default(SimGuid)};
            sync.Invoke(cursor,args);
            var rows=(BattleExternalSupport[])args[4];
            int count=(int)args[5];
            if (count<0 || count>rows.Length)throw new InvalidOperationException();
            for (int i=0;i<count;i++)yield return rows[i];
        }

        internal static bool Fill(BattleCompleteState b,object battle,EmpireCompleteHumanView v)
        {
            int me=v.Meta.EmpireIndex;
            if (b.ViewerTurn?.EmpireIndex!=me || me<0 || b.Report==null || battle==null || b.BattleGuid==0)
                return false;
            try
            {
                var empire=SandboxAccess.TryGetSimMajorEmpire(me);
                if (empire==null || (int)AccessTools.Field(empire.GetType(),"Index").GetValue(empire)!=me ||
                    (ulong)(SimGuid)AccessTools.Field(battle.GetType(),"GUID").GetValue(battle)!=b.BattleGuid) return false;
                bool readAny = false, complete = true;
                var found = new List<BattleExternalSupportDto>();
                foreach (bool air in new[] { false, true })
                {
                    try
                    {
                        var cursor = Activator.CreateInstance(Snapshot, true);
                        foreach (var x in Read(cursor, empire, battle, air ? "Squadrons" : "Armies", air ? Air : Ground))
                        {
                            // A missing attribute must not erase a verified formation.
                            // Entity, position, unit count and the own roster still have to agree.
                            var item = new BattleExternalSupportDto
                            {
                                EntityGuid=x.EntityGuid, EmpireIndex=x.EmpireIndex, TileIndex=x.TileIndex,
                                UnitCount=x.UnitCount, EntityName=x.EntityName??"",
                                CombatStrength=NativeValue.Number(x.CombatStrength), CombatStrengthExact=NativeValue.Exact(x.CombatStrength),
                                HealthRatio=NativeValue.Number(x.HealthRatio),
                                SupportType=x.SupportType.ToString(), LockedByBattle=x.LockedByBattle,
                                AttackRange=NativeValue.Number(x.AttackRange), IsVisibleToViewer=true, IsSquadron=air
                            };
                            if (!item.MatchesRoster(v.Military, me)) { complete = false; continue; }
                            found.Add(item);
                        }
                        readAny = true;
                    }
                    catch (Exception e)
                    {
                        BattleReportL1Reader.NoteReportReadFailure(air?"Air support":"Ground support",e);
                        complete = false;
                    }
                }
                if (!readAny && found.Count == 0) return false;
                b.Report.ExternalSupports.AddRange(found);
                b.Report.SupportRosterAvailable = true;
                b.Report.SupportRosterComplete = complete;
                return true;
            }
            catch (Exception e) { BattleReportL1Reader.NoteReportReadFailure("Support list",e);return false; }
        }
    }
}
