using System.Globalization;
using System.Text;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Mirror MatchTelemetryRecorder.HashChain. Only the root Hash is excluded.
    // A consistent local chain does not authenticate the separate operator log.
    static string ReleaseActionDigest(J row)
    {
        var text=new StringBuilder();
        void Quote(string value)
        {
            text.Append('"');
            foreach(char c in value){
                switch(c){
                    case '"':text.Append("\\\"");break;
                    case '\\':text.Append("\\\\");break;
                    case '\b':text.Append("\\b");break;
                    case '\f':text.Append("\\f");break;
                    case '\n':text.Append("\\n");break;
                    case '\r':text.Append("\\r");break;
                    case '\t':text.Append("\\t");break;
                    default:
                        if(c<32)text.Append("\\u").Append(((int)c).ToString("x4",CultureInfo.InvariantCulture));
                        else text.Append(c);
                        break;
                }
            }
            text.Append('"');
        }

        void Write(J x,bool root=false)
        {
            bool first=true;
            void Separate(){if(!first)text.Append(',');first=false;}
            switch(x.ValueKind){
                case K.Object:
                    text.Append('{');
                    foreach(var p in x.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal)){
                        if(root && p.Name=="Hash")continue;
                        Separate();Quote(p.Name);text.Append(':');Write(p.Value);
                    }
                    text.Append('}');break;
                case K.Array:
                    text.Append('[');
                    foreach(var item in x.EnumerateArray()){Separate();Write(item);}
                    text.Append(']');break;
                case K.String:Quote(x.GetString()!);break;
                case K.Number:
                    string raw=x.GetRawText();
                    int dot=raw.IndexOf('.');
                    if(raw.Contains('e') || raw.Contains('E'))raw=raw.ToLowerInvariant();
                    else if(dot>=0){
                        int end=raw.Length;
                        while(end>dot+2 && raw[end-1]=='0')end--;
                        raw=raw[..end];
                    }
                    text.Append(raw);break;
                case K.True:text.Append("true");break;
                case K.False:text.Append("false");break;
                case K.Null:text.Append("null");break;
                default:throw new InvalidDataException("Invalid action token.");
            }
        }
        Write(row,true);
        return Digest(text.ToString()).ToLowerInvariant();
    }

    static bool ReleaseChain(J[] actions)
    {
        string previous=new('0',64);
        var hashes=new HashSet<string>(StringComparer.Ordinal);
        DateTimeOffset last=DateTimeOffset.MinValue;
        foreach(var action in actions){
            if(!UniqueKeys(action) || !DecisionKeys(action) || action.S("PrevHash")!=previous ||
                DecisionUtc(action,"TimestampUtc") is not {} utc || utc<last ||
                action.S("Hash")!=ReleaseActionDigest(action) || !hashes.Add(action.S("Hash")))return false;
            previous=action.S("Hash");last=utc;
        }
        return hashes.Count>0;
    }
}
