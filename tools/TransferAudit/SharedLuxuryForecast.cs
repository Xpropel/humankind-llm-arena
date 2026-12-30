using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reproduce BuyoutAsOf.Changed for exactly two city participants and one
    // ordinary district head. A project amount is neither a price nor a payment.
    // The caller already bound the direct luxury ticket and its immediate receiver.
    static string? SharedLuxuryForecast(ActionWitness w,CashPurchase c,J tool)
    {
        if(w.Phase!=1 || !DirectMoneyCandidate(w) || c.Queued || c.Influence!=0 || c.Paid<=0 ||
           c.Tile==null || c.After<0 || c.Before-c.After!=c.Paid ||
           !c.Item.StartsWith("Extension_Wondrous_",StringComparison.Ordinal) ||
           !QueueReceiptKey(tool.S("ReceiptId")) || tool.S("ToolName")!="city_buyout" ||
           !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 || !FieldFalse(tool,"PendingVerification") ||
           !FieldFalse(tool,"IsEndTurnGate") || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
           !LuxuryReceiptProjection(w.Before) || !LuxuryReceiptProjection(w.After) ||
           CashShiftCities(w,out var complete) is not {Count:3} cities || !complete)return null;

        const string category="EmpireWideConstructionParticipation";
        bool Read(J view,decimal funds,out J project,out decimal quote)
        {
            project=default;quote=-1;
            var towns=view.List("Settlements").ToArray();
            var m=view.P("Meta");
            if(towns.Length!=3 || towns.Any(z=>z.S("Status")!="City" || !z.B("IsAbleToProduce") ||
                   !ExactSite(z,z,m.I("WorldWidth"),m.I("WorldHeight"))) ||
               view.At("Economy.FixedPointScale").D()!=1000 || PlayerCash(view)!=funds ||
               view.At("Economy.ResearchNetExact").D()==null ||
               view.P("WondersAndProjects").List("EmpireWideConstructions")
                 .Where(p=>p.I("EmpireIndex")==w.Seat).Take(2).ToArray() is not [var parent] ||
               parent.S("Status")!="InConstruction" || !parent.B("IsAllocated") || !FieldFalse(parent,"VisibleSiteOnly") ||
               !FieldFalse(parent,"IsFrozen") || parent.P("ProjectReference").ValueKind!=JsonValueKind.String ||
               !parent.B("ParticipantsObserved") || !UpperDigest(parent.S("ProjectReference")) ||
               !MemoryName(parent.S("DefinitionName")) || parent.S("DefinitionName")==parent.S("ParticipationDefinitionName") ||
               !MemoryName(parent.S("ParticipationDefinitionName")) || parent.I("TileIndex")<0 ||
               parent.I("TileIndex")>=(long)m.I("WorldWidth")*m.I("WorldHeight") ||
               parent.I("TileIndex")==c.Tile || parent.P("CostExact").D() is not decimal cost ||
               parent.P("InvestedExact").D() is not decimal invested || invested<0 || invested>=cost)return false;
            var members=parent.List("ParticipatingSettlementGuids").Select(JoinedNumber).ToArray();
            if(members.Length!=2 || !UniquePositive(members) || !members.Contains(c.City))return false;
            var ids=new HashSet<string>(StringComparer.Ordinal){c.Construction};
            int shared=0;
            foreach(var town in towns){
                string city=JoinedNumber(town.P("SettlementGuid"));
                if(OrderedState(view,w.T,w.Seat,city) is not {Rows.Length:>0} q ||
                   q.Rows.Any(row=>JoinedNumber(row.P("ConstructionId"))=="" ||
                       !ids.Add(row.P("ConstructionId").Value()) || row.I("TargetTileIndex")==c.Tile))return false;
                var h=q.Rows[0];var ui=h.P("Presentation");
                if(!FieldFalse(ui,"Frozen") || ui.S("FailureFlags")!="None" || h.S("FailureFlags")!="None")return false;
                if(members.Contains(city)){
                    if(!FitsShared(h,parent) || !Price39(h,"ProductionCost",out _) ||
                       !Price39(h,"InvestedProduction",out _) || !FieldFalse(ui,"MoneyAllowed") ||
                       !FieldFalse(ui,"MoneyAffordable") || h.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Null ||
                       h.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Null ||
                       ui.P("ProductionInvestedExact").D()!=0)return false;
                    shared++;
                }else if(quote>=0 || h.S("Category")!="ExtensionDistrict" || h.I("TargetTileIndex")<0 ||
                    h.S("DefinitionName")==parent.S("ParticipationDefinitionName") || h.I("TargetTileIndex")==parent.I("TileIndex") ||
                    DirectHeadPrice(h,funds) is not decimal price || price<=0)return false;
                else quote=price;
                if(q.Rows.Skip(1).Any(row=>row.S("Category")==category ||
                    row.S("DefinitionName")==parent.S("ParticipationDefinitionName")))return false;
            }
            project=parent;
            return shared==2 && quote>0;
        }
        if(!Read(w.Before,c.Before,out var prior,out var initial) || !Read(w.After,c.After,out var last,out var final) ||
           initial!=final || new[]{"ProjectReference","DefinitionName","ParticipationDefinitionName","TileIndex",
               "CostExact","InvestedExact"}.Any(k=>!SameData(prior.P(k),last.P(k))) ||
           !prior.List("ParticipatingSettlementGuids").Select(JoinedNumber).Order()
               .SequenceEqual(last.List("ParticipatingSettlementGuids").Select(JoinedNumber).Order()))return null;
        foreach(var town in cities.Values){
            string id=JoinedNumber(town.P("SettlementGuid"));
            if(OrderedState(w.Before,w.T,w.Seat,id) is not {} a || OrderedState(w.After,w.T,w.Seat,id) is not {} b ||
               a.Binding!=b.Binding || a.Rows.Zip(b.Rows).Any(pair=>pair.First.S("Category")!=pair.Second.S("Category")))return null;
        }
        return OwnQueueForecast(w.After,w.T,w.Seat,w.Frame,c.After) is {Length:>0} line?line:null;
    }
}
