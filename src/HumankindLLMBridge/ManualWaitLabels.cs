#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection.Emit;

namespace HumankindLLMBridge
{
    // HarmonyX may assign one label to each branch even when all branches
    // target the same instruction. Resolve the label on this method only.
    internal static class ManualWaitLabels
    {
        internal static int Destination<T>(IReadOnlyList<T> code,Func<T,IList<Label>> labels,object operand)
        {
            if (!(operand is Label target))return -3;
            int index=-1;
            for (int i=0;i<code.Count;i++)
            {
                var marks=labels(code[i]);
                if (marks==null)return -4;
                foreach(var mark in marks)
                {
                    if (!target.Equals(mark))continue;
                    if (index>=0)return -2;
                    index=i;
                }
            }
            return index;
        }

        internal static string SkipIssue<T>(IReadOnlyList<T> code,Func<T,IList<Label>> labels,int expected,
            object alive,object human,object locked)
        {
            int a=Destination(code,labels,alive);
            int b=Destination(code,labels,human);
            int c=Destination(code,labels,locked);
            return expected>=0 && expected<code.Count && a==expected && b==expected && c==expected ? null :
                $"skip destinations [{a},{b},{c}], expected {expected} (-1 missing, -2 duplicate, -3 non-label, -4 unreadable)";
        }
    }
}
