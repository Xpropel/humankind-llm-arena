using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// The UI tree is sparse. A count, localized name or adjacent numeric ID is never
// a substitute for a player-visible engine definition.
internal sealed record ResearchChoices(string[] Available,string[] Prerequisites)
{
    public static ResearchChoices? Read(EmpireCompleteHumanView view)
    {
        if(!EditableQueueToolHandler.ResearchObservation(view) ||
           view.Technology.AllTechnologies is not {Count:>0} tree)return null;
        var queued=view.Technology.Queue.Select(q=>q.DefinitionName).ToHashSet(StringComparer.Ordinal);
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ready=new List<string>();var linked=new List<string>();
        foreach(var node in tree)
        {
            if(node?.DefinitionName is not {Length:>0 and <=120} name || !ids.Add(name) ||
                name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))return null;
            if(queued.Contains(name) || node.IsInQueue==true || node.IsEraLocked ||
                node.State is "Completed" or "LockedByEra")continue;
            if(node.IsInQueue!=false)return null;
            if(node.State=="Available")ready.Add(name);
            else if(node.State=="LockedByTechnology")linked.Add(name);
            else return null;
        }
        if(ready.Count+linked.Count==0)return null;
        return new(ready.Order(StringComparer.Ordinal).ToArray(),linked.Order(StringComparer.Ordinal).ToArray());
    }

    public string Hint(int limit)
    {
        string Describe(string[] ids)=>ids.Length==0?"none":string.Join(", ",ids.Take(limit))+
            (ids.Length>limit?$" (+{ids.Length-limit} more)":"");
        return $"Available: {Describe(Available)}. Prerequisites required: {Describe(Prerequisites)}. "+
               "Copy IDs exactly, numbering has gaps. Check the research panel for dependencies.";
    }
}
