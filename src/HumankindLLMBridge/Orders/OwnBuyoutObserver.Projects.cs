using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        internal static partial class OwnBuyoutObserver
        {
            private static volatile bool projectReady;
            internal static bool ProjectReady => projectReady && paymentsReady && enabled;

            // Population buyout of a participation follows the empire-wide processor.
            // A missing or partial binding leaves the independent local-row observer alone.
            private static void InstallProjectReceipt(Harmony harmony)
            {
                try
                {
                    if (!paymentsReady)return;
                    var service=AccessTools.TypeByName("Amplitude.Mercury.Simulation.EmpireWideConstructionAncillary");
                    var empire=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
                    var completed=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvent_EmpireWideConstructionCompleted");
                    var project=AccessTools.TypeByName("Amplitude.Mercury.Simulation.EmpireWideConstruction");
                    if (service==null || empire==null || completed==null || project==null)return;
                    foreach (var field in new[]{"EmpireIndex","SettlementParticipations","Definition","Status","FailureFlags",
                        "BuyOutType","PopulationBoughtOutPaid","Cost","InvestedResource"})
                        if (Field(project,field)==null)return;
                    var mark=AccessTools.Method(service,"BuyoutEmpireWideConstruction",new[]{empire,typeof(StaticString),
                        Fields.Currency.FieldType,typeof(FixedPoint),typeof(FixedPoint),typeof(FixedPoint)});
                    var done=AccessTools.Method(completed,"Raise",new[]{typeof(object),project});
                    if (mark==null || !mark.IsStatic || mark.ReturnType!=typeof(void) ||
                        done==null || !done.IsStatic || done.ReturnType!=typeof(void))return;
                    harmony.Patch(mark,postfix:new HarmonyMethod(typeof(OwnBuyoutObserver),nameof(ProjectPaid)));
                    harmony.Patch(done,prefix:new HarmonyMethod(typeof(OwnBuyoutObserver),nameof(ProjectFinished)));
                    projectReady=true;
                }
                catch(Exception){projectReady=false;}
            }

            // This overload receives the owner and named parent, never a global pool slot.
            // The native processor has already called InvestPopulation on the same city.
            private static void ProjectPaid(object[] __args)
            {
                var w=active;
                if (!projectReady || w==null || w.Invalid)return;
                bool direct=w.Order is OrderBuyoutAvailableConstructionWithPopulation;
                if (!direct && !(w.Order is OrderBuyoutConstructionWithPopulationAt))return;
                try
                {
                    if (__args==null || __args.Length!=6 || !ReferenceEquals(__args[0],w.Owner))return;
                    var list=FiConstructionQueueConstructions?.GetValue(w.Queue);
                    if (++w.Marks!=1 || !SameCity(w) || w.PaymentConflict || !w.PopulationPaid.HasValue ||
                        !(__args[1] is StaticString parent) || StaticString.IsNullOrEmpty(parent) ||
                        !(__args[2] is Enum mode) || mode.ToString()!="Population" ||
                        !(__args[5] is FixedPoint payment) || NativeValue.ExactPrice(payment)!=w.PopulationPaid ||
                        list==null || !(FiListOfStructLength?.GetValue(list) is int count) || count<=0 ||
                        !(FiListOfStructData?.GetValue(list) is Array data) || count>data.Length)
                    { w.Invalid=true;return; }
                    var item=data.GetValue(0);
                    if (item==null || !(QueueBindings.RowIdentity.GetValue(item) is ConstructionGUID guid) ||
                        (ulong)guid==0 ||
                        !(EditFields.Definition.GetValue(item) is EmpireWideConstructionParticipationDefinition part) ||
                        StaticString.IsNullOrEmpty(part.Name) ||
                        part.EmpireWideConstructionReference.ElementName.ToString()!=parent.ToString() ||
                        !(EditFields.Position.GetValue(item) is WorldPosition pos) || Site(pos).HasValue)
                    { w.Invalid=true;return; }
                    // The direct processor adds this named participation at slot 0 before
                    // paying. Only that fresh native row can supply its private identity.
                    if (direct)
                    {
                        if (w.ExpectedId!=0 || w.Receipt.ConstructionId!=0 || w.Receipt.TileIndex.HasValue ||
                            w.Receipt.DefinitionName!=part.Name.ToString())
                        { w.Invalid=true;return; }
                        w.Receipt.ConstructionId=(ulong)guid;
                    }
                    else if ((ulong)guid!=w.Receipt.ConstructionId || (ulong)guid!=w.ExpectedId)
                    { w.Invalid=true;return; }
                    w.Parent=parent.ToString();
                    w.ProjectPayment=NativeValue.ExactPrice(payment);
                    w.Receipt.DefinitionName=part.Name.ToString();
                }
                catch(Exception){w.Invalid=true;}
            }

            // Read the invocation arguments before the game's listeners can clear membership.
            // Do not read the reusable event singleton, another player's project, or a world list.
            private static void ProjectFinished(object[] __args)
            {
                var w=active;
                if (!projectReady || w==null || w.Invalid || w.Parent==null)return;
                try
                {
                    if (__args==null || __args.Length!=2 || !ReferenceEquals(__args[0],w.Owner))return;
                    var project=__args[1];
                    if (project==null)return;
                    object Get(string field)=>Field(project.GetType(),field)?.GetValue(project);
                    if (!(Get("EmpireIndex") is int owner) || owner!=w.Receipt.ViewerEmpireIndex ||
                        !(Get("Definition") is EmpireWideConstructionDefinition def) ||
                        def.Name.ToString()!=w.Parent)return;
                    if (++w.Events!=1 || !SameCity(w) || w.Marks!=1 ||
                        !(Get("SettlementParticipations") is List<ulong> members) ||
                        members.FindAll(id=>id==w.Receipt.SettlementGuid).Count!=1 ||
                        !(Get("Status") is Enum status) || status.ToString()!="Finished" ||
                        !(Get("BuyOutType") is Enum mode) || mode.ToString()!="Population" ||
                        !(Get("FailureFlags") is ConstructionFailureFlags flags) || flags!=ConstructionFailureFlags.None ||
                        !(Get("PopulationBoughtOutPaid") is FixedPoint paid) || !w.ProjectPayment.HasValue ||
                        NativeValue.ExactPrice(paid)!=w.ProjectPayment ||
                        !(Get("Cost") is FixedPoint cost) || !(Get("InvestedResource") is FixedPoint invested) ||
                        !NativeValue.ExactPrice(cost).HasValue || NativeValue.ExactPrice(cost)!=NativeValue.ExactPrice(invested))
                    { w.Invalid=true;return; }
                    w.Receipt.Project=new OwnProjectBuyoutDto{DefinitionName=def.Name.ToString(),Status=status.ToString(),
                        BuyOutType=mode.ToString(), FailureFlags=flags.ToString(),
                        PopulationBoughtOutPaidExact=NativeValue.ExactPrice(paid)};
                }
                catch(Exception){w.Invalid=true;}
            }
        }
    }
}
