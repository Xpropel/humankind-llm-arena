using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    const string PlaceShared="start_empire_wide_construction";
    const string PlaceNative="OrderStartEmpireWideConstruction";

    static bool PlaceIntent(J arg,J parameters,int width,int height){
        if(!UniqueKeys(arg) || !UniqueKeys(parameters) || arg.EnumerateObject().Count()!=5 ||
            parameters.EnumerateObject().Count()!=3 || arg.S("op")!="start_shared" ||
            arg.S("item")=="" || arg.S("item")!=parameters.S("constructibleName") ||
            !PositiveId(parameters.S("settlementGuid")) || parameters.S("settlementGuid")!=arg.P("cityId").Value())return false;
        int x=arg.I("x"),y=arg.I("y");
        return x>=0 && x<width && y>=0 && y<height && (long)width*height<=int.MaxValue &&
            arg.P("x").ValueKind==JsonValueKind.Number && arg.P("y").ValueKind==JsonValueKind.Number &&
            parameters.S("tileIndex")==((long)y*width+x).ToString();
    }

    // A remembered tile proves no live occupant or lack of one. Check only
    // a coordinate that this owner could actually choose from a complete
    // public list, a claimed wonder, and the later live project record.
    static bool ClaimedWonderSelection(ActionWitness w,J city,J current,J offer,J cell,J site)
    {
        var m=w.Before.P("Meta");var n=w.After.P("Meta");var p=w.Parameters;var ticket=w.Primary;
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),tile=cell.I("TileIndex"),area=cell.I("TerritoryIndex");
        string name=p.S("constructibleName"),id=p.S("settlementGuid"),part=site.S("ParticipationDefinitionName");
        if(cell.S("VisibilityState")!="ExploredFogged" || !name.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal) ||
            !MemoryName(name) || !MemoryName(part) || !SuccessfulOrder(ticket) || ticket.I("OutcomeKind")!=1 ||
            ticket.S("OrderType")!=PlaceNative || ticket.S("ActionType")!=PlaceShared || ticket.S("ActionId")=="" ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            m.I("SeatObservationSequence")<1 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} begin || Stamp(n,"CapturedAtUtc") is not {} end || end<=begin ||
            !ExactSite(city,current,width,height) || city.I("TileIndex")!=current.I("TileIndex") ||
            !HasRows(offer,"ValidPlacementTiles") || offer.P("ValidPlacementTilesTruncated").ValueKind!=JsonValueKind.False ||
            offer.S("ValidPlacementTileOrder")!="EngineTerritoryOrder" || offer.P("ValidPlacementTilesLimit").Known())return false;
        var list=offer.List("ValidPlacementTiles").ToArray();
        if(list.Length==0 || list.Length!=offer.I("ValidPlacementTilesTotalCount") ||
            list.Any(c=>!ExactSite(c,c,width,height)) || list.Select(c=>c.I("TileIndex")).Distinct().Count()!=list.Length ||
            list.Where(c=>c.I("TileIndex")==tile).ToArray() is not [var selected] ||
            selected.P("Showable").ValueKind==JsonValueKind.False || selected.I("Column")!=cell.I("Column") ||
            selected.I("Row")!=cell.I("Row"))return false;
        bool VisibleScope(J v,bool initial){
            var meta=v.P("Meta");var map=v.P("Map");
            if(!meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !map.B("HexTilesIncluded") ||
                map.List("ExploredHexTiles").Where(q=>q.I("TileIndex")==tile).Take(2).ToArray() is not [var h] ||
                !ExactSite(h,cell,width,height) || h.I("TerritoryIndex")!=area ||
                h.S("VisibilityState")!=(initial?"ExploredFogged":"LiveVisible") ||
                map.List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==area).Take(2).ToArray() is not [var territory] ||
                territory.I("OwnerEmpireIndex")!=w.Seat || territory.P("SettlementGuid").Value()!=id ||
                territory.I("SettlementCenterTileIndex")!=city.I("TileIndex") ||
                v.P("WondersAndProjects").List("ArtificialWonders").Where(x=>x.S("DefinitionName")==name ||
                    x.S("ParticipationDefinitionName")==part).Take(2).ToArray() is not [var card] ||
                card.S("DefinitionName")!=name || card.S("ParticipationDefinitionName")!=part ||
                card.I("ClaimedByEmpireIndex")!=w.Seat || card.I("ClaimerEmpireIndex")!=w.Seat ||
                card.I("CurrentEmpireIndex")!=w.Seat || card.P("BuiltTileIndex").D()!=(initial?-1:tile) ||
                card.P("Column").D()!=(initial?-1:cell.I("Column")) || card.P("Row").D()!=(initial?-1:cell.I("Row")) ||
                card.S("Status")!=(initial?"Claimed":"InConstruction"))return false;
            return true;
        }
        return VisibleScope(w.Before,true) && VisibleScope(w.After,false);
    }

    // A new project on an empty allocation slot with no city enrolled yet.
    // Do not generalize the proof to games that automatically enroll a city.
    static J EmptyPlacement(ActionWitness w)
    {
        J b=w.Before,f=w.After,p=w.Parameters,m=b.P("Meta"),n=f.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(w.Kind!=PlaceShared || w.Order!=PlaceNative || w.Seat<0 || w.T<=0 ||
            w.Seat!=m.I("EmpireIndex") || w.Seat!=n.I("EmpireIndex") || m.I("Turn")!=w.T || n.I("Turn")!=w.T ||
            m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame || n.I("SandboxFrame")!=w.Frame ||
            width!=n.I("WorldWidth") || height!=n.I("WorldHeight") || !PlaceIntent(w.Args,p,width,height))return default;
        int tile=w.Args.I("y")*width+w.Args.I("x");
        string id=p.S("settlementGuid"),name=p.S("constructibleName");
        J Unique(IEnumerable<J> rows)=>rows.Take(2).ToArray() is [var single]?single:default;
        J Town(J z)=>Unique(z.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id));
        var old=Town(b);var city=Town(f);
        bool Bound(J c)=>c.S("Status")=="City" && HasRows(c,"ConstructionQueue") &&
            c.I("ObservedConstructionQueueLength")==c.List("ConstructionQueue").Count() &&
            UniquePositive(c.List("ConstructionQueue").Select(x=>x.P("ConstructionId").Value())) &&
            c.List("ConstructionQueue").Select((x,i)=>x.I("QueueIndex")==i && x.S("DefinitionName")!="" &&
                x.P("TargetTileIndex").D()>=-1).All(x=>x);
        static (string,string,int) Row(J r)=>(r.P("ConstructionId").Value(),r.S("DefinitionName"),r.I("TargetTileIndex"));
        if(!Bound(old) || !Bound(city) || !old.List("ConstructionQueue").Select(Row).SequenceEqual(city.List("ConstructionQueue").Select(Row)))return default;
        var offer=Unique(old.List("AvailableConstructions").Where(x=>x.S("DefinitionName")==name));
        if(!offer.B("IsAvailable") || !offer.B("IsPositionable") || !offer.B("IsEmpireWideConstruction") ||
            offer.P("IsSharedParticipation").ValueKind!=JsonValueKind.False)return default;
        var cell=Unique(b.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile));
        if(cell.S("VisibilityState") is not ("LiveVisible" or "ExploredFogged") || cell.I("Column")!=w.Args.I("x") || cell.I("Row")!=w.Args.I("y") ||
            cell.I("TerritoryIndex")<0)return default;
        var area=Unique(b.P("Map").List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==cell.I("TerritoryIndex")));
        if(area.I("OwnerEmpireIndex")!=w.Seat || area.P("SettlementGuid").Value()!=id)return default;
        var prior=b.P("WondersAndProjects");var next=f.P("WondersAndProjects");
        const string sites="EmpireWideConstructions";
        if(!HasRows(prior,sites) || !HasRows(next,sites))return default;
        bool Candidate(J x)=>x.I("EmpireIndex")==w.Seat && x.B("IsAllocated") &&
            (x.S("DefinitionName")==name || x.I("TileIndex")==tile);
        var site=Unique(next.List(sites).Where(Candidate));
        bool nationalProject=!offer.B("IsArtificialWonder") && name.StartsWith("Extension_NationalProject_",StringComparison.Ordinal);
        if(prior.List(sites).Any(Candidate) || site.S("DefinitionName")!=name || site.I("TileIndex")!=tile ||
            site.S("Status")!="InConstruction" || site.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False ||
            site.P("IsFrozen").ValueKind!=JsonValueKind.False || site.S("ProjectReference").Length!=64 ||
            !site.S("ProjectReference").All(char.IsAsciiHexDigit) || site.P("CostExact").D() is not decimal siteCost || siteCost<=0 ||
            site.P("InvestedExact").D() is not decimal siteInv ||
            (nationalProject ? (siteInv<0 || siteInv>=siteCost) : siteInv!=0) ||
            site.P("ProductionGainPerTurnExact").D()!=0 ||
            !site.B("ParticipantsObserved") || !HasRows(site,"ParticipatingSettlementGuids") ||
            site.List("ParticipatingSettlementGuids").Any())return default;
        var part=site.S("ParticipationDefinitionName");
        if(part=="" || part==name || next.List(sites).Count(x=>x.I("EmpireIndex")==w.Seat &&
            x.B("IsAllocated") && x.S("ParticipationDefinitionName")==part)!=1 ||
            prior.List(sites).Any(x=>x.I("EmpireIndex")==w.Seat && x.B("IsAllocated") && x.S("ParticipationDefinitionName")==part) ||
            f.List("Settlements").Any(c=>c.List("ConstructionQueue").Any(x=>x.S("DefinitionName")==part)))return default;
        if(cell.S("VisibilityState")=="ExploredFogged" && !ClaimedWonderSelection(w,old,city,offer,cell,site))return default;
        return site;
    }

    static bool DirectPlacement(J before,J after,J site,int seat,int unit){
        if(!site.Known() || seat<0 || unit<=0 || !HasRows(before,"Projects") || !HasRows(after,"Projects") ||
            before.I("Seat")!=seat || after.I("Seat")!=seat || before.I("ProjectReadback")!=1 || after.I("ProjectReadback")!=1)return false;
        bool Bound(J x)=>x.P("Observed").B("VerifiedSlot") && x.P("Observed").I("Seat")==seat &&
            x.P("Observed").S("Project")!="" && x.P("Observed").S("Participation")!="" && x.P("Observed").I("Tile")>=0;
        bool Related(J x)=>x.At("Observed.Project").Value()==site.S("DefinitionName") ||
            x.At("Observed.Participation").Value()==site.S("ParticipationDefinitionName") ||
            x.At("Observed.Tile").D()==site.P("TileIndex").D();
        if(!before.List("Projects").All(Bound) || !after.List("Projects").All(Bound) ||
            before.List("Projects").Any(Related) || after.List("Projects").Where(Related).Take(2).ToArray() is not [var direct] ||
            !HasRows(direct,"Contributors") || direct.List("Contributors").Any())return false;
        var raw=direct.P("Observed");
        bool nationalProject=site.S("DefinitionName").StartsWith("Extension_NationalProject_",StringComparison.Ordinal);
        return raw.S("Project")==site.S("DefinitionName") && raw.S("Participation")==site.S("ParticipationDefinitionName") &&
            raw.I("Tile")==site.I("TileIndex") && raw.S("Status")==site.S("Status") &&
            site.P("CostExact").D() is decimal cost && cost>0 &&
            site.P("InvestedExact").D() is decimal inv && (nationalProject ? (inv>=0 && inv<cost) : inv==0) &&
            NativeDecimal(raw.P("Cost"),unit)==cost && NativeDecimal(raw.P("Invested"),unit)==inv;
    }
    static TargetAssessment SiteTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        var project=EmptyPlacement(w);
        if(!project.Known())return Unread("OutsideEmptySiteRule");
        if(a.Actual.I("ProjectReadback")!=1 || b.Actual.I("ProjectReadback")!=1)return Unread("NoProjectChannel");
        var city=EconomicTarget(w,a,b);
        if(city.State!="Match")return city;
        bool remembered=w.Before.P("Map").List("ExploredHexTiles").Any(x=>x.I("TileIndex")==project.I("TileIndex") &&
            x.S("VisibilityState")=="ExploredFogged");
        return Observed(DirectPlacement(a.Actual,b.Actual,project,w.Seat,a.Scale),
            remembered?"OwnerListedWonderThenLiveProject":"PlacedProjectWithoutParticipation");
    }
    static bool SitePrinted(ActionWitness w,J site){
        if(!site.Known() || site.P("CostExact").D() is not decimal cost || cost<=0 ||
            site.P("InvestedExact").D() is not decimal invested || invested<0 || invested>=cost)return false;
        if(!site.S("DefinitionName").StartsWith("Extension_NationalProject_",StringComparison.Ordinal) && invested!=0)return false;
        string expected=$"Shared site | F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | E{w.Seat} | city {w.Parameters.S("settlementGuid")} | "+
            $"{site.S("DefinitionName")} at ({w.Args.I("x")},{w.Args.I("y")}) | InConstruction | invested {Number(invested)}/{Number(cost)} | "+
            "participants 0 | rate 0/t | timer unavailable | Queue unchanged. Placement confirmed. This city has no participation row.";
        var lines=w.Body.Split('\n').Where(x=>x.Contains("Shared site |")).Take(2).ToArray();
        if(lines is not [var line] || !line.Trim().StartsWith(expected,StringComparison.Ordinal))return false;
        string extra=line.Trim()[expected.Length..];
        var offer=w.After.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==w.Parameters.S("settlementGuid"))
            .SelectMany(x=>x.List("AvailableConstructions")).Where(x=>x.S("DefinitionName")==site.S("ParticipationDefinitionName")).ToArray();
        return extra==" Check the city's current project catalog before contributing." ||
            offer is [var item] && item.B("IsAvailable") && item.B("IsSharedParticipation") &&
            extra==$" To contribute here use city_queue(cityId=\"{w.Parameters.S("settlementGuid")}\",op=\"shared\",item=\"{site.S("ParticipationDefinitionName")}\").";
    }
    void CheckSite(ActionWitness w,J pre,J post,int position,int length)
    {
        var site=EmptyPlacement(w);
        bool order=position==0 && length==1 && pre.I("ItemIndex")==1 && post.I("ItemIndex")==1 &&
            pre.I("BatchTotal")==1 && post.I("BatchTotal")==1 && pre.S("BatchId")!="" &&
            pre.S("BatchId")==post.S("BatchId") && pre.S("BatchId")==post.S("ActionId") &&
            pre.S("NativeOrder")==PlaceNative && post.S("NativeOrder")==PlaceNative &&
            pre.S("Disposition")=="pre_action" && post.S("Disposition")=="confirmed";
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Site.Initial","yes",order && site.Known()?"yes":"no");
        bool shown=w.Body.Split("Matched replies 1.").Length==2 &&
            w.Body.Split($"Confirmed {PlaceShared} in frame {w.Frame}.").Length==2 && SitePrinted(w,site);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Site.Detail","yes",shown?"yes":"no",w.Delivery);
    }
}