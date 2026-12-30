using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Contracts
{
    public sealed class AgreementLevelsDto
    {
        public string Military {get;set;}="";
        public string Economical {get;set;}="";
        public string Cultural {get;set;}="";
        public string Information {get;set;}="";
    }
}
