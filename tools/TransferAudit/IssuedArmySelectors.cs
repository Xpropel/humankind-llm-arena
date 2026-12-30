using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A manual slice can end with a single LF retained by PanelPages.Split.
    // Accept it only on the requested, non-final page, with the complete signed core.
    static bool PriorManualPage(J tool,string shown,string core)
    {
        if(tool.S("ToolName")!="read_manual")return false;
        int split=core.IndexOf('\n');
        if(split<1 || split>150 || core.Length-split is <2 or >16001)return false;
        string page=Match(core[..split],@"\A\[Manual page ([1-9][0-9]{0,4})/");
        string total=Match(core[..split],@"/([1-9][0-9]{0,4}) \| ");
        if(!int.TryParse(page,out var n) || !int.TryParse(total,out var max) || n>max)return false;
        string next=n<max?$" | next page={n+1}":"";
        if(core[..split]!=$"[Manual page {n}/{max}{next} | chapter page (not tool round)]")return false;
        if(n==max){if(shown!=core)return false;}
        else if(core.Length-split is <8001 or >16000 || shown!=core+"\n")return false;
        J args;try{args=Parse(tool.S("ArgumentsJson"));}catch(JsonException){return false;}
        var at=args.P("page");
        return !string.IsNullOrWhiteSpace(args.S("topic")) &&
            (at.ValueKind==JsonValueKind.Undefined ? n==1 && WholeObject(args,1) :
             WholeObject(args,2) && at.ValueKind==JsonValueKind.Number && args.I("page")==n);
    }

    // The historical tool was issued against a particular formation in the
    // first order's pre_action view. A later position cannot substitute for it.
    // Only a canonical army ID may follow this prefix. Action selectors retain their full shape.
    static string RosterTarget(string text) =>
        text.StartsWith("army:",StringComparison.Ordinal) && PositiveId(text[5..]) ? text[5..] : text;

    static PriorPanel? IssuedArmyPanel(J item,string shown,J before,int slot,int t,int e,int r,int opened,int retired)
    {
        var d=item.P("Delivery");
        if(shown.Length>1000000 || shown!=shown.TrimEnd() || VerifiedBody(d,shown)!=null ||
           d.P("PanelAlert").Known() || d.P("ReadAlert").Known() ||
           !ReverseOldPanel(d,shown,t,e,r+1,retired,out var exact) || exact!=exact.TrimEnd())return null;
        string tag=$"[Player view T{t} E{e} F{opened}]";
        string now=$"[Superseded T{t} E{e} F{opened}. Historical observation only. Use the current controls at F{retired}, or refresh before acting.]";
        if(!exact.StartsWith(tag+"\n[Panel page 1/1]\n",StringComparison.Ordinal) ||
           !shown.AsSpan(now.Length).SequenceEqual(exact.AsSpan(tag.Length)))return null;
        J args;try{args=Parse(item.S("ArgumentsJson"));}catch(JsonException){return null;}
        if(!WholeObject(args,2) || args.S("tab")!="military")return null;
        var parts=RosterTarget(args.S("targetId")).Split(':');
        bool range=parts is ["range",_,_];
        string id=range?parts[1]:parts[0];
        var m=before.P("Meta");int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        var a=d.P("ArmyPanel");var note=d.P("Range");
        if(!PositiveId(id) || !range && parts.Length!=1 || range!=note.Known() ||
           width<=0 || height<=0 || (long)width*height>1000000 || a.I("Viewer")!=e || a.I("Turn")!=t || a.I("Frame")!=opened ||
           a.I("Requested")!=1 || a.I("Ambiguous")!=0 || a.List("Rows").ToArray() is not [var card] || card.P("Id").Value()!=id ||
           before.P("Military").List("OwnArmies").Where(b=>b.P("ArmyGuid").Value()==id).ToArray() is not [var army] ||
           army.I("OwnerEmpireIndex")!=e)return null;
        int x=army.I("Column"),y=army.I("Row"),tile=army.I("TileIndex");
        if(x<0 || y<0 || x>=width || y>=height || tile!=y*width+x || card.I("Column")!=x || card.I("Row")!=y)return null;
        var lines=exact.Split('\n').Select(v=>v.TrimEnd('\r')).ToArray();
        if(lines.Count(v=>v.StartsWith("[Panel page ",StringComparison.Ordinal))!=1 ||
           lines.Count(v=>v.StartsWith("- **Own Army ",StringComparison.Ordinal) ||
             v.StartsWith("## Visible movement range ",StringComparison.Ordinal) || v.StartsWith("## Own armyId=",StringComparison.Ordinal))!=1)return null;
        var result=new PriorPanel(slot,exact.Length,shown.Length,false);
        if(!range)return lines.Count(v=>v.StartsWith($"- **Own Army \u0060armyId={id}\u0060** @ ({x},{y}) ",StringComparison.Ordinal))==1?result:null;
        if(!int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out var horizon) || horizon<=0 ||
           parts[2]!=horizon.ToString(CultureInfo.InvariantCulture) || note.I("Viewer")!=e || note.I("Turn")!=t ||
           note.I("Width")!=width || note.I("Height")!=height || note.I("InputFrame")!=opened || note.I("SearchFrame")>=retired ||
           note.S("Scope")!=Digest(Digest(m.S("GameId"))+Digest(m.S("LoadId"))) ||
           !lines.Contains($"## Visible movement range · {horizon} turn(s) · armyId={id} at ({x},{y})") ||
           !RangeCells(lines,width,height,out var cells) || !lines.Contains($"Listed candidates {cells.Length}.") ||
           lines.Count(v=>v.StartsWith("Listed candidates ",StringComparison.Ordinal))!=1 ||
           !VerifiedRange(lines,note,cells,width,opened,horizon,id,tile))return null;
        // Do not call RangeAudit or register this as a current movement input.
        return result with{SearchFrame=note.I("SearchFrame")};
    }
}
