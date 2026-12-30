using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void IndexControls(Action<bool,string> verify)
    {
        string head="### Exact | Camp cityId=736 @ (47,26)";
        string older="Pop=0/4 | Stability=0% → 40% Unrest | F/I/M/S=12/2/0/0, Influence=+1 (source sum), Faith=0, Growth=12";
        string detail="Pop=0/4 | Stability=0% (Unrest) → target 40% (Contentment) | F/I/M/S=12/2/0/0, Influence=+1 (source sum), Faith=0";
        string box="NetFood=12/t | GrowthBox=0/100 | StockDelta=+76.4/t";
        string body=$"[Panel input T1 E2 F83]\n[Panel page 1/1]\n## Your settlements | T1 | E2 | 1 records\n{head}\n{older}";
        J Data(object a)=>JsonSerializer.SerializeToElement(a);
        J Tool(string hash,int f=83,string target="")=>Data(new{ToolName="view_panel",Turn=1,EmpireIndex=2,Succeeded=true,
            ArgumentsJson=JsonSerializer.Serialize(new{tab="cities",targetId=target}),
            Delivery=new{InputFrame=83,ReturnedFrame=f,BodySha256=hash}});
        bool Page(J tool,string b)=>IndexPage(tool,b,2,1,83)!=null;
        string hash=Digest(body);var tool=Tool(hash);
        verify(Page(tool,body) && !Page(tool,body+" ") && !Page(Tool(hash,84),body),"20.index.bind");
        verify(!Page(Tool(hash,83,"736"),body) && !Page(tool,body.Replace("F83","F82")),"20.index.source");
        string foreign=body.Replace("E2","E1");
        verify(!Page(Tool(Digest(foreign)),foreign),"20.index.viewer");
        var h=Headers([head]);
        J Site(int ix=47,string status="Camp")=>Data(new{Id=736,Column=ix,Row=26,Status=status});
        J Simulator(int f=84)=>Data(new{Seat=2,Frame=f,EconomicReadback=1,Settlements=new[]{Site()}});
        J Projection(params J[] items)=>Data(new{Seat=2,OwnSites=items});
        verify(h is [{Id:"736",X:47,Y:26,Status:"Camp"}] && BindSite(h[0],Simulator(),Projection(Site()),2,83),"20.index.header");
        verify(!BindSite(h[0],Simulator(83),Projection(Site()),2,83) && !BindSite(h[0],Simulator(),Projection(Site(48)),2,83),"20.index.clock-tile");
        verify(!BindSite(h[0],Simulator(),Projection(Site(),Site()),2,83) && !BindSite(h[0],Simulator(),Projection(Site(47,"City")),2,83),"20.index.ambiguous");
        verify(IndexLines([older]) is {Label:"NetOnly",Values:["0","4","0","40","12","2","0","0","0","12"]},"20.index.net-only");
        verify(IndexLines([detail,box]) is {Label:"WithBox",Values:["0","4","0","40","12","2","0","0","0","12","0","100","+76.4"]},"20.index.separate");
        verify(IndexLines([older,box])==null && IndexLines([detail,box,box])==null && IndexLines([detail,older])==null,"20.index.composite");
        verify(IndexLines([detail,box.Replace("+76.4","-0.025")])?.Values[^1]=="-0.025" &&
            IndexLines([detail,box.Replace("+76.4","?")])?.Values[^1]=="?","20.index.negative-and-unknown");
    }
}
