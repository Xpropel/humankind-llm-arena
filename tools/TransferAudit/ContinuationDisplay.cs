using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Menu examples and player flags come from the same view. Their agreement is
    // a projection check only, never evidence that an army moved or reached a tile.
    static string? ContinuationDisplay(J view,J doc,string[] lines,int turn,int seat,int frame)
    {
        const string field="[CanFurtherGoToAction=";
        const string note=" | CanFurtherGoToAction marks the current continuation group. Route flags alone do not confirm movement or arrival.";
        const string armyLine="- **Own Army `armyId=\"";
        var hud=lines.TakeWhile(x=>!x.StartsWith("<!-- LAYER 3:",StringComparison.Ordinal))
            .SkipWhile(x=>!x.StartsWith("## [L2.9] ",StringComparison.Ordinal))
            .TakeWhile(x=>!x.StartsWith("### Diplomacy, Trade,",StringComparison.Ordinal)).ToArray();
        var shown=hud.Where(x=>x.StartsWith(armyLine,StringComparison.Ordinal) && x.Contains(field,StringComparison.Ordinal)).ToArray();
        var notes=hud.Where(x=>x.StartsWith("- T",StringComparison.Ordinal) && x.Contains(" | CanFurtherGoToAction marks",StringComparison.Ordinal)).ToArray();
        if(shown.Length==0 && notes.Length==0)return null;
        const string bad="Mismatch";
        var m=view.P("Meta");string observation=m.P("SeatObservationSequence").Value();
        string header=FormattableString.Invariant($"- T{turn} E{seat} F{frame} O{observation}");
        if(notes.Length!=1 || notes[0]!=header+note || !PositiveId(observation) || turn<=0 || frame<0 ||
           !m.B("IsAlive") || m.I("EmpireIndex")!=seat || m.I("Turn")!=turn || m.I("SandboxFrame")!=frame ||
           m.P("WorldSeed").Known() || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any())return bad;
        var forces=view.P("Military");var own=forces.List("OwnArmies").ToArray();
        if(own.Length==0 || own.Length!=forces.I("OwnArmiesTotalCount") ||
            !UniquePositive(own.Select(a=>a.P("ArmyGuid").Value()).ToArray()))return bad;

        int active=0;
        var eligible=new List<string>();
        foreach(var a in own){
            string id=a.P("ArmyGuid").Value();
            var facts=a.P("OwnCondition");
            if(a.I("OwnerEmpireIndex")!=seat || !UniqueKeys(a) ||
               facts.P("HasGoToAction").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return bad;
            if(!facts.B("HasGoToAction")){
                if(facts.B("CanFurtherGoToAction"))return bad;
                continue;
            }
            active++;
            if(facts.P("CanFurtherGoToAction").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return bad;
            string key=armyLine+id+"\"`** ";
            var selected=hud.Where(x=>x.StartsWith(key,StringComparison.Ordinal)).Take(2).ToArray();
            if(selected.Length!=1 || !selected[0].Contains(", GoTo=`(",StringComparison.Ordinal) ||
               selected[0].IndexOf(field,StringComparison.Ordinal)!=selected[0].LastIndexOf(field,StringComparison.Ordinal) ||
               !selected[0].Contains(" "+field+facts.B("CanFurtherGoToAction")+"]",StringComparison.Ordinal))return bad;
            if(facts.B("CanFurtherGoToAction"))eligible.Add(id);
        }
        if(active!=shown.Length || eligible.Count==0)return bad;
        var menu=MoveMenuState(doc,turn,seat,frame,eligible[0]);
        if(menu is "UpkeepNotShown" or "UnverifiedMenu")return menu;
        if(menu!="InGroupShown")return bad;
        var sample=doc.List("tools").Single(x=>x.At("function.name").Value()=="army_upkeep")
            .At("function.parameters.properties.armyIds").List("examples").SingleOrDefault();
        string expected=string.Join(",",eligible.OrderBy(x=>x.Length).ThenBy(x=>x,StringComparer.Ordinal));
        return sample.Value()==expected ? "Match" : bad;
    }
}
