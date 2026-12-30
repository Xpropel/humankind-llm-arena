using System.Text.Json;
using J=System.Text.Json.JsonElement;

internal sealed partial class Trial
{
    // Pure structural controls. No tool bodies, identifiers from a match, or
    // actor messages are read. Both sets of four positions are permuted.
    static void RunMapEchoBlockControls(Action<bool,string> check)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Parent(params string[] ids)=>Data(new{role="assistant",tool_calls=ids.Select(id=>new{id}).ToArray()});
        J Tool(string id)=>Data(new{role="tool",tool_call_id=id});
        J Index(string id)=>Data(new{ToolCallId=id});
        J Doc(params J[] rows)=>Data(new{messages=rows});
        string[] ids=["a","b","c","d"];
        J[] issued=ids.Select(Index).ToArray();
        var legal=ids.SelectMany(a=>ids.Where(b=>b!=a).SelectMany(b=>ids.Where(c=>c!=a && c!=b)
            .Select(c=>new[]{a,b,c,ids.Single(d=>d!=a && d!=b && d!=c)}))).ToArray();
        J ctx=Data(new{role="user"});
        int accepted=0,broken=0;
        foreach(var order in legal)foreach(var emission in legal){
            var h=Parent(order);
            var delivered=emission.Select(Tool).ToArray();
            if(SameMapEchoBlock(Doc([Parent("old"),Tool("old"),h,..delivered,ctx]),issued))accepted++;
            for(int insert=0;insert<4;insert++){
                J[] contents=[h,..delivered.Take(insert),ctx,..delivered.Skip(insert)];
                if(SameMapEchoBlock(Doc(contents),issued))broken++;
            }
        }
        check(legal.Length==24 && accepted==576,"163.map-group.576-permutations");
        check(broken==0,"163.map-group.2304-interruptions");
        var p=Parent(ids);var a=Tool("a");var b=Tool("b");var c=Tool("c");var d=Tool("d");
        check(!SameMapEchoBlock(Doc(a,b,c,d,p),issued),"163.map-group.before");
        check(!SameMapEchoBlock(Doc(p,p,a,b,c,d),issued),"163.map-group.reused");
        check(!SameMapEchoBlock(Doc(Parent("a","b"),Parent("c","d"),a,b,c,d),issued),"163.map-group.split");
        check(!SameMapEchoBlock(Doc(Parent("a","b","c","d","e"),a,b,c,d),issued),"163.map-group.extra");
        check(!SameMapEchoBlock(Doc(p,a,b,c),issued),"163.map-group.short");
        check(!SameMapEchoBlock(Doc(p,a,b,b,d),issued),"163.map-group.duplicate");
        check(!SameMapEchoBlock(Doc(p,a,b,Tool("e"),d),issued),"163.map-group.foreign");
        check(!SameMapEchoBlock(Doc(p,a,b,c,d),[Index("a"),Index("a"),Index("c"),Index("d")]),"163.map-group.ledger-repeat");
        check(!SameMapEchoBlock(Doc(p,a,b,c,d),[Index("a"),Index("b"),Index("c"),Index("")]),"163.map-group.ledger-empty");
        check(!SameMapEchoBlock(Doc(Parent("a"),a),[Index("a")]),"163.map-group.no-peer");
    }
}
