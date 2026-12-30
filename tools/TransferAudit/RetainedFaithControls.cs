using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RetainedFaithControls(Action<bool,string> check)
    {
        void C(bool ok,string name)=>check(ok,"RetainedFaith."+name);
        const string built="Extension_Base_Science";
        var pre=new FaithSide(51,13,1,52,new(14,14,14,3));
        var post=new FaithSide(54,14,0,55,new(14,15,15,3));
        var a=new Dictionary<int,FaithCell>{{30,new(123,"Exploitation",0)},
            {31,new(124,"Extension_Existing",10)},{32,new(125,"Extension_Third",4)}};
        var b=new Dictionary<int,FaithCell>{{32,a[32]},{31,a[31] with{Amount=11}},{30,a[30] with{Kind=built}}};
        bool Bound(FaithSide? left=null,FaithSide? right=null,Dictionary<int,FaithCell>? first=null,
            Dictionary<int,FaithCell>? last=null,int site=30,string name=built)=>
            RetainedFaithWindow(left??pre,right??post,site,name,first??a,last??b);
        C(Bound(),"ReorderedRows");
        C(!Bound(site:31),"WrongSite");
        C(!Bound(name:"Extension_Other"),"WrongProject");
        C(!Bound(left:pre with{Observation=14}),"RepeatedObservation");
        C(!Bound(right:post with{Frame=51,SimulationFrame=52}),"RepeatedFrame");
        C(!Bound(right:post with{SimulationFrame=54}),"WrongTick");
        C(!Bound(left:pre with{AsOfRevision=-1}),"MissingClock");
        C(!Bound(left:pre with{Meters=new(14,14,13,3)}),"OldCityTotal");
        C(!Bound(right:post with{Meters=new(14,15,14,3)}),"NewCityTotal");
        C(!Bound(right:post with{Meters=new(15,15,15,3)}),"NoDifference");
        C(!Bound(right:post with{Meters=new(13,15,15,3)}),"OtherField");
        C(!Bound(right:post with{Meters=new(14,15,15,4)}),"WrongRowCount");
        C(!Bound(right:post with{Meters=new(14,16,16,3)}),"UnaccountedDelta");
        C(!Bound(first:new(a){[30]=a[30] with{Kind="Extension_Local"}}),"NoConversion");
        C(!Bound(last:new(b){[30]=b[30] with{Id=156}}),"TargetReplaced");
        C(!Bound(last:new(b){[31]=b[31] with{Id=157}}),"OtherReplaced");
        C(!Bound(last:new(b){[31]=b[31] with{Kind="Extension_Other"}}),"OtherRenamed");
        C(!Bound(last:new(b){[31]=a[31],[30]=b[30] with{Amount=1}}),"OnlyTarget");
        C(!Bound(last:new(b){[31]=b[31] with{Amount=12},[32]=b[32] with{Amount=3}}),"TwoOthers");
        var moved=new Dictionary<int,FaithCell>(b){[35]=b[31]};moved.Remove(31);
        C(!Bound(last:moved),"TileReplaced");
        C(!Bound(first:new(a){[31]=a[31] with{Id=125}},last:new(b){[31]=b[31] with{Id=125}}),"Duplicate");
        J Row(int n,int seat,int turn=5)=>System.Text.Json.JsonSerializer.SerializeToElement(new{Seq=n,Turn=turn,Seat=seat});
        var opening=Row(7,1);var mid=Row(8,0);var finish=Row(9,1);
        bool Window(params J[] views)=>FaithSeatWindow(views,opening,finish,5,1,4);
        C(Window(opening,mid,finish),"OtherSeatBetween");
        C(FaithSeatWindow([opening,Row(8,1)],opening,Row(8,1),5,1,4),"OwnAdjacent");
        C(!Window(opening,finish),"Gap");
        C(!Window(opening,Row(8,1),finish),"SameSeatBetween");
        C(!Window(opening,Row(8,-1),finish),"NoSeat");
        C(!Window(opening,Row(8,4),finish),"InvalidSeat");
        C(!Window(opening,Row(8,0,6),finish),"WrongTurn");
        C(!Window(opening,mid,mid,finish),"DuplicateIndex");
        C(!Window(opening,mid,Row(9,0)),"OtherEndpoint");
        C(!Window(opening,finish,mid),"Reversed");
        C(!Window(opening,mid,Row(10,1)),"DifferentSequence");
    }
}
