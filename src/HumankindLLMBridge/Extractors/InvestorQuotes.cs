using System;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // The presentation cursor belongs to the desktop. Compute the same tooltip
        // for the selected player's agency, only on a revealed, currently observed tile.
        private static void AttachInvestorQuotes(EmpireCompleteHumanView view,AIEmpire me)
        {
            if (view.Meta.EmpireIndex!=me.EmpireIndex || !me.MerchantAffinityInfo.IsCurrentlyActive)return;
            var state=view.EraAndCulture.AffinityStatus;
            bool read=SandboxAccess.InvestorMeter(me,view.Meta.Turn,out var info,out var dept);
            if (info==null)return;
            view.EraAndCulture.PowerInvestor=info;
            if (info.FailureFlags!=null)state["FailureFlags"]=info.FailureFlags;
            else state.Remove("FailureFlags");
            // RefreshMerchantAffinity binds this integer to ActionNotReady.
            // Synchronize casts a meter difference. It is no independent ETA.
            var banner=me.MerchantAffinityInfo;
            if (banner.InvestmentActionInfo.FailureFlags==AffinityActionFailureFlags.ActionNotReady &&
                info.FailureFlags==nameof(AffinityActionFailureFlags.ActionNotReady) &&
                info.StockExact.HasValue && info.ThresholdExact.HasValue &&
                info.StockExact==NativeValue.Exact(banner.ResourceDepositInvestmentStock) &&
                info.ThresholdExact==NativeValue.ExactPrice(banner.ResourceDepositInvestmentThreshold) &&
                banner.NumberOfTurnInCooldown is >=0 and < int.MaxValue)
                state["InvestmentFailureAmount"]=banner.NumberOfTurnInCooldown.ToString(CultureInfo.InvariantCulture);
            else state.Remove("InvestmentFailureAmount");
            if (info.InfluenceCostExact is decimal price)
                state["InfluenceCost"]=price.ToString("G29",CultureInfo.InvariantCulture);
            else state.Remove("InfluenceCost");
            // The native array overload writes only the global failure for a
            // blocked action. Do not expand unavailable tooltips from a tile query.
            if (!read || info.FailureFlags!="None")return;
            foreach (var t in view.Map.ExploredTerritories)
                foreach (var d in t.ExploredResourceDeposits)
                {
                    if (t.OwnerEmpireIndex!=d.OwnerEmpireIndex || t.TerritoryIndex!=d.TerritoryIndex ||
                        !InvestorGuard.Observed(view,d) || !HasResourceAppearedForEmpire(me,d.ResourceName))continue;
                    var q=SandboxAccess.InvestorQuote(me,dept,d);
                    if (q!=null)info.Deposits.Add(q);
                }
        }
    }

    internal static partial class SandboxAccess
    {
        private static class Investment
        {
            internal static readonly FieldInfo Culture=AccessTools.Field(MajorEmpireSimType,"DepartmentOfCulture");
            internal static readonly FieldInfo Index=AccessTools.Field(MajorEmpireSimType,"Index");
            internal static readonly FieldInfo Done=AccessTools.Field(MajorEmpireSimType,"NumberOfResourceDepositInvestmentDone");
            internal static readonly Type Department=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCulture");
            internal static readonly FieldInfo Owner=Department==null?null:AccessTools.Field(Department,"majorEmpire");
            internal static readonly MethodInfo Global=Department==null?null:AccessTools.Method(Department,"GetResourceDepositInvestmentGlobalFailures",
                new[]{typeof(FixedPoint).MakeByRefType()});
            internal static readonly MethodInfo Cost=Department==null || MajorEmpireSimType==null?null:
                AccessTools.Method(Department,"GetResourceDepositInvestmentCost",new[]{MajorEmpireSimType});
            internal static readonly MethodInfo PerTile=Department==null?null:AccessTools.Method(Department,"ComputeResourceDepositInvestmentInfos",
                new[]{typeof(int),typeof(ResourceDepositInvestmentInfo).MakeByRefType()});
        }

        internal static bool InvestorMeter(AIEmpire me,int turn,out PowerInvestorDto info,out object department)
        {
            info=null;department=null;
            try
            {
                if (me==null || !me.IsAlive || AISnapshots.Game?.Turn!=turn || !me.MerchantAffinityInfo.IsCurrentlyActive)return false;
                var meter=me.MerchantAffinityInfo;
                info=new PowerInvestorDto
                {
                    ViewerEmpireIndex=me.EmpireIndex,Turn=turn,
                    Stock=NativeValue.Number(meter.ResourceDepositInvestmentStock),
                    StockExact=NativeValue.Exact(meter.ResourceDepositInvestmentStock),
                    Threshold=NativeValue.Price(meter.ResourceDepositInvestmentThreshold),
                    ThresholdExact=NativeValue.ExactPrice(meter.ResourceDepositInvestmentThreshold)
                };
                var actor=TryGetSimMajorEmpire(me.EmpireIndex);
                if (actor==null || !(Investment.Index?.GetValue(actor) is int index) || index!=me.EmpireIndex)return false;
                if (TryReadEditableFixedPoint(Investment.Done?.GetValue(actor),out var count) &&
                    NativeValue.ExactPrice(count) is decimal uses && uses>=0 && uses<=int.MaxValue && decimal.Truncate(uses)==uses)
                    info.CompletedInvestments=(int)uses;
                var d=Investment.Culture?.GetValue(actor);
                if (d==null || !ReferenceEquals(Investment.Owner?.GetValue(d),actor))return false;
                object[] args={FixedPoint.MaxValue};
                if (Investment.Global==null ||
                    !SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => Investment.Global.Invoke(d,args), out object globalRes) ||
                    !(globalRes is AffinityActionFailureFlags failures))return false;
                info.FailureFlags=failures.ToString();
                // GetResourceDepositInvestmentGlobalFailures writes an initial
                // zero (IL_0006) and only evaluates the actual price at IL_0069
                // (returning either 0 or NotEnoughWonderCulturalStock=16).
                if ((failures==0 || failures==AffinityActionFailureFlags.NotEnoughWonderCulturalStock) &&
                    args[0] is FixedPoint cost && cost!=FixedPoint.MaxValue)
                {
                    info.InfluenceCost=NativeValue.Price(cost);
                    info.InfluenceCostExact=NativeValue.ExactPrice(cost);
                }
                else if (failures==AffinityActionFailureFlags.ActionNotReady && Investment.Cost!=null &&
                    SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => Investment.Cost.Invoke(null,new[]{actor}), out object costRes) &&
                    costRes is FixedPoint directCost && directCost!=FixedPoint.MaxValue)
                {
                    info.InfluenceCost=NativeValue.Price(directCost);
                    info.InfluenceCostExact=NativeValue.ExactPrice(directCost);
                }
                department=d;
                return true;
            }
            catch { SocietyRead.Unavailable(); return false; }
        }

        internal static InvestmentQuoteDto InvestorQuote(AIEmpire me,object dept,ResourceDepositDto d)
        {
            try
            {
                var g=AISnapshots.Game;
                var world=AISnapshots.World;
                int seat=me.EmpireIndex;
                var actor=TryGetSimMajorEmpire(seat);
                if (!(d.OwnerEmpireIndex is int owner) || owner<0 || dept==null || actor==null || Investment.PerTile==null ||
                    !ReferenceEquals(Investment.Owner?.GetValue(dept),actor) || g==null || world?.Tiles==null || d.TileIndex<0 ||
                    d.TileIndex>=world.Tiles.Length || d.DepositIndex<0 || world.ResourceDeposits==null ||
                    d.DepositIndex>=world.ResourceDeposits.Length || world.Tiles[d.TileIndex].ResourceDepositIndex!=d.DepositIndex ||
                    world.ResourceDeposits[d.DepositIndex].Resource.ToString()!=d.ResourceName ||
                    !g.IsPositionExploredFor(d.TileIndex,seat) ||
                    d.OwnerEmpireIndex!=seat && !g.IsPositionVisibleFor(d.TileIndex,seat))return null;
                object[] args={d.DepositIndex,default(ResourceDepositInvestmentInfo)};
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    Investment.PerTile.Invoke(dept,args);
                    return true;
                }, out bool invoked) || !invoked)return null;
                var x=(ResourceDepositInvestmentInfo)args[1];
                if (x.TileIndex!=d.TileIndex || x.ResourceType.ToString()!=d.ResourceName)return null;
                // The marker only displays possible rewards on a legal tile. On a
                // failed check the native routine can return before writing the owner
                // or cost. Never interpret those uninitialised fields as zero.
                if (x.FailureFlags!=0 || x.AffinityFailureFlags!=0)
                    return new InvestmentQuoteDto{ViewerEmpireIndex=seat,OwnerEmpireIndex=owner,
                        DepositIndex=d.DepositIndex,TileIndex=d.TileIndex,Resource=d.ResourceName,
                        FailureFlags=x.FailureFlags.ToString(),AffinityFlags=x.AffinityFailureFlags.ToString()};
                if (x.OtherEmpireIndex!=d.OwnerEmpireIndex)return null;
                string result=x.InvestmentType.ToString();
                var quote=new InvestmentQuoteDto
                {
                    ViewerEmpireIndex=seat,TileIndex=d.TileIndex,OwnerEmpireIndex=owner,
                    DepositIndex=d.DepositIndex,Resource=d.ResourceName,Outcome=result,
                    FailureFlags=x.FailureFlags.ToString(),AffinityFlags=x.AffinityFailureFlags.ToString(),
                    InfluenceCost=NativeValue.Price(x.CulturCost),InfluenceCostExact=NativeValue.ExactPrice(x.CulturCost)
                };
                // Only these two branches write the merchant payout and road count
                // (IL_03e0/03e9 and IL_042b/045a). A minor's branch never writes cash.
                if (x.InvestmentType==ResourceDepositInvestmentOutcomeType.InvestInMyExtractor ||
                    x.InvestmentType==ResourceDepositInvestmentOutcomeType.InvestInOtherMajorExtractor)
                {
                    quote.MoneyGain=NativeValue.Number(x.MoneyGainByMerchant);
                    quote.MoneyGainExact=NativeValue.Exact(x.MoneyGainByMerchant);
                    quote.TradeRoads=NativeValue.Number(x.NumberOfTradeRoads);
                    quote.TradeRoadsExact=NativeValue.Exact(x.NumberOfTradeRoads);
                    if (x.InvestmentType==ResourceDepositInvestmentOutcomeType.InvestInOtherMajorExtractor)
                    {
                        quote.OwnerMoneyGain=NativeValue.Number(x.MoneyGainByOtherEmpire);
                        quote.OwnerMoneyGainExact=NativeValue.Exact(x.MoneyGainByOtherEmpire);
                    }
                }
                if (x.InvestmentType==ResourceDepositInvestmentOutcomeType.BuildExtractorForMinorFaction ||
                    x.InvestmentType==ResourceDepositInvestmentOutcomeType.InvestInMinorExtractor)
                {
                    quote.PatronageGain=NativeValue.Number(x.PatronageGain);
                    quote.PatronageGainExact=NativeValue.Exact(x.PatronageGain);
                    quote.LifetimeGain=NativeValue.Number(x.LifetimeGain);
                    quote.LifetimeGainExact=NativeValue.Exact(x.LifetimeGain);
                }
                return quote;
            }
            catch { SocietyRead.Unavailable(); return null; }
        }
    }
}
