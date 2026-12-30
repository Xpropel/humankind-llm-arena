using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record LaterProjection(string Site,int Frame,int Revision,decimal Original,decimal Player,decimal Later,
        long DelayTicks,string Result,string Sha256);
    // Diagnostic only. Take the immediate next published revision, even when
    // it still disagrees. Never replace the original projection or score it.
    static LaterProjection? CompareLaterFaith(IReadOnlyList<J> group,J sample,J view,int seat,string field)
    {
        var found=Regex.Match(field,@"^Site([1-9][0-9]{0,19})\.(Yields\.)?Faith\z",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!found.Success || !PositiveId(found.Groups[1].Value))return null;
        string id=found.Groups[1].Value;
        var meta=view.P("Meta");int f=meta.I("SandboxFrame"),turn=meta.I("Turn");
        int k=sample.I("Revision"),scale=sample.I("One");
        if(f<0 || seat<0 || turn<1 || meta.I("EmpireIndex")!=seat || meta.S("GameId")=="" || meta.S("LoadId")=="" ||
            Stamp(meta,"CapturedAtUtc") is not {} at || k<0 || k>=group.Count-1 || RevisionFor(group,at)!=k ||
            group[k].GetRawText()!=sample.GetRawText() || scale<=0 || view.At("Economy.FixedPointScale").D()!=scale)return null;
        var next=group[k+1];
        if(next.I("Revision")!=k+1 || Stamp(next,"BeganUtc") is not {} began || began<=at ||
            Stamp(next,"Utc") is not {} end || end<began ||
            view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).ToArray() is not [var town] ||
            town.S("Status")!="City" || town.At("LiveMeasures.ExactYields.Faith").D() is not decimal shown ||
            town.At("Yields.Faith").D() is not decimal mirror || (float)shown!=(float)mirror)return null;
        decimal? Projection(J row){
            if(row.S("Game")!=meta.S("GameId") || row.S("Load")!=meta.S("LoadId") ||
                row.I("Turn")!=turn || row.I("Frame")!=f || row.I("One")!=scale ||
                row.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var actor] ||
                actor.At("Simulation.Seat").D()!=seat || !PublishedAt(actor.P("Simulation").I("Frame"),f) ||
                actor.List("OwnSites").Where(x=>x.P("Id").Value()==id).Take(2).ToArray() is not [var site] ||
                site.S("Status")!=town.S("Status") || !ExactSite(site,town,meta.I("WorldWidth"),meta.I("WorldHeight")) ||
                site.I("TileIndex")!=town.I("TileIndex"))return null;
            return NativeDecimal(site.At("Measures.Faith"),scale);
        }
        if(Projection(sample) is not decimal first || first==shown || Projection(next) is not decimal later)return null;
        return new(id,f,k+1,first,shown,later,(began-at).Ticks,
            later==shown?"LaterMatchesPlayer":later==first?"LaterStillDiffers":"LaterThirdValue",Digest(next.GetRawText()));
    }

    static void LaterFaithControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        var at=DateTimeOffset.UnixEpoch.AddSeconds(5);
        J Snapshot(int revision,int value)=>JsonSerializer.SerializeToElement(new{
            Turn=13,Frame=90,Game="g",Load="l",One=1000,Revision=revision,
            BeganUtc=at.AddMilliseconds(50*revision-20),Utc=at.AddMilliseconds(50*revision-10),
            Seats=new[]{new{Seat=3,Simulation=new{Seat=3,Frame=91},OwnSites=new[]{new{Id=757,Status="City",Column=1,Row=2,
                TileIndex=21,Measures=new{Faith=value}}}}}});
        var v=JsonSerializer.SerializeToElement(new{Meta=new{Turn=13,EmpireIndex=3,SandboxFrame=90,WorldWidth=10,WorldHeight=7,
            GameId="g",LoadId="l",CapturedAtUtc=at},Economy=new{FixedPointScale=1000},
            Settlements=new[]{new{SettlementGuid=757,Status="City",Column=1,Row=2,TileIndex=21,
                LiveMeasures=new{ExactYields=new{Faith=6m}},Yields=new{Faith=6}}}});
        int idx=0;
        void C(bool ok)=>verify(ok,"81.later.faith."+(++idx));
        var a=Snapshot(0,3000);var b=Snapshot(1,6000);
        LaterProjection? Read(J x,J y,string key="Site757.Faith")=>CompareLaterFaith([a,x],a,y,3,key);
        C(Read(b,v) is {Original:3,Player:6,Later:6,Revision:1,DelayTicks:300000,Result:"LaterMatchesPlayer"});
        C(Read(b,v,"Site757.Yields.Faith")?.Later==6);
        C(Read(Snapshot(1,8000),v)?.Result=="LaterThirdValue");
        C(CompareLaterFaith([a,Snapshot(1,3000),Snapshot(2,6000)],a,v,3,"Site757.Faith")?.Result=="LaterStillDiffers");
        C(Read(b,v,"Site757.Faith\n")==null && Read(b,v,"Site0757.Faith")==null && Read(b,v,"Site757.Money")==null);
        C(CompareLaterFaith([a],a,v,3,"Site757.Faith")==null);
        C(CompareLaterFaith([a,b],a,v,2,"Site757.Faith")==null);
        foreach(var change in new Action<JsonNode>[]{
            x=>x["Frame"]=91,x=>x["Turn"]=14,x=>x["One"]=1,x=>x["Load"]="new",x=>x["Game"]="foreign",
            x=>x["Revision"]=2,x=>x["BeganUtc"]=at,x=>x["Utc"]=at.AddSeconds(-2),x=>x["Seats"]![0]!["Seat"]=2,
            x=>x["Seats"]![0]!["Simulation"]!["Frame"]=89,x=>x["Seats"]![0]!["OwnSites"]![0]!["TileIndex"]=22,
            x=>x["Seats"]![0]!["OwnSites"]![0]!["Measures"]!["Faith"]=int.MinValue})
            C(Read(edit(b,change),v)==null);
        C(Read(b,edit(v,x=>x["Settlements"]![0]!["Yields"]!["Faith"]=7))==null);
        C(Read(b,edit(v,x=>x["Meta"]!["CapturedAtUtc"]=at.AddSeconds(1)))==null);
    }
}
