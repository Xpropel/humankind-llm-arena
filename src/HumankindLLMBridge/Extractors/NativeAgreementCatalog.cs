using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Metadata is constant for the lifetime of the loaded game assembly.
    // Resolve fields using the actual engine category and verify every level with Agreements.GetLevel.
    internal static class NativeAgreementCatalog
    {
        internal static readonly List<AgreementCatalogEntry> Levels = Read();
        internal static readonly List<string> Treaties = new List<string>(
            Array.FindAll(Enum.GetNames(typeof(MinorTreaty)), name => name != nameof(MinorTreaty.Count)));

        private static List<AgreementCatalogEntry> Read()
        {
            var result = new List<AgreementCatalogEntry>();
            foreach (AgreementCategory category in Enum.GetValues(typeof(AgreementCategory)))
            {
                if (category==AgreementCategory.Count) continue;
                try
                {
                    string key=category.ToString();
                    var field=typeof(Agreements).GetField(key+"AgreementLevel",BindingFlags.Instance|BindingFlags.Public);
                    if (field==null || !field.FieldType.IsEnum) continue;
                    foreach (var name in Enum.GetNames(field.FieldType))
                    {
                        if (name=="Unknown" || name=="Count") continue;
                        var raw=Enum.Parse(field.FieldType,name);
                        object probe=new Agreements();
                        field.SetValue(probe,raw);
                        int level=((Agreements)probe).GetLevel(category);
                        if (level!=Convert.ToInt32(raw)) continue;
                        result.Add(new AgreementCatalogEntry { Category=key, Level=level, Ability=name });
                    }
                }
                catch (Exception) { SocietyRead.Unavailable(); }
            }
            return result;
        }
    }
}
