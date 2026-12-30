using System;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using HarmonyLib;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        internal static partial class OwnBuyoutObserver
        {
            // Construction.MoneySpended is not written by these orders. On a
            // direct Influence purchase the construction marker also receives
            // a different value from DepartmentOfCulture.Pay. Observe the
            // payment itself, before the construction is marked and completed.
            private static class PaymentFields
            {
                private static readonly Type Major=AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
                internal static readonly FieldInfo Treasury=Field(Major,"DepartmentOfTheTreasury");
                internal static readonly FieldInfo Culture=Field(Major,"DepartmentOfCulture");
                internal static readonly FieldInfo Interior=Field(Major,"DepartmentOfTheInterior");
                internal static readonly FieldInfo Money=Field(Major,"MoneyStock");
                internal static readonly FieldInfo Influence=Field(Major,"InfluenceStock");
                internal static readonly FieldInfo Population=Field(SettlementType,"Population");
            }

            private static volatile bool paymentsReady;
            internal static bool PaymentsReady=>paymentsReady;

            private static void InstallPayments(Harmony harmony)
            {
                // Optional independently from completion receipts. A failed
                // binding leaves all installed payment callbacks inactive.
                try
                {
                    if (PaymentFields.Treasury==null || PaymentFields.Culture==null || PaymentFields.Interior==null ||
                        PaymentFields.Money?.FieldType!=typeof(EditableProperty) ||
                        PaymentFields.Influence?.FieldType!=typeof(EditableProperty) ||
                        PaymentFields.Population?.FieldType!=typeof(EditableProperty))return;
                    var payMoney=AccessTools.Method(PaymentFields.Treasury.FieldType,"Pay",new[]{typeof(FixedPoint)});
                    var payInfluence=AccessTools.Method(PaymentFields.Culture.FieldType,"Pay",new[]{typeof(FixedPoint)});
                    var invest=AccessTools.Method(PaymentFields.Interior.FieldType,"InvestPopulation",
                        new[]{SettlementType,typeof(int),typeof(bool),typeof(bool)});
                    foreach (var method in new[]{payMoney,payInfluence,invest})
                        if (method==null || method.ReturnType!=typeof(void) || method.IsStatic)return;
                    HarmonyMethod Hook(string name)=>new HarmonyMethod(typeof(OwnBuyoutObserver),name);
                    harmony.Patch(payMoney,prefix:Hook(nameof(BeforeMoney)),postfix:Hook(nameof(AfterPayment)));
                    harmony.Patch(payInfluence,prefix:Hook(nameof(BeforeInfluence)),postfix:Hook(nameof(AfterPayment)));
                    harmony.Patch(invest,prefix:Hook(nameof(BeforePopulation)),postfix:Hook(nameof(AfterPayment)));
                    paymentsReady=true;
                }
                catch (Exception) { paymentsReady=false; }
            }

            private sealed class Payment
            {
                internal Watch Watch;
                internal FieldInfo Agency,Stock;
                internal object Holder;
                internal decimal Prior,Amount;
                internal bool CompletionPhase;
            }

            private static decimal? ReadStock(FieldInfo slot,object holder) =>
                slot.GetValue(holder) is EditableProperty value ? NativeValue.Exact(value.Value) : null;

            // Keep observing after BuyoutConstruction marks the row (w.Marks != 0) until
            // ProcessOrderBuyout* exits so completion-time InvestPopulation (units) and
            // MoneyCompletionCost (shared/allied constructibles) inside OnConstructionCompleted
            // are captured in dedicated completion fields without disturbing instant buyout receipts.
            private static Watch Paying()
            {
                var w=active;
                return paymentsReady && w!=null && !w.Invalid && !w.PaymentConflict && !w.Finished ? w : null;
            }

            private static void MarkPaymentConflict(Watch w,bool completionPhase)
            {
                if (completionPhase) w.CompletionPaymentConflict=true;
                else w.PaymentConflict=true;
            }

            private static Payment BeginPayment(Watch w,object instance,FieldInfo agency,FieldInfo stock,
                object holder,decimal? amount)
            {
                bool completionPhase=w.Marks!=0;
                if (completionPhase && w.CompletionPaymentConflict) return null;
                if (amount.HasValue && amount.Value >= 0m && SameCity(w) && ReferenceEquals(instance,agency.GetValue(w.Owner)) &&
                    ReadStock(stock,holder) is decimal prior)
                    return new Payment {Watch=w,Agency=agency,Stock=stock,Holder=holder,Prior=prior,Amount=amount.Value,
                        CompletionPhase=completionPhase};
                MarkPaymentConflict(w,completionPhase);
                return null;
            }

            private static void BeforeMoney(object __instance,FixedPoint __0,out Payment __state)
            {
                __state=null;
                var w=Paying();
                if (w==null)return;
                bool completionPhase=w.Marks!=0;
                try { __state=BeginPayment(w,__instance,PaymentFields.Treasury,PaymentFields.Money,w.Owner,NativeValue.ExactPrice(__0)); }
                catch (Exception) { MarkPaymentConflict(w,completionPhase); }
            }

            private static void BeforeInfluence(object __instance,FixedPoint __0,out Payment __state)
            {
                __state=null;
                var w=Paying();
                if (w==null)return;
                bool completionPhase=w.Marks!=0;
                try { __state=BeginPayment(w,__instance,PaymentFields.Culture,PaymentFields.Influence,w.Owner,NativeValue.ExactPrice(__0)); }
                catch (Exception) { MarkPaymentConflict(w,completionPhase); }
            }

            private static void BeforePopulation(object __instance,object __0,int __1,out Payment __state)
            {
                __state=null;
                var w=Paying();
                if (w==null)return;
                bool completionPhase=w.Marks!=0;
                try
                {
                    if (!ReferenceEquals(__0,w.City) || __1<0 || __1==int.MaxValue){MarkPaymentConflict(w,completionPhase);return;}
                    __state=BeginPayment(w,__instance,PaymentFields.Interior,PaymentFields.Population,w.City,__1);
                }
                catch (Exception) { MarkPaymentConflict(w,completionPhase); }
            }

            private static void AfterPayment(object __instance,Payment __state)
            {
                var w=__state?.Watch;
                if (w==null)return;
                bool completionPhase=__state.CompletionPhase;
                try
                {
                    if (!ReferenceEquals(w,Paying()) || !SameCity(w) || (w.Marks!=0)!=completionPhase ||
                        !ReferenceEquals(__instance,__state.Agency.GetValue(w.Owner)) ||
                        !BuyoutPaymentGuard.Settled(__state.Prior,ReadStock(__state.Stock,__state.Holder),__state.Amount))
                    {MarkPaymentConflict(w,completionPhase);return;}
                    if (!completionPhase)
                    {
                        if (__state.Stock==PaymentFields.Money && !w.MoneyPaid.HasValue)w.MoneyPaid=__state.Amount;
                        else if (__state.Stock==PaymentFields.Influence && !w.InfluencePaid.HasValue)w.InfluencePaid=__state.Amount;
                        else if (__state.Stock==PaymentFields.Population && !w.PopulationPaid.HasValue)
                            w.PopulationPaid=checked((int)__state.Amount);
                        else w.PaymentConflict=true;
                    }
                    else
                    {
                        if (__state.Stock==PaymentFields.Money && !w.CompletionMoneyPaid.HasValue)
                            w.CompletionMoneyPaid=__state.Amount;
                        else if (__state.Stock==PaymentFields.Population && !w.CompletionPopulationPaid.HasValue)
                            w.CompletionPopulationPaid=checked((int)__state.Amount);
                        else w.CompletionPaymentConflict=true;
                    }
                }
                catch (Exception) { MarkPaymentConflict(w,completionPhase); }
            }
        }
    }
}
