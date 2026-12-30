using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    // Reject invalid JSON types before Json.NET can coerce numbers to booleans,
    // round fractional indices or silently overwrite a previous selection.
    internal static class BridgeInput
    {
        private static PlayerInputError Bad()=>new PlayerInputError("Supply one JSON object with explicit, correctly typed request fields.");
        internal static T Body<T>(string text) where T:class
        {
            if (string.IsNullOrWhiteSpace(text))throw Bad();
            using (var raw=new StringReader(text))
            using (var reader=new JsonTextReader(raw){DateParseHandling=DateParseHandling.None})
            {
                var path=new Stack<HashSet<string>>();
                while (reader.Read())
                {
                    switch(reader.TokenType)
                    {
                        case JsonToken.StartObject:path.Push(new HashSet<string>(StringComparer.OrdinalIgnoreCase));break;
                        case JsonToken.EndObject:path.Pop();break;
                        case JsonToken.PropertyName:
                            var name=(string)reader.Value;
                            if (string.IsNullOrWhiteSpace(name) || name.Trim()!=name || name.StartsWith("$",StringComparison.Ordinal) ||
                                path.Count==0 || !path.Peek().Add(name))throw Bad();
                            break;
                        case JsonToken.Undefined:case JsonToken.Comment:case JsonToken.StartConstructor:throw Bad();
                    }
                }
            }
            using (var input=new StringReader(text))
            using (var reader=new JsonTextReader(input){DateParseHandling=DateParseHandling.None,FloatParseHandling=FloatParseHandling.Decimal})
            {
                var data=JObject.Load(reader);
                if (!data.Properties().Any(p=>p.Value.Type!=JTokenType.Null))throw Bad();
                Verify(typeof(T),data);
                var converter=JsonSerializer.Create(new JsonSerializerSettings
                {
                    MissingMemberHandling=MissingMemberHandling.Error,TypeNameHandling=TypeNameHandling.None,
                    DateParseHandling=DateParseHandling.None,Culture=CultureInfo.InvariantCulture
                });
                return data.ToObject<T>(converter)??throw Bad();
            }
        }

        private static void Verify(Type type,JToken data)
        {
            var primitive=Nullable.GetUnderlyingType(type);
            if (data.Type==JTokenType.Null && (!type.IsValueType || primitive!=null))return;
            type=primitive??type;
            if (type==typeof(string)) { if (data.Type!=JTokenType.String)throw Bad();return; }
            if (type==typeof(bool)) { if (data.Type!=JTokenType.Boolean)throw Bad();return; }
            if (type==typeof(int) || type==typeof(uint) || type==typeof(ulong) || type==typeof(long) || type==typeof(short))
            {
                if (data.Type!=JTokenType.Integer)throw Bad();
                return;
            }
            if (type==typeof(float) || type==typeof(double) || type==typeof(decimal))
            {
                if (data.Type!=JTokenType.Integer && data.Type!=JTokenType.Float)throw Bad();
                return;
            }
            if (type.IsArray || type.IsGenericType && type.GetGenericTypeDefinition()==typeof(List<>))
            {
                if (!(data is JArray items))throw Bad();
                var element=type.IsArray?type.GetElementType():type.GetGenericArguments()[0];
                foreach (var item in items)
                {
                    if (item.Type==JTokenType.Null)throw Bad();
                    Verify(element,item);
                }
                return;
            }
            if (!(data is JObject obj))throw Bad();
            bool dictionary=type.IsGenericType && type.GetGenericTypeDefinition()==typeof(Dictionary<,>);
            foreach (var entry in obj.Properties())
            {
                if (dictionary)
                {
                    if (entry.Value.Type==JTokenType.Null)throw Bad();
                    Verify(type.GetGenericArguments()[1],entry.Value);
                    continue;
                }
                var prop=type.GetProperty(entry.Name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.IgnoreCase);
                if (prop==null || !prop.CanWrite)throw Bad();
                Verify(prop.PropertyType,entry.Value);
            }
        }
    }
}
