using System;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static class MarketCategories
        {
            internal static readonly System.Reflection.FieldInfo Types = AccessTools.Field(
                AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources"),"ResourceCategoryByResourceType");
        }

        // TradeController.Synchronize and OrderBuyAllTradeResourceAccessesFor
        // enumerate DepartmentOfResources.GetResourceCategory, including resources
        // absent from our market rows. Never test another player's supply to
        // decide whether a category is safe. Use only our own discoveries.
        internal static bool? MarketCategoryVisible(AIEmpire me,ResourceCategory requested)
        {
            if (me?.Resources==null || requested!=ResourceCategory.Luxury && requested!=ResourceCategory.Strategic)
                return null;
            try
            {
                var types=MarketCategories.Types?.GetValue(null) as ResourceCategory[];
                if (types==null || types.Length<(int)ResourceType.Count)return null;
                bool found=false;
                for (int i=0;i<(int)ResourceType.Count;i++)
                {
                    if (types[i]!=requested)continue;
                    found=true;
                    if (i>=me.Resources.Length)return null;
                    var own=me.Resources[i];
                    if (!own.HasAppeared || !own.IsDiscovered)return false;
                    if (StaticString.IsNullOrEmpty(own.Name) || own.IsStrategic!=(requested==ResourceCategory.Strategic) ||
                        !HasResourceAppearedForEmpire(me,own.Name.ToString()))return null;
                }
                return found?(bool?)true:null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
