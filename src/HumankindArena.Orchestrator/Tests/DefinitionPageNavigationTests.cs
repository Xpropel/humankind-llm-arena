using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDefinitionPageNavigationTests(Action<string,Action> Run)
    {
        string Read(string source,string? page,int? cap,string? context=null)
        {
            bool ok=PanelPages.TryDefinition(source,page,cap,out var value,context);
            Assert(ok && value.Length<=DefinitionInspectionCodes.MaxFormattedChars &&
                value.StartsWith("[Definition page ",StringComparison.Ordinal),"Definition text missing or over budget.");
            return value;
        }
        string Denied(string source,string? page,int? cap,string? context=null)
        {
            bool ok=PanelPages.TryDefinition(source,page,cap,out var value,context);
            Assert(!ok && value.StartsWith("ERROR [InvalidPage]: ",StringComparison.Ordinal) &&
                !value.Contains('\n') && value.Length<=DefinitionInspectionCodes.MaxLineChars,
                "An empty page was reported as a card, redirected or exceeded the line budget.");
            return value;
        }

        Run("Definition paging skips the actual first group separator and signs the requested page only",()=>
        {
            var view=Batch2BaseView(1);
            var dto=new DefinitionInspectionDto{Succeeded=true,Source=DefinitionInspectionCodes.SourceEngine,
                DefinitionType="technology",DefinitionName="Technology_Separator",ViewerEmpireIndex=1,Turn=view.Meta.Turn,
                Groups=[new(){Context="Definition",ConditionIndex=-1,SimpleEffectLines=["Visible effect"]}]};
            var q=DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionType",dto.DefinitionType},
                {"definitionName",dto.DefinitionName},{"page","4"},{"maxLines","1"}},view);
            Assert(q.Request?.MaxLines==1,"A valid explicit page never reached the pager.");
            string card=DefinitionInspectFormatter.FormatResult(dto,view,false);
            string newline=card.Contains("\r\n")?"\r\n":"\n";
            var rows=card.Split(newline,StringSplitOptions.None);int total=rows.Length;
            Assert(total>=6 && rows[2].StartsWith("- Viewer=") && rows[3]=="" && rows[4].StartsWith("### [1]"),
                "Expected a real rendered separator.");
            string page3=Read(card,"3",1),error=Denied(card,"4",1);
            Assert(page3==$"[Definition page 3/{total} | next page=5]\n"+rows[2]+newline &&
                error.Contains($"page 4/{total} is blank.") && error.Contains("next page=5") &&
                !error.Contains(dto.DefinitionName) && !error.Contains("Visible effect") &&
                Read(card,"5",1)==$"[Definition page 5/{total} | next page=6]\n"+rows[4]+newline,
                "Skipped the wrong row or returned an adjacent card on the failed selection.");
            string oldHeader=$"[Definition page 4/{total} | next page=5]";
            var old=ToolDeliveryProof.Capture(oldHeader+"\n"+newline,1,view.Meta.Turn,view,view,"inspect_definition");
            var current=ToolDeliveryProof.Capture(error,1,view.Meta.Turn,view,view,"inspect_definition");
            Assert(old!=null && old.BodyChars==oldHeader.Length && old.HasFullBody(oldHeader) &&
                current!=null && current.HasFullBody(error) && !current.HasFullBody(page3) && !old.HasFullBody(error),
                "A formatting-only legacy receipt was confused with a new card or denial.");
        });

        Run("Definition paging preserves page indices, line endings, leading gaps and the physical last page",()=>
        {
            const string card="A\r\n\n\t \r\n\u00a0\nB\n\n  ";
            Assert(Read(card,null,1)=="[Definition page 1/7 | next page=5]\nA\r\n" &&
                Read(card,"5",1)=="[Definition page 5/7]\nB\n","Empty runs changed the selected text or advertised a blank tail.");
            foreach(int n in new[]{2,3,4})
                Assert(Denied(card,n.ToString(),1).EndsWith("Use next page=5."),"Wrong next readable page.");
            foreach(int n in new[]{6,7,8})
            {
                string issue=Denied(card,n.ToString(),1);
                Assert(issue.Contains("last page with text is page=5.") && !issue.Contains("next page="),
                    "A nonexistent continuation was advertised.");
            }
            Assert(Denied("\r\n\nB",null,1).Contains("next page=3") &&
                Read("\r\n\nB","3",1)=="[Definition page 3/3]\nB","A leading separator silently selected a later page.");
            foreach(string empty in new[]{"","\n","\r\n","\t \r\n\n\u00a0"})
                Assert(Denied(empty,"1",1).EndsWith("Stop paging.") && !Denied(empty,null,null).Contains("next page="),
                    "An empty card advertised another blank read.");
        });

        Run("Definition context never replaces card content or consumes the only display line",()=>
        {
            const string city="- Own settlement contextCityId=11 | E2 T14 | Input F277 | Definition F279.";
            const string source="first\n\nlast";
            Assert(Read(source,"1",1,city)=="[Definition page 1/3 | next page=3] "+city+"\nfirst\n" &&
                Read(source,"3",1,city)=="[Definition page 3/3] "+city+"\nlast" &&
                Read(source,"1",2,city)=="[Definition page 1/3 | next page=3]\n"+city+"\nfirst\n" &&
                Read(source,"3",2,city)=="[Definition page 3/3]\n"+city+"\nlast","Context displaced a physical row.");
            foreach(int limit in new[]{1,2})
            {
                string issue=Denied(source,"2",limit,city);
                Assert(issue.Contains("next page=3") && !issue.Contains(city) && !issue.Contains("first") &&
                    !issue.Contains("last"),"The blank selection returned contextual or adjacent content.");
            }
            Assert(Read(source,"1",3,city)=="[Definition page 1/2 | next page=2]\n"+city+"\nfirst\n\n" &&
                Read(source,"2",3,city)=="[Definition page 2/2]\n"+city+"\nlast",
                "An internal blank was stripped from a nonblank multi-row page.");
            Denied(source,"1",1,city+"\n");
        });

        Run("Definition paging bounds long chunks and skips whitespace after the character split",()=>
        {
            int header=$"[Definition page {int.MaxValue}/{int.MaxValue} | next page={int.MaxValue}]\n".Length;
            string city=new('c',DefinitionInspectionCodes.MaxLineChars-header);
            int limit=DefinitionInspectionCodes.MaxFormattedChars-header-city.Length-1;
            string a=new('a',limit-1),z=new('z',limit);
            string card=a+"🌐\r\n\r\n"+z+"Z";
            Assert(Read(card,"1",1,city)=="[Definition page 1/5 | next page=2] "+city+"\n"+a &&
                Read(card,"2",1,city)=="[Definition page 2/5 | next page=4] "+city+"\n🌐\r\n" &&
                Denied(card,"3",1,city).Contains("next page=4") &&
                Read(card,"4",1,city)=="[Definition page 4/5 | next page=5] "+city+"\n"+z &&
                Read(card,"5",1,city)=="[Definition page 5/5] "+city+"\nZ","Split a surrogate, lost content or exceeded the cap.");
            Denied(card,"1",1,city+"x");
            string spaces=new string(' ',DefinitionInspectionCodes.MaxFormattedChars-header)+"X";
            Assert(Denied(spaces,"1",null).Contains("next page=2") &&
                Read(spaces,"2",null)=="[Definition page 2/2]\nX","Blank character chunk survived unlimited line count.");
        });

        Run("Plain definition pages and non-definition pagers preserve their existing wire bytes",()=>
        {
            const string text="one\ntwo\r\nthree";
            Assert(Read(text,null,null)=="[Definition page 1/1]\n"+text &&
                Read(text,"1",1)=="[Definition page 1/3 | next page=2]\none\n" &&
                Read(text,"2",1)=="[Definition page 2/3 | next page=3]\ntwo\r\n" &&
                Read(text,"3",1)=="[Definition page 3/3]\nthree" &&
                Read(text,"1",500)=="[Definition page 1/1]\n"+text,"Unrelated definition bytes changed.");
            foreach(string page in new[]{"0","-1","1.2","4","2147483648"})Denied(text,page,1);
            Assert(PanelPages.TryGroup(["A","\r\n","C"],"2",out string panel) &&
                panel=="[Panel page 2/3 | next page=3]\n\r\n" &&
                PanelPages.TryRead("\n","1",out string chapter,80,"Manual") &&
                chapter=="[Manual page 1/1 | chapter page (not tool round)]\n\n","Definition-only behavior reached another pager.");
        });

        Run("Definition page instructions follow the returned cursor without increasing the catalog limit",()=>
        {
            var spec=JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["inspect_definition"].OpenAiDefinition);
            var args=spec.GetProperty("function").GetProperty("parameters").GetProperty("properties");
            string cap=args.GetProperty("maxLines").GetProperty("description").GetString()!;
            string page=args.GetProperty("page").GetProperty("description").GetString()!;
            Assert(cap.Contains("1-500") && page.Contains("1-based") && page.Contains("next page=N") &&
                cap.Length+page.Length<=41 && JsonSerializer.Serialize(TurnToolCatalog.AllSpecs.Values
                    .Select(s=>s.OpenAiDefinition).ToList()).Length<=52_000,"Definition pagination hints grew the menu.");
        });
    }
}
