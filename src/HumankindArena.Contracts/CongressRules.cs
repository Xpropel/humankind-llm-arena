using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Contracts
{
    /// <summary>A single row from the viewer's Congress controls. A missing row is never actionable.</summary>
    public sealed class CongressOptionDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        public string Action { get; set; } = "";
        public string Definition { get; set; } = "";
        public string ChoiceName { get; set; } = "";
        [NativeSentinel("Native invalid congress choice index sentinel (-1 = unset/not applicable).")]
        public int Choice { get; set; } = -1;
        // Older archives used an engine allocation index. Current observations leave it null.
        public int? CrisisId { get; set; }
        // Public, seat-specific selection printed on the ballot. Never an allocator index.
        public string CrisisSelection { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown/not applicable).")]
        public int EmpireIndex { get; set; } = -1;
        public string Flags { get; set; }
        public string DeclarationFlags {get;set;}
        public bool? DeclarationAffordable {get;set;}
        public float? LeveragePerAction { get; set; }
        public decimal? LeveragePerActionExact { get; set; }
        public int? Purchased { get; set; }
        public int? CanBuy { get; set; }
        public float? PurchasedSway { get; set; }
        public decimal? PurchasedSwayExact { get; set; }
        public float? Influence { get; set; }
        public decimal? InfluenceExact { get; set; }
    }
}
