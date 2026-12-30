using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Slice the final player-facing text, after all viewer filters and live proposal enrichment.</summary>
internal static class PanelPages
{
    // Small text chunks are a separate utility. Live view_panel adapters
    // finish through ReadSelection after validating and filtering their data.
    internal const int PageChars = 780;
    private const int CityPageChars = 14000;
    private const int PanelPageChars = 32000;

    internal static bool ReadSelection(string text,string? page,out string result,bool city)
    {
        int max=city?CityPageChars:PanelPageChars;
        // An explicit page must select exactly the same slice as the initial full reply.
        // Changing to 780-character pages midway through a battle duplicates earlier rows.
        return TryRead(text,page??"1",out result,max,"Panel");
    }

    // Reserve space for the same caution on every page of this reading.
    internal static bool ReadTreeSelection(string text,string? page,out string result,bool recheck)
    {
        if (!recheck) return ReadSelection(text,page,out result,false);
        const string note = "Tree uses a separate read. Before edits, compare shown costs, ratios, IDs and zero-based slots with view_panel(tab=\"research\").\n";
        if (!TryRead(text,page ?? "1",out result,PanelPageChars-note.Length,"Panel")) return false;
        result = result.Insert(result.IndexOf('\n')+1,note);
        return true;
    }

    internal static bool TryRead(string text, string? raw, out string result, int pageChars = PageChars, string label = "Panel")
    {
        result = text;
        raw ??= "1";
        if (pageChars < 4) throw new ArgumentOutOfRangeException(nameof(pageChars));
        if (!int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int page) || page <= 0)
        {
            result = "ERROR [InvalidPage]: use a positive integer, starting at page=1.";
            return false;
        }
        return ReadGroups([text],page,out result,pageChars,label);
    }

    // Count rendered rows (including headings and warnings) only after sanitization.
    // No bridge response is reduced to a prefix to fit the tool budget.
    internal static bool TryDefinition(string text, string? raw, int? maxLines, out string result, string? context=null)
    {
        if (!int.TryParse((raw ?? "1").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int page) || page <= 0)
        {
            result = "ERROR [InvalidPage]: use a positive integer, starting at page=1.";
            return false;
        }
        int header = $"[Definition page {int.MaxValue}/{int.MaxValue} | next page={int.MaxValue}]\n".Length;
        // Context travels with every page. A one-row page still needs one row of actual card content.
        bool maxLinesWasOne=maxLines==1;
        int reserved=context==null?0:context.Length+1;
        if(context!=null && (string.IsNullOrWhiteSpace(context) || context.Any(char.IsControl) ||
            context.Length+(maxLines==1?header:0)>DefinitionInspectionCodes.MaxLineChars ||
            reserved>DefinitionInspectionCodes.MaxFormattedChars-header-4)){
            result="ERROR [InvalidPage]: invalid definition context.";
            return false;
        }
        if(context!=null && maxLines>1)maxLines--;
        if(!ReadGroups(Pieces(),page,out result,DefinitionInspectionCodes.MaxFormattedChars-header-reserved,"Definition",requireText:true))return false;
        if(context!=null){
            int end=result.IndexOf('\n');
            result=maxLinesWasOne ? result.Insert(end," "+context) : result.Insert(end+1,context+"\n");
        }
        return true;

        IEnumerable<string> Pieces()
        {
            int start = 0, count = 0;
            if (maxLines > 0)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] != '\n' || ++count < maxLines) continue;
                    yield return text[start..(i + 1)];
                    start = i + 1;
                    count = 0;
                }
            }
            if (start < text.Length || start == 0) yield return text[start..];
        }
    }

    // Preserve semantic breaks (e.g. 6 technologies, 8 messages) and split any very
    // large group. An ordinary page=2 call can reach the next group, even when
    // group 1 fits into a single text page.
    internal static bool TryGroup(IEnumerable<string> source,string? raw,out string result)
    {
        if (int.TryParse((raw??"1").Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int page) && page>0)
            return ReadGroups(source,page,out result,PanelPageChars,"Panel");
        result="ERROR [InvalidPage]: use a positive integer, starting at page=1.";
        return false;
    }

    private static bool ReadGroups(IEnumerable<string> source,int page,out string result,int pageChars,string label,
        bool requireText=false)
    {
        int total=0, nextPage=0, lastText=0;
        bool blankSeen=false;
        string? slice=null;
        foreach (string part in source)
            foreach (string value in Split(part,pageChars))
            {
                // Keep physical page numbers. A heading or repeated city caption is not card content.
                total++;
                if(requireText && string.IsNullOrWhiteSpace(value)){blankSeen=true;continue;}
                if(total==page)slice=value;
                else if(total>page && nextPage==0)nextPage=total;
                lastText=total;
            }
        if(blankSeen && slice==null)
        {
            string issue=page<=total?$"Definition page {page}/{total} is blank.":$"Definition page {page} exceeds {total}.";
            string hint=nextPage>0?$"Keep the same selection and maxLines. Use next page={nextPage}."
                :lastText>0?$"No later text. The last page with text is page={lastText}."
                :"No text in this selection. Stop paging.";
            result=$"ERROR [InvalidPage]: {issue} {hint}";
            return false;
        }
        if (slice==null)
        {
            result=total switch
            {
                0=>"ERROR [InvalidPage]: this selection has no pages.",
                1=>"ERROR [InvalidPage]: this selection has 1 page(s). Omit page or use page=1 with the same selection.",
                _=>$"ERROR [InvalidPage]: this selection has {total} page(s). Keep the same selection and use page=1 through {total}."
            };
            return false;
        }
        string next=nextPage>0?$" | next page={nextPage}":"";
        string scope=label=="Manual"?" | chapter page (not tool round)":"";
        result=$"[{label} page {page}/{total}{next}{scope}]\n"+slice;
        return true;
    }

    private static IEnumerable<string> Split(string text,int pageChars)
    {
        int start = 0;
        while (text.Length - start > pageChars)
        {
            int end = start + pageChars;
            int line = text.LastIndexOf('\n', end - 1, pageChars / 2);
            if (line >= 0) end = line + 1;
            if (char.IsHighSurrogate(text[end-1]) && char.IsLowSurrogate(text[end])) end--;
            if (text[end-1] == '\r' && text[end] == '\n') end--;
            yield return text[start..end];
            start = end;
        }
        yield return text[start..];
    }
}
