#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class AgreementLevelsDtoExtensions
    {

        public static string Level(this AgreementLevelsDto source, string category)
        {
            switch (category)
            {
                case "Economical":return source.Economical;
                case "Cultural":return source.Cultural;
                case "Military":return source.Military;
                case "Information":return source.Information;
                default:return "";
            }
        }
    }
}
