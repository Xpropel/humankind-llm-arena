#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static partial class StrikePreviewRules
    {
        // Only facts available before the cursor request may be used to identify its target.
        public static StrikeSelection Select(EmpireCompleteHumanView v, string op, ulong parent, ulong[] units, int tile)
        {
            var selection=BindSelection(v,op,parent,units,tile);
            return selection!=null && FieldOperationRules.Check(v,op,Parameters(op,parent,units,tile))==null
                ? selection : null;
        }

    }
}
