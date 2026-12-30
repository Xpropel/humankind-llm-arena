using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reached only after an exact execution pair and a plain facility mismatch.
    // A menu for the same deposit is not a replacement definition or an offer.
    bool StableLuxuryAddition(ActionWitness w,J pre,J post,Check[] rows,J order,J tool)
    {
        string action=order.S("ActionId");
        bool Index(J x,J v,string stage)=>x.S("Stage")==stage && x.S("ActionId")==action &&
            x.S("ActionType")==w.Kind && x.S("ToolName")=="develop_deposit" &&
            x.I("Turn")==w.T && x.I("Seat")==w.Seat && x.I("SandboxFrame")==v.At("Meta.SandboxFrame").D() &&
            x.S("Sha256") is {Length:64} hash && hash.All(char.IsAsciiHexDigit);
        bool Hit(string stage,string key,int frame)=>rows.Where(r=>r.Stage==stage && r.Key==key).ToArray() is [var hit] &&
            hit.Turn==w.T && hit.Seat==w.Seat && hit.Round==w.Round && hit.Frame==frame && hit.Status=="Match";

        if(w.Kind!="buyout_available_construction" || w.Order!="OrderBuyoutAvailableConstruction" ||
           !Hit("ExecutionPair",w.Kind,w.Frame) || !Hit("ActionFrames",w.Kind,w.Frame) ||
           !Hit("OrderReceipt",w.Kind,-1) || !Hit("OrderReceipt",w.Kind+".Execution",w.Frame) ||
           !Hit("GameEffect","ExtractorSite",w.Frame) || !Hit("ExtractorCost","BothBalances",w.Frame) ||
           rows.Any(r=>(r.Stage is "ExecutionPair" or "OrderReceipt" or "ActionFrames" or "GameEffect" or "ExtractorCost") &&
               r.Status!="Match") || !SuccessfulOrder(order) || action!=tool.S("ToolCallId") ||
           !OwnSingleActionBound(w,order,tool,0,1,"develop_deposit") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !Index(pre,w.Before,"pre_action") || !Index(post,w.After,"post_settle") ||
           pre.I("Seq")<0 || pre.I("Seq")>=post.I("Seq") || pre.S("Sha256").Same(post.S("Sha256")) ||
           !directByView.TryGetValue(pre.S("Sha256"),out var a) || !directByView.TryGetValue(post.S("Sha256"),out var b) ||
           JoinedNumber(w.Before.At("Meta.EmpireGuid")) is not {Length:>0} empire ||
           JoinedNumber(w.After.At("Meta.EmpireGuid"))!=empire ||
           ExtractorOrder(w) is not {Currency:"Money",PaidCash:>0,PaidInfluence:0} c ||
           !c.Initial.Deposit.B("IsStrategic") || !c.Last.Deposit.B("IsStrategic") ||
           !c.Resource.StartsWith("Strategic",StringComparison.Ordinal) || c.Resource.Length<=9 ||
           !c.Resource.Skip(9).All(char.IsAsciiDigit) ||
           c.Initial.Deposit.S("ResourceName")!="Resource"+c.Resource[9..] || c.Item!="Extension_Base_"+c.Resource ||
           c.Initial.Deposit.P("MoneyTotalExact").D()!=c.PaidCash || c.Initial.Money-c.Last.Money!=c.PaidCash ||
           c.Initial.Influence!=c.Last.Influence || c.Initial.Own<=0 || c.Initial.Own!=c.Initial.Total ||
           c.Last.Own<=c.Initial.Own || c.Last.Own!=c.Last.Total ||
           !SameData(c.Initial.Home.P("MainTerritoryIndex"),c.Last.Home.P("MainTerritoryIndex")) ||
           !Areas(c.Initial.Home,"AttachedTerritoryIndices",out var oldLand) ||
           !Areas(c.Last.Home,"AttachedTerritoryIndices",out var newLand) || !oldLand.SequenceEqual(newLand) ||
           ExtractorSetFailure(w,a,b,c)!=null)return false;

        var start=Identified(a.Actual,"Settlements",c.Place);
        var end=Identified(b.Actual,"Settlements",c.Place);
        if(NewExtractorAtSelectedSite(start,end,b,c).State!="Match" ||
           !StableLuxuryEndpoint(w.Before,a,c,c.Initial,false,out var before) ||
           !StableLuxuryEndpoint(w.After,b,c,c.Last,true,out var after))return false;
        return before.Count>0 && before.Count==after.Count &&
            before.All(p=>after.TryGetValue(p.Key,out var q) && q.Deposit==p.Value.Deposit &&
                SameData(q.Native,p.Value.Native));
    }

    static bool StableLuxuryEndpoint(J view,SimulationWitness s,AppliedSite c,ResourceSite side,bool built,
        out Dictionary<string,(J Native,int Deposit)> different)
    {
        different=new(StringComparer.Ordinal);
        var home=side.Home;var sim=s.Actual;var snapshot=s.Snapshot;
        var city=Identified(sim,"Settlements",c.Place);var economy=view.P("Economy");
        int width=s.Width,height=s.Height;
        if(!UniqueKeys(view) || !UniqueKeys(sim) || home.S("Status")!="City" ||
           sim.I("RegionReadback")!=1 || sim.I("SuspendedIdentityReadback")!=1 ||
           snapshot.I("SuspendedIdentityReadback")!=1 ||
           snapshot.List("Seats").Where(r=>r.I("Seat")==s.Viewer).ToArray() is not [var viewer] ||
           AlignFacility(city,home,economy,width,height,s.Scale)!="Mismatch" ||
           AlignFacility(city,home,economy,width,height,s.Scale,view)!="Match")return false;
        var masks=new List<byte[]>();
        foreach(string key in new[]{"ExploredMask","VisibleMask"}){
            if(viewer.P(key).ValueKind!=JsonValueKind.String || !viewer.P(key).TryGetBytesFromBase64(out var bits) ||
               bits.Length!=((long)width*height+7)/8 || viewer.S(key)!=Convert.ToBase64String(bits))return false;
            masks.Add(bits);
        }

        var towns=view.List("Settlements").ToArray();var claims=new HashSet<int>();
        foreach(var place in sim.List("Settlements")){
            var land=place.P("Land");string id=JoinedNumber(place.P("Id"));
            if(id=="" || !land.B("ReverseLinks") || place.List("UnlistedExtractors").Any() ||
               !Areas(land,"Territories",out var ids) || ids.Any(x=>!claims.Add(x)) ||
               towns.Where(z=>JoinedNumber(z.P("SettlementGuid"))==id).ToArray() is not [var owned] ||
               !ExactSite(place,owned,width,height) || place.S("Status")!=owned.S("Status") ||
               !Areas(owned,"AttachedTerritoryIndices",out var attached) || !ids.SequenceEqual(attached) ||
               !ids.Contains(owned.I("MainTerritoryIndex")) || !HasRows(owned,"Districts") ||
               !HasRows(owned,"DepositDevelopmentOptions") ||
               place.List("Extractors").Any(d=>!ids.Contains(d.I("Territory")) ||
                   d.S("Ledger")==c.Resource && (d.S("Definition")!=c.Item ||
                     NativeDecimal(d.P("DepositAmount"),s.Scale)!=NativeDecimal(d.P("LocalProduced"),s.Scale))))return false;
        }

        // One occupied tile, one deposit and one district identity across the seat.
        bool AtSite(J menu,string guid,bool target){
            int tile=menu.I("TileIndex"),index=menu.I("DepositIndex"),land=menu.I("TerritoryIndex");
            bool Same(J d)=>d.I("TileIndex")==tile || d.I("Column")==menu.I("Column") && d.I("Row")==menu.I("Row");
            var map=view.P("Map");
            if(tile<0 || tile>=(long)width*height || index<0 || !ExactSite(menu,menu,width,height) ||
               masks.Any(bits=>(bits[tile>>3]&(1<<(tile&7)))==0) || towns.Any(Same) ||
               !home.List("AttachedTerritoryIndices").Any(x=>x.D()==land) ||
               map.List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==land).ToArray() is not [var area] ||
               area.I("OwnerEmpireIndex")!=s.Viewer || JoinedNumber(area.P("SettlementGuid"))!=c.Place ||
               area.I("SettlementCenterTileIndex")!=home.I("TileIndex") ||
               towns.SelectMany(t=>t.List("DepositDevelopmentOptions")).Count(d=>Same(d) || d.I("DepositIndex")==index)!=1 ||
               towns.SelectMany(t=>t.List("Districts")).Count(d=>Same(d) || d.P("DistrictGuid").Value()==guid)!=1 ||
               home.List("Districts").Where(Same).ToArray() is not [var card] ||
               !ExactSite(menu,card,width,height) || JoinedNumber(card.P("DistrictGuid"))!=guid ||
               card.S("InactiveFlags")!="None" ||
               map.List("ExploredHexTiles").Where(h=>Same(h) || h.I("ResourceDepositIndex")==index ||
                   h.P("VisibleDistrictGuid").Value()==guid).ToArray() is not [var cell] ||
               !ExactSite(menu,cell,width,height) || cell.S("VisibilityState")!="LiveVisible" ||
               cell.I("TerritoryIndex")!=land || cell.I("ResourceDepositIndex")!=index ||
               cell.S("ResourceDepositName")!=menu.S("ResourceName"))return false;
            if(target && !built)return card.S("DistrictType")=="Exploitation" && card.S("DefinitionName")=="Exploitation" &&
                card.P("ExtractResource").ValueKind==JsonValueKind.Null &&
                cell.P("VisibleDistrictGuid").ValueKind==JsonValueKind.Null &&
                cell.P("DistrictName").ValueKind==JsonValueKind.String && cell.S("DistrictName")=="";
            return card.S("DistrictType")=="Extension" && card.B("ExtractResource") &&
                JoinedNumber(cell.P("VisibleDistrictGuid"))==guid && cell.S("DistrictName")==card.S("DefinitionName");
        }
        if(!AtSite(side.Deposit,c.Last.Facility,true))return false;
        foreach(var row in city.List("Extractors")){
            // AlignFacility(view) has already checked ActualLuxury on every differing row.
            int tile=TileOf(row,s);
            if(home.List("DepositDevelopmentOptions").Where(d=>d.I("TileIndex")==tile).ToArray() is not [var menu])return false;
            if(menu.S("ExtractorDefinitionName")==row.S("Definition"))continue;
            string id=JoinedNumber(row.P("Id")),ledger=row.S("Ledger");
            if(id=="" || id==c.Last.Facility || tile==c.Tile || menu.I("DepositIndex")==side.Deposit.I("DepositIndex") ||
               !ledger.StartsWith("Luxury",StringComparison.Ordinal) || ledger.Length<=6 || !ledger.Skip(6).All(char.IsAsciiDigit) ||
               row.S("Resource")!="Resource"+ledger[6..] || row.S("Resource")==side.Deposit.S("ResourceName") ||
               economy.List("Resources").Where(r=>r.S("Name").Same(ledger) ||
                   r.S("MapResourceName").Same(row.S("Resource"))).ToArray() is not [var resource] ||
               resource.P("IsStrategic").ValueKind!=JsonValueKind.False || !AtSite(menu,id,false) ||
               !different.TryAdd(id,(row,menu.I("DepositIndex"))))return false;
        }
        return different.Count>0;
    }
}
