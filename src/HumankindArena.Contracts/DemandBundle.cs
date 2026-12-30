using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Contracts
{
    public sealed class DemandPaymentDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex {get;set;}=-1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown claimant).")]
        public int ClaimantEmpireIndex {get;set;}=-1;
        public int MoneyTerms {get;set;}
        public int Grievances {get;set;}
        public bool IncludesOtherTerms {get;set;}
        public decimal? CurrentStock {get;set;}
        public decimal? MoneyDueOnAcceptance {get;set;}
        // Isolated payment forecast. Simultaneous changes and other terms are not included.
        public decimal? AfterMoneyTerms {get;set;}
        public bool WouldEnterOrIncreaseDebt {get;set;}
    }
}
