using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
#nullable disable

namespace HumankindLLMBridge
{
    /// <summary>Lossless enum conversion, including the unsigned high bit,
    /// signed underlying types, aliases and bits introduced by another ruleset.</summary>
    internal static class NativeFlags
    {
        internal static ulong Bits(object value)
        {
            Type type=value.GetType();
            if (type.IsEnum)type=Enum.GetUnderlyingType(type);
            var c=CultureInfo.InvariantCulture;
            switch(Type.GetTypeCode(type))
            {
                case TypeCode.SByte:return unchecked((byte)Convert.ToSByte(value,c));
                case TypeCode.Int16:return unchecked((ushort)Convert.ToInt16(value,c));
                case TypeCode.Int32:return unchecked((uint)Convert.ToInt32(value,c));
                case TypeCode.Int64:return unchecked((ulong)Convert.ToInt64(value,c));
                default:return Convert.ToUInt64(value,c);
            }
        }

        internal static EngineFlags Read(object value)
        {
            if (value==null || !value.GetType().IsEnum)return null;
            var bits=Bits(value);
            var description=Describe(value);
            if (description==null)return null;
            string[] names=bits==0 ? Array.Empty<string>() : description.Split('|');
            return new EngineFlags { EnumType=value.GetType().Name,MaskHex="0x"+bits.ToString("X",CultureInfo.InvariantCulture),
                Names=names };
        }

        // Name and mask have the same visibility. Filtering only the mask would
        // still disclose a concealed identity through the scalar text field.
        private static bool Sensitive(string name) => FormationButtonChecks.IsSensitiveFlagName(name);

        internal static string Describe(object value)
        {
            if(value==null)return null;
            Type type=value.GetType();
            if(!type.IsEnum)return Convert.ToString(value,CultureInfo.InvariantCulture);
            ulong raw=Bits(value);
            // An ordinal (e.g., VictoryType 3) must never expand into flags 1 and 2.
            if (!type.IsDefined(typeof(FlagsAttribute),false) || raw==0)
            {
                var literal=Enum.GetName(type,value) ?? value.ToString();
                return Sensitive(literal)?null:literal;
            }
            var names=new List<string>();
            ulong remaining=raw;
            foreach(var entry in Enum.GetValues(type))
            {
                ulong bit=Bits(entry);
                if(bit==0 || (bit&(bit-1))!=0 || (remaining&bit)==0)continue;
                string name=Enum.GetName(type,entry);
                if(string.IsNullOrEmpty(name))continue;
                if (Sensitive(name))return null;
                names.Add(name);
                remaining&=~bit;
                if(remaining==0)break;
            }
            if(remaining!=0)names.Add("0x"+remaining.ToString("X",CultureInfo.InvariantCulture));
            return string.Join("|",names);
        }
    }
}
