using System;
using Amplitude;

namespace HumankindLLMBridge
{
    // These two raw endpoints stand for an unavailable amount in the cost,
    // movement and property APIs. Never mask a small value, a real zero or
    // a large balance by comparing its rounded Single with an arbitrary cap.
    internal static class NativeValue
    {
        // Only a non-negative, finite engine reading denotes a number of turns.
        // Zero is a real value (for example, a funded queue head).
        // Single-valued interop fields are already scaled. Keep the sign and an actual zero.
        internal static float? Reading(float n) =>
            float.IsNaN(n) || float.IsInfinity(n) || n==float.MinValue || n==float.MaxValue ? null : (float?)n;
        internal static int? FiniteTurns(int? value)=>value is >=0 and < int.MaxValue ? value : null;
        internal static bool Present(FixedPoint x)=>x.Raw!=int.MaxValue && x.Raw!=int.MinValue;
        internal static bool Cost(FixedPoint x)=>x.Raw>=0 && Present(x);
        internal static float? Number(FixedPoint x)=>Present(x)?(float?)x:null;
        internal static float? Price(FixedPoint x)=>Cost(x)?(float?)x:null;
        internal static decimal? Exact(FixedPoint x)=>Present(x) && FixedPoint.One.Raw>0 ?
            x.Raw/(decimal)FixedPoint.One.Raw : (decimal?)null;
        internal static decimal? ExactPrice(FixedPoint x)=>Cost(x)?Exact(x):null;

        internal static bool TryTotal(FixedPoint a,FixedPoint b,out FixedPoint sum)
        {
            sum=default;
            if(!Cost(a)||!Cost(b)||(long)a.Raw+b.Raw>=int.MaxValue)return false;
            sum=a+b;
            return sum.Raw==(long)a.Raw+b.Raw;
        }
    }
}
