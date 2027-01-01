using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The asset and native price must come from the action id's own execution reply.
    // Only the separate updated balance is read from the trailing player notification.
    static string? BoundBuyoutNotice(ActionWitness w,J tool,CashPurchase x,int start,string? suffix,
        J row=default,int slot=-1,int count=0,Trial? archive=null)
    {
        var p=tool.P("Delivery");var tag=p.P("OrderText");var a=w.Primary;
        var pre=w.Before.P("Meta");var post=w.After.P("Meta");
        if(w.Kind!="buyout_construction" || w.Order!="OrderBuyoutConstructionAt" ||
           !x.Queued || x.Tile is not >=0 || suffix==null || w.Parameters.S("currency")!="Money" ||
           !SuccessfulOrder(a) || a.S("OrderType")!=w.Order || a.S("ActionType")!=w.Kind ||
           a.I("OutcomeKind")!=1 || start!=pre.I("SandboxFrame") || post.I("SandboxFrame")!=w.Frame ||
           !BoundOrderScope(w,tool) || VerifiedBody(p,w.Body)!=w.Body || !UpperDigest(p.S("BodySha256")) ||
           p.P("MovementAlert").Known() || p.P("PanelAlert").Known() || p.P("March").Known() ||
           pre.S("BridgeVersion")=="" || pre.S("BridgeVersion")!=post.S("BridgeVersion") ||
           pre.I("WorldWidth")!=post.I("WorldWidth") || pre.I("WorldHeight")!=post.I("WorldHeight") ||
           pre.I("WorldWidth")<1 || pre.I("WorldHeight")<1 || pre.P("WorldWrap").ValueKind!=post.P("WorldWrap").ValueKind ||
           pre.I("NumberOfMajorEmpires")!=post.I("NumberOfMajorEmpires") || pre.I("NumberOfMajorEmpires")<=w.Seat ||
           !new[]{pre.P("SeatObservationSequence"),post.P("SeatObservationSequence"),p.P("InputObservation"),p.P("ReturnedObservation")}
               .All(n=>n.ValueKind==JsonValueKind.Number && n.TryGetInt64(out _)) ||
           new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()) ||
           w.Body.Any(c=>c!='\n' && (char.IsControl(c)||c is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2)return null;
        string verified=a.S("VerificationMessage").TrimEnd();
        string exact="SUCCESS: "+verified;
        bool framed=tag.ValueKind!=JsonValueKind.Undefined;
        int lead=framed?tag.P("Leading").I("Chars"):w.Body.IndexOf("\n\n",StringComparison.Ordinal)+2;
        if(lead is <4 or >8192 || verified.Length==0 || lead>=w.Body.Length ||
           !w.Body.AsSpan(lead).StartsWith(exact,StringComparison.Ordinal) ||
           !exact.StartsWith("SUCCESS: Native completion confirmed for ",StringComparison.Ordinal) ||
           exact.Contains("- **Updated this turn** ",StringComparison.Ordinal) ||
           BuyoutDetail(exact,x,start,w.Frame,suffix)!=true)return null;
        string head=w.Body[..lead],tail=w.Body[(lead+exact.Length)..];
        if(!EnvelopeNotice(head,true) || tail.Length>0 && !EnvelopeNotice(tail,false) ||
           framed && BoundOrderBody(w,tool)!=exact)return null;
        if((!framed || head.StartsWith(Notice,StringComparison.Ordinal) && head.Contains("Independent People ",StringComparison.Ordinal)) &&
           !BuyoutMinorNotice(w,head))return null;
        // A leading notice has no purchase semantics. Do not isolate a second asset, title, or cash report.
        foreach(string key in new[]{"Native payment ","Native completion confirmed ","Own cityId=","Later cityId=",
                 "Purchased constructionId=","districtId=","Next constructionId=","Treasury ","Treasury=",
                 "District (","Added infrastructure ","produced access ","total access ","Head [","Queue empty",
                 "MoneyPrice=","MoneyAffordable=","Jobs assigned/slots "})
            if(head.Contains(key,StringComparison.OrdinalIgnoreCase)||tail.Contains(key,StringComparison.OrdinalIgnoreCase))return null;
        bool preReadCash=framed && tag.P("Leading").Known() && w.ExactReceiver>tool.I("ProviderCallSequence") &&
            tool.I("ProviderCallSequence")>0 && head.StartsWith("- **Updated this turn** Money=",StringComparison.Ordinal);
        if(preReadCash){
            if(!PreReadCashLeading(w,x.Before,start,head))return null;
        }else if(head==UnavailableScienceLead){
            if(!framed || tail.Length!=0 || !UnavailableScienceBuyout(w,tool,row,slot,count,x,exact) ||
               archive?.ScienceBuyoutClock(w,row,tool)!=true)return null;
        }else if(head.Contains("Updated this turn",StringComparison.OrdinalIgnoreCase) ||
           head.Contains("Money=",StringComparison.OrdinalIgnoreCase))return null;
        string[] changes=tail.Split('\n').Where(z=>z.Contains("Updated this turn",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(changes.Length>1 || changes.Length==1 && !changes[0].StartsWith("- **Updated this turn** ",StringComparison.Ordinal) ||
           (tail.IndexOf("Money=",StringComparison.OrdinalIgnoreCase)<0)!=(x.Before==x.After) ||
           tail.IndexOf("Money=",StringComparison.OrdinalIgnoreCase)!=tail.LastIndexOf("Money=",StringComparison.OrdinalIgnoreCase))return null;
        if(!framed){
            if(changes is not [var update] || update!="- **Updated this turn** Money="+Number(x.After) ||
               !tail.StartsWith("\n"+update+"\n",StringComparison.Ordinal))return null;
            var parts=tail.Split('\n');
            if(parts.Length!=5 || !parts[2].StartsWith($"- Buyout estimates F{w.Frame}, each from {Number(x.After)} Money | cityId=",StringComparison.Ordinal) ||
               !parts[3].StartsWith("  - *Affected City Shifts vs previous observation \u0060[L2.4]\u0060*: ",StringComparison.Ordinal) ||
               !parts[4].StartsWith("  - *Empire Macro Shift vs previous observation \u0060[L2.3]\u0060*: ",StringComparison.Ordinal))return null;
        }
        return exact+tail;
    }

    // The counter reports an unavailable reading, not zero stock or an empty
    // research plan. No part of this alert can supply a purchase fact.
    const string UnavailableScienceLead="- **Updated this turn** ScienceStock=unknown, Research=(unavailable)\n\n";
    static bool UnavailableScienceBuyout(ActionWitness w,J tool,J row,int slot,int count,CashPurchase x,string exact)
    {
        if(w.Phase!=1 || row.S("PhaseKind")!="Interactive" || w.ExactReceiver<=tool.I("ProviderCallSequence") ||
           !OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !SuccessfulOrder(row) || !UniqueKeys(w.Primary) || w.Primary.At("ObservedBuyout.InfluencePaidExact").ValueKind!=JsonValueKind.Null ||
           row.S("VerificationMessage")!=w.Primary.S("VerificationMessage") ||
           !SameData(row.P("ObservedBuyout"),w.Primary.P("ObservedBuyout")) ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.At("Delivery.ReadAlert").Known() ||
           (tool.P("ErrorCode").Known() && tool.P("ErrorCode").ValueKind!=JsonValueKind.String) || tool.S("ErrorCode")!="" ||
           tool.At("Delivery.OrderText.Trailing").ValueKind!=JsonValueKind.Null || w.Body!=UnavailableScienceLead+exact ||
           exact!="SUCCESS: "+row.S("VerificationMessage") || !PurchaseText(exact,x,w.Frame) ||
           x.Paid!=0 || x.Influence!=null || x.Before!=x.After || !ConvertedPurchase(x,w.Before,w.After))return false;
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(m.S("BridgeVersion")!="0.6.20" || !IsReadyFlag(m,"WorldWrap") ||
           m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !m.P("EmpireGuid").TryGetUInt64(out ulong guid) || guid==0 ||
           n.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !n.P("EmpireGuid").TryGetUInt64(out ulong later) || guid!=later)return false;
        foreach(var view in new[]{w.Before,w.After}){
            var tech=view.P("Technology");var funds=view.P("Economy");
            if(!DecisionKeys(tech) || !DecisionKeys(funds) ||
               tech.P("QueueObserved").ValueKind!=JsonValueKind.False ||
               tech.P("QueueSource").ValueKind!=JsonValueKind.Null ||
               tech.P("QueueViewerEmpireIndex").ValueKind!=JsonValueKind.Null ||
               !HasRows(tech,"Queue") || tech.List("Queue").Any() ||
               tech.P("ResearchStockExact").ValueKind!=JsonValueKind.Null ||
               tech.P("CurrentResearchStock").ValueKind!=JsonValueKind.Null ||
               funds.I("FixedPointScale")!=1000 || PlayerCash(view)!=x.Before)return false;
        }
        var first=x.First.List("ConstructionQueue").FirstOrDefault();
        var next=x.Last.List("ConstructionQueue").FirstOrDefault();
        if(first.P("BuyoutMoneyExact").D()!=0 || first.P("BuyoutMoneyCost").D()!=0 ||
           !first.P("Presentation").B("MoneyAllowed") || !first.P("Presentation").B("MoneyAffordable") ||
           !next.P("Presentation").B("MoneyAllowed") || next.P("BuyoutMoneyExact").D() is not decimal price ||
           next.P("BuyoutMoneyCost").D()!=price)
            return false;
        // BuyoutDetail checked the entire asset line. Only the independently
        // reproduced Builder milestone may follow it in this signed reply.
        return exact.Split('\n').Length==3 && ScopedProgress(w,false,maxedBuilder:true,finalBuyout:true) is {Length:>0} stars &&
            exact.EndsWith(stars,StringComparison.Ordinal);
    }

    // ExactReceiver already binds the complete order reply to the next request.
    // Rejoin only the two action-index rows that supplied these checked views.
    // Their timestamps describe archive writes, including when a page was reused.
    bool ScienceBuyoutClock(ActionWitness w,J row,J tool)
    {
        int sent=tool.I("ProviderCallSequence"),next=w.ExactReceiver;
        string id=row.S("ActionId");
        bool Call(J c,long round)=>DecisionKeys(c) && c.I("Turn")==w.T && c.I("EmpireIndex")==w.Seat &&
            c.I("Round")==round && c.I("SubPhaseIndex")==1 && c.S("PhaseKind")=="Interactive";
        if(sent<=0 || next<=sent || w.Round<1 || string.IsNullOrWhiteSpace(id) ||
            calls.Where(x=>x.I("CallSequence")==sent).Take(2).ToArray() is not [var sender] ||
            calls.Where(x=>x.I("CallSequence")==next).Take(2).ToArray() is not [var receiver] ||
            !Call(sender,w.Round) || !Call(receiver,w.Round+1L) ||
            calls.Any(x=>x.I("EmpireIndex")==w.Seat && x.I("CallSequence")>sent && x.I("CallSequence")<next) ||
            views.Where(x=>x.I("Turn")==w.T && x.I("Seat")==w.Seat && x.S("ActionId")==id)
                .Take(3).ToArray() is not [var first,var last])return false;

        var a=w.Before.P("Meta");var b=w.After.P("Meta");var d=tool.P("Delivery");
        bool Indexed(J entry,J view,string stage,DateTimeOffset time)=>
            DecisionKeys(entry) && FaithIndex(entry,w,view,stage) && !entry.P("BatchId").Known() &&
            EchoedProjectClock(entry,view.P("Meta").I("SeatObservationSequence"),time);
        if(DecisionUtc(a,"CapturedAtUtc") is not {} input || DecisionUtc(b,"CapturedAtUtc") is not {} output ||
            DecisionUtc(d,"InputCapturedAtUtc")!=input || DecisionUtc(d,"ReturnedCapturedAtUtc")!=output ||
            !Indexed(first,w.Before,"pre_action",input) || !Indexed(last,w.After,"post_settle",output) ||
            first.S("Sha256").Same(last.S("Sha256")) ||
            !FaithSeatWindow(views,first,last,w.T,w.Seat,a.I("NumberOfMajorEmpires")) ||
            !DecisionKeys(row) || !DecisionKeys(tool) ||
            DecisionUtc(sender,"TimestampUtc") is not {} issued || DecisionUtc(receiver,"TimestampUtc") is not {} received ||
            DecisionUtc(first,"TimestampUtc") is not {} pre || DecisionUtc(last,"TimestampUtc") is not {} post ||
            DecisionUtc(row,"TimestampUtc") is not {} logged || DecisionUtc(tool,"TimestampUtc") is not {} completed ||
            receiver.P("TotalElapsedMs").D() is not decimal ms || ms<=0)return false;

        // Same chronology as BusyPathClock. Input may predate the model reply.
        // The receiver duration is rounded to hundredths of a millisecond.
        return issued<pre && input<pre && pre<output && output<post && post<=logged && logged<=completed &&
            (received-completed).Ticks/10000m-0.005m>=ms;
    }

    static bool PreReadCashLeading(ActionWitness w,decimal beforeCash,int start,string head)
    {
        if(!EnvelopeNotice(head,true) || !head.EndsWith("\n\n",StringComparison.Ordinal) ||
           !head.StartsWith("- **Updated this turn** Money=",StringComparison.Ordinal))return false;
        foreach(string key in new[]{"Native payment ","Native completion confirmed ","Own cityId=","Later cityId=",
                 "Purchased constructionId=","districtId=","Next constructionId=","Treasury ","Treasury=",
                 "District (","Added infrastructure ","produced access ","total access ","Head [","Queue empty",
                 "MoneyPrice=","MoneyAffordable=","Jobs assigned/slots ","ERROR","Affected City Shifts",
                 FormattableString.Invariant($"- Buyout estimates F{w.Frame},")})
            if(head.Contains(key,StringComparison.OrdinalIgnoreCase))return false;
        var headLines=head[..^2].Split('\n');
        if(headLines.Length is not (2 or 3) || headLines[0]!="- **Updated this turn** Money="+Number(beforeCash))return false;
        var pre=w with{After=w.Before,Frame=start};
        bool okForecast=DetailedTradeForecast(pre,beforeCash,headLines[1],true)!=null ||
            (OwnQueueForecast(w.Before,w.T,w.Seat,start,beforeCash) is {Length:>0} qf && headLines[1]==qf);
        if(!okForecast)return false;
        if(headLines.Length==3){
            if(!Price39(w.Before.P("Economy"),"MoneyNet",out var beforeNet) ||
               !TenetMacro(headLines[2],beforeNet))return false;
        }
        return true;
    }

    // Pre-OrderText exception. Require the same single, named independent people and the same
    // participant battle on both clocks. Unknown actors and localised-name substitutions stay unbound.
    static bool BuyoutMinorNotice(ActionWitness w,string head)
    {
        var lines=head.Split('\n');
        if(lines.Length!=4 || lines[2]!="" || lines[3]!="" || !lines[0].StartsWith(Notice,StringComparison.Ordinal) ||
           !lines[1].StartsWith(Detail,StringComparison.Ordinal))return false;
        bool Once(string line,string tag)=>line.Split(tag,StringSplitOptions.None).Length==2;
        bool Links(string id){
            foreach(var key in new[]{"battleId=\"","battle:"}){
                int cursor=0;
                while((cursor=head.IndexOf(key,cursor,StringComparison.Ordinal))>=0){
                    cursor+=key.Length;
                    int finish=cursor;
                    while(finish<head.Length&&char.IsAsciiDigit(head[finish]))finish++;
                    if(finish==cursor || head[cursor..finish]!=id)return false;
                    cursor=finish;
                }
            }
            return true;
        }
        string? first=null;
        foreach(var view in new[]{w.Before,w.After}){
            var meta=view.P("Meta");var dip=view.P("Diplomacy");var military=view.P("Military");
            if(military.List("ActiveBattles").ToArray() is not [var battle] ||
               battle.P("IsFinished").ValueKind!=JsonValueKind.False || battle.S("BattleState")!="ContenderRound" ||
               battle.At("ViewerTurn.OwnContenderVerified").ValueKind!=JsonValueKind.True ||
               battle.P("ViewerTurn").I("EmpireIndex")!=w.Seat ||
               battle.At("ViewerTurn.BattleState").Value()!=battle.S("BattleState"))return false;
            int left=battle.I("AttackerEmpireIndex"),right=battle.I("DefenderEmpireIndex");
            int round=battle.I("CurrentRound"),max=battle.I("MaximumRoundCount"),majors=meta.I("NumberOfMajorEmpires");
            int width=meta.I("WorldWidth"),tile=battle.I("BattleTileIndex");
            string id=battle.P("BattleGuid").Value();
            if(w.Seat<0 || right!=w.Seat || majors<=w.Seat || left<majors || !PositiveId(id) ||
               round<0 || max<=0 || round>max || width<=0 || tile<0 || tile>=(long)width*meta.I("WorldHeight") ||
               battle.I("BattleColumn")!=tile%width || battle.I("BattleRow")!=tile/width ||
               battle.B("AttackerIsWildlife") || battle.B("DefenderIsWildlife") || !Links(id) ||
               !HasRows(dip,"MajorRelations") || dip.List("MajorRelations").Any(q=>q.I("OtherEmpireIndex")==left) ||
               military.List("VisibleForeignArmies").Any(q=>q.I("OwnerEmpireIndex")==left && (q.B("IsAnimal") ||
                   q.P("IsMinorEmpireArmy").ValueKind==JsonValueKind.False)) ||
               meta.List("KnownFameStandings").Any(q=>q.I("EmpireIndex")==left) ||
               dip.List("KnownMinorFactions").Where(q=>q.I("MinorEmpireIndex")==left).ToArray() is not [var minor] ||
               minor.P("IsPeaceful").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return false;
            string name=minor.S("Name");
            if(name.Length is <1 or >80 || name.Trim()!=name || !char.IsAsciiLetter(name[0]) ||
               name.Any(c=>!char.IsAsciiLetter(c)&&c is not (' ' or '-' or '\'')))return false;
            string minorName=$"Independent People \u0060{name}\u0060 (Minor #{left}, {(minor.B("IsPeaceful")?"Peaceful":"Peaceful=False")})";
            string location=$"\u0060battleId=\"{id}\"\u0060 @ ({tile%width},{tile/width})";
            string sides=$"State=\u0060ContenderRound\u0060, Attacker={minorName} vs Defender=E{right} (You)";
            string label=Notice+location+" ("+sides;
            string info=Detail+location+" | "+sides+$", Round=\u0060{round}/{max}\u0060";
            if(first!=null && first!=info || !(lines[0].StartsWith(label+")",StringComparison.Ordinal) ||
               lines[0].StartsWith(label+", RetreatLocked=\u0060",StringComparison.Ordinal)) ||
               !lines[1].StartsWith(info,StringComparison.Ordinal) || !Once(lines[1],"Round=") ||
               !Once(head,Notice) || !Once(head,Detail) ||
               lines.Take(2).Any(s=>!Once(s,"Attacker=")||!Once(s,"Defender=")||!Once(s,"Minor #")||!Once(s,"State=")))return false;
            first=info;
        }
        return true;
    }
}
