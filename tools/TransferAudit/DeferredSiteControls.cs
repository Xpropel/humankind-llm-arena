using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DeferredSiteControls(Action<bool,string> verify)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        string hash=new string('a',64);
        var origin=new{Schema=1,ActionId="site",OrderType="OrderArmySettle",ActionAuditHash=hash,GameId="game",LoadId="load",
            Seat=3,OriginTurn=1,OriginPreFrame=92,OriginPostFrame=95,OriginPreSha256=new string('b',64),OriginPostSha256=new string('c',64),
            ArmyGuid=696,TileIndex=1193,ConvertIntoCity=false};
        var row=Data(new{ActionId="site",OrderType="OrderArmySettle",Hash=hash,Turn=1,EmpireIndex=3});
        bool Identical(J p)=>OriginMatches(p,row,Data(new{SandboxFrame=92,Sha256=origin.OriginPreSha256}),
            Data(new{SandboxFrame=95,Sha256=origin.OriginPostSha256}),1193,"696",false,"game","load");
        verify(Identical(Data(origin)) && !Identical(Data(origin with{OrderType="OrderGoToAndSettle"})),"17.deferred.order");
        verify(!Identical(Data(origin with{Seat=0})) && !Identical(Data(origin with{GameId="foreign"})) &&
            !Identical(Data(origin with{LoadId="next"})),"17.deferred.scope");
        verify(!Identical(Data(origin with{ActionAuditHash=origin.OriginPreSha256})) &&
            !Identical(Data(origin with{OriginPostSha256=origin.OriginPreSha256})),"17.deferred.digests");
        verify(!Identical(Data(origin with{TileIndex=1194})) && !Identical(Data(origin with{ArmyGuid=687})) &&
            !Identical(Data(origin with{ConvertIntoCity=true})),"17.deferred.site");
        object Site(int x=53,int id=757)=>new{Column=x,Row=15,Id=id,Status="Camp"};
        SimulationWitness Frame(int f,params object[] items)=>new(1,3,f,76,43,1000,
            Data(new{Seat=3,Frame=f+1,EconomicReadback=1,Settlements=items,Armies=new[]{new{Id=696,Column=53,Row=15}}}),hash);
        var a=Frame(92);var b=Frame(95,Site());
        bool Seen(SimulationWitness p,SimulationWitness q)=>NativeSiteOnArrival(p,q,"696",1193,"757","Camp");
        verify(Seen(a,b) && !Seen(a,b with{Viewer=0}) && !Seen(a,b with{Frame=94}),"17.deferred.clock");
        verify(!Seen(Frame(92,Site()),b) && !Seen(a,Frame(95,Site(),Site(52))) && !Seen(a,Frame(95,Site(53,802))),"17.deferred.unique");
        var time=DateTimeOffset.UnixEpoch;
        var panel=new SitePanel(1,3,16,55,95,45,"757","Camp",53,15,time.AddSeconds(1),hash,true,true);
        bool Delivered(SitePanel p)=>LaterDisclosure(p,3,1,95,54,44,time,"757","Camp",53,15);
        verify(Delivered(panel) && !Delivered(panel with{Captured=time}) && !Delivered(panel with{Observation=44}) &&
            !Delivered(panel with{Sequence=54}),"17.deferred.later");
        verify(!Delivered(panel with{Id="758"}) && !Delivered(panel with{Turn=2}) && !Delivered(panel with{Seat=1}) &&
            !Delivered(panel with{Matched=false}) && !Delivered(panel with{AsOf=false}),"17.deferred.view");
    }
}
