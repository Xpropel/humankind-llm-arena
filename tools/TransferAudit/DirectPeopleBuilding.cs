using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool IsDirectPeopleBuilding(ActionWitness w)=>w.Kind=="buyout_available_construction" &&
        w.Order=="OrderBuyoutAvailableConstructionWithPopulation" && w.Parameters.S("currency")=="Population" &&
        w.Parameters.S("constructibleName").StartsWith("Infrastructure_",StringComparison.Ordinal) &&
        w.Primary.At("ObservedBuyout.Project").ValueKind==JsonValueKind.Null;

    // This is the separately displayed production reserve, not progress on the queue head.
    static decimal? DirectReserve(J city){
        var raw=city.P("CurrentProductionStock");
        return raw.ValueKind==JsonValueKind.Number && raw.TryGetSingle(out float n) && float.IsFinite(n) && n>=0 &&
            decimal.TryParse(n.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out var value) &&
            value==raw.D() && value<2147483.647m && decimal.Round(value,3)==value?value:null;
    }

    static PeopleBuilding? ReadDirectPeopleBuilding(ActionWitness w)
    {
        var a=w.Args;var cmd=w.Parameters;var t=w.Primary;var proof=t.P("ObservedBuyout");
        string city=cmd.S("settlementGuid"),item=cmd.S("constructibleName"),id=proof.P("ConstructionId").Value();
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        int paid=proof.I("PopulationInvested"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(!IsDirectPeopleBuilding(w) || w.T<1 || w.Seat is <0 or >=4 || w.Round<1 || w.Phase<0 ||
            !WholeObject(a,4) || !WholeObject(cmd,3) || a.S("cityId")!=city || a.S("item")!=item ||
            !a.B("available") || a.S("mode")!="pop" || !PositiveId(city) || !PositiveId(id) ||
            !MemoryName(item) || item=="Infrastructure_" || item.Length>100 ||
            item.Any(k=>!char.IsAsciiLetterOrDigit(k) && k!='_') || !UniqueKeys(t) || !SuccessfulOrder(t) ||
            t.I("OutcomeKind")!=1 || t.S("OrderType")!=w.Order || t.S("ActionType")!=w.Kind ||
            string.IsNullOrWhiteSpace(t.S("ActionId")) || proof.S("ActionId")!=t.S("ActionId") ||
            t.EnumerateObject().Any(k=>k.Value.Known() && k.Name!="ObservedBuyout" &&
                (k.Name.StartsWith("Observed",StringComparison.Ordinal) || k.Name=="EngagementReceipt")) ||
            proof.S("OrderType")!=w.Order || proof.S("DefinitionName")!=item ||
            proof.P("SettlementGuid").ValueKind!=JsonValueKind.Number || proof.P("SettlementGuid").Value()!=city ||
            proof.P("ConstructionId").ValueKind!=JsonValueKind.Number || proof.I("Turn")!=w.T ||
            proof.I("ViewerEmpireIndex")!=w.Seat || proof.S("HasBeenBuyWith")!="Population" ||
            paid is <=0 or >16777215 || !proof.B("Completed") || !proof.B("HasBeenBoughtOut") || proof.S("FailureFlags")!="None" ||
            new[]{"OrderCurrencyType","MoneyPaidExact","InfluencePaidExact","CompletionMoneyPaidExact",
                "CompletionPopulationInvestedExact","Project","TileIndex"}.Any(k=>proof.P(k).ValueKind!=JsonValueKind.Null) ||
            m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame || n.I("SandboxFrame")!=w.Frame ||
            m.I("SeatObservationSequence")<1 || n.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} start || !(Stamp(n,"CapturedAtUtc")>start) ||
            m.S("BridgeVersion")=="" || m.S("BridgeVersion")!=n.S("BridgeVersion") ||
            m.I("WorldWidth")!=n.I("WorldWidth") || m.I("WorldHeight")!=n.I("WorldHeight") ||
            (long)m.I("WorldWidth")*m.I("WorldHeight")>int.MaxValue ||
            !IsReadyFlag(m,"WorldWrap") || !SameData(m.P("WorldWrap"),n.P("WorldWrap")) ||
            m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(m.P("EmpireGuid").Value()) ||
            !SameData(m.P("EmpireGuid"),n.P("EmpireGuid")) || scale<=0 ||
            OrderedState(w.Before,w.T,w.Seat,city) is not {} prior || OrderedState(w.After,w.T,w.Seat,city) is not {} current ||
            prior.Binding!=current.Binding || prior.Rows.Length!=current.Rows.Length)return null;

        foreach(var (left,right) in prior.Rows.Zip(current.Rows)){
            if(!SameQueueItem(left,right,false) || left.S("Category")!=right.S("Category") ||
                left.S("Category") is not ("SettlementImprovement" or "ExtensionDistrict") ||
                left.P("ConstructionId").ValueKind!=JsonValueKind.Number || right.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
                left.P("ConstructionId").Value()==id || left.S("DefinitionName").Same(item) ||
                left.P("ProductionCostExact").D() is not decimal cost || cost<0 || right.P("ProductionCostExact").D()!=cost ||
                left.P("InvestedProductionExact").D() is not decimal invested || invested<0 ||
                right.P("InvestedProductionExact").D()!=invested)return null;
        }

        (J Own,int Count,decimal Cash,decimal Influence,string[] Names)? Read(J v){
            var meta=v.P("Meta");var e=v.P("Economy");
            if(!UniqueKeys(meta) || !UniqueKeys(e) || meta.S("GameId")!=proof.S("GameId") || meta.S("LoadId")!=proof.S("LoadId") ||
                !meta.B("IsAlive") || meta.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                e.I("FixedPointScale")!=scale || PlayerCash(v) is not decimal cash || e.P("InfluenceStockExact").D() is not decimal influence ||
                NativeDecimal(e.P("InfluenceStockRaw"),scale)!=influence ||
                v.List("Settlements").Where(town=>town.P("SettlementGuid").Value()==city).ToArray() is not [var c] ||
                !UniqueKeys(c) || c.P("SettlementGuid").ValueKind!=JsonValueKind.Number || c.S("Status")!="City" ||
                !ExactSite(c,c,meta.I("WorldWidth"),meta.I("WorldHeight")) ||
                v.List("Settlements").Count(z=>z.I("TileIndex")==c.I("TileIndex") ||
                    z.I("Column")==c.I("Column") && z.I("Row")==c.I("Row"))!=1 ||
                !c.B("BuiltInfrastructuresObserved") || !HasRows(c,"BuiltInfrastructures") ||
                c.P("Population").D() is not decimal total || total<1 || total>16777215 || decimal.Truncate(total)!=total ||
                c.At("LiveMeasures.ExactYields.Population").D()!=total || c.P("QueuedPopulation").D()!=0 ||
                c.At("LiveMeasures.QueuedPopulation").D()!=0 || c.At("LiveMeasures.InvestedPopulation").D()!=0 ||
                BuyoutJobs(c) is not {Length:>0} || c.At("LiveMeasures.UnemployedPopulation").D() is not decimal idle ||
                idle<0 || idle!=total-c.At("UiInputs.AssignedPopulation").D())return null;
            string flags=c.S("CityFlags");
            if(string.IsNullOrWhiteSpace(flags) || (int.TryParse(flags,NumberStyles.Integer,CultureInfo.InvariantCulture,out int mask)?
                mask<0 || (mask&2)!=0:flags.Split(',',StringSplitOptions.TrimEntries).Any(k=>k.Same("Captured"))))return null;
            string[] names=c.List("BuiltInfrastructures").Select(x=>x.S("DefinitionName")).ToArray();
            if(!names.All(MemoryName) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Length)return null;
            return (c,(int)total,cash,influence,names);
        }
        if(Read(w.Before) is not {} x || Read(w.After) is not {} y || x.Own.I("TileIndex")!=y.Own.I("TileIndex") ||
            x.Cash!=y.Cash || x.Influence!=y.Influence || x.Count-y.Count!=paid ||
            x.Names.Contains(item,StringComparer.OrdinalIgnoreCase) ||
            !x.Names.Append(item).ToHashSet(StringComparer.Ordinal).SetEquals(y.Names) ||
            !HasRows(x.Own,"AvailableConstructions") || x.Own.List("AvailableConstructions").Any(q=>q.ValueKind!=JsonValueKind.Object) ||
            x.Own.List("AvailableConstructions").Where(q=>q.S("DefinitionName").Same(item)).Take(2).ToArray() is not [var price] ||
            price.S("DefinitionName")!=item || !price.B("IsAvailable") || price.S("Category")!="SettlementImprovement" ||
            price.P("IsPositionable").ValueKind!=JsonValueKind.False || price.P("IsSharedParticipation").ValueKind!=JsonValueKind.False ||
            price.P("ProviderEmpireIndex").D()!=-1 || price.S("FailureFlags")!="None" || price.S("FullFailureFlags")!="None" ||
            price.P("CanBeBoughtOutWithPopulation").ValueKind is not (JsonValueKind.True or JsonValueKind.Null) ||
            !price.B("CanAffordPopulationBuyout") || !price.B("CanAffordOrderPopulationBuyout") ||
            price.P("PopulationInstantCost").D()!=0 || price.P("PopulationInstantExact").D()!=0 ||
            price.P("BuyoutPopulationExact").D()!=paid)return null;
        return new(city,item,id,paid,x.Count,y.Count,x.Cash,x.Influence,x.Own,y.Own);
    }

    static string? DirectBuildingDetail(ActionWitness w,PeopleBuilding p){
        if(DirectReserve(p.First) is not decimal left || DirectReserve(p.Last) is not decimal right)return null;
        var jobs=new List<string>();
        foreach(var old in p.First.List("Workplaces")){
            string name=old.S("WorkplaceType");int from=old.I("AssignedPopulation");
            var now=p.Last.List("Workplaces").Where(z=>z.S("WorkplaceType")==name).ToArray();
            if(now is not [var item])return null;
            int count=item.I("AssignedPopulation");
            if(from!=count)jobs.Add($"{name} {from} -> {count}");
        }
        string staff=jobs.Count==0?"":" | Observed jobs "+string.Join(", ",jobs);
        return $"Own cityId={p.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | Added infrastructure {p.Item} | "+
            $"Direct purchase #{p.Id} | Queue order unchanged ({p.Last.List("ConstructionQueue").Count()} items) | "+
            $"Production reserve {Number(left)} -> {Number(right)}{staff} | Observed population {p.Before} -> {p.After}.";
    }
    // Verify the entire delivered body first. Only a single two-line hard
    // lock for the same known minor attack can precede this exact reply.
    static bool DirectBuildingAlert(ActionWitness w,J proof,string alert){
        if(!EnvelopeNotice(alert,true) || !BuyoutMinorNotice(w,alert) ||
            alert.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) ||
            proof.EnumerateObject().Any(s=>s.Value.Known() && s.Name is not ("Schema" or "BodyChars" or "BodySha256" or
                "InputFrame" or "InputCapturedAtUtc" or "InputObservation" or "ReturnedFrame" or "ReturnedCapturedAtUtc" or "ReturnedObservation")))return false;
        foreach(var page in new[]{w.Before,w.After}){
            var battle=page.P("Military").List("ActiveBattles").Single();
            if(!UniqueKeys(battle) || !UniqueKeys(battle.P("ViewerTurn")) ||
                battle.At("ViewerTurn.ViewerRole").Known() && battle.At("ViewerTurn.ViewerRole").Value()!="Defender")return false;
        }
        var lines=alert.Split('\n');
        string id=w.Before.P("Military").List("ActiveBattles").Single().P("BattleGuid").Value();
        string key="battleId=\""+id+"\"";
        const string choices="\"move_unit\" | \"attack_unit\" | \"move_attack\" | \"swap_units\" | \"end_unit\" | \"end_round\"";
        string end=$" vs Defender=E{w.Seat} (You), RetreatLocked=\u0060RetreatMidBattleForbiddenInFirstTurn\u0060)"+
            $" => Call \u0060battle_command({key}, action={choices})\u0060 Open view_panel(tab=\"military\", targetId=\"battle:{id}\")"+
            " for visible terrain, own units and phase orders. Choose one operation, then refresh.";
        if(!lines[0].EndsWith(end,StringComparison.Ordinal) ||
            !lines[1].EndsWith(", BombardPreview=OnDemand(view_panel military bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>)",StringComparison.Ordinal) ||
            lines[1].Split(key).Length!=2 || lines[1].Contains("battle:",StringComparison.Ordinal) ||
            lines[1].Contains("battle_command",StringComparison.Ordinal))return false;
        int cursor=0;
        foreach(string label in new[]{", VisibleUnits=[",", Report=(",", Reinforcements=(", ", BombardPreview="}){
            int at=lines[1].IndexOf(label,StringComparison.Ordinal);
            if(at<=cursor || at!=lines[1].LastIndexOf(label,StringComparison.Ordinal))return false;
            cursor=at+label.Length;
        }
        return !new[]{"cityId","city_buyout","constructionId","purchase","payment","completion","infrastructure_",
            "added infrastructure","population","head [","queue","treasury","updated this turn","jobs ","production reserve",
            "city rates","Food net/t","Industry/t","Stability target","Era Star","EraStars="}
            .Any(s=>alert.Contains(s,StringComparison.OrdinalIgnoreCase));
    }
    static string DirectBuildingDelivery(ActionWitness w,J tool,PeopleBuilding p){
        if(w.Delivery!=null)return w.Delivery;
        var d=tool.P("Delivery");
        if(!UniqueKeys(d) || !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(d,w.Body)!=w.Body ||
            d.P("OrderText").Known() || d.P("MovementAlert").Known())return "UnboundBody";
        if(BuildingHeader(w,p) is not {} head)return "NoPopulationHeader";
        if(DirectDistrictStars(w) is not {} tail)return "NoBoundStarSuffix";
        string body=w.Body,verification=w.Primary.S("VerificationMessage");
        if(body.StartsWith(Notice,StringComparison.Ordinal)){
            int start=body.Length-"SUCCESS: ".Length-verification.Length;
            if(start is <4 or >8192 || !body.EndsWith("SUCCESS: "+verification,StringComparison.Ordinal) ||
                !DirectBuildingAlert(w,d,body[..start]))return "Mismatch";
            body=body[start..];
        }
        string text=body.Replace("\r\n","\n"),verified=verification.Replace("\r\n","\n");
        if(text.IndexOfAny(['\r','\u2028','\u2029'])>=0 || text!="SUCCESS: "+verified)return "Mismatch";
        if(text==head+tail)return "Partial";
        if(DirectBuildingDetail(w,p) is not {} detail || PurchaseRates(w with{Body=body},p.City,p.First,p.Last,true)!=true)return "Mismatch";
        var lines=text.Split('\n');
        return text==head+"\n"+detail+"\n"+lines[2]+tail?"Match":"Mismatch";
    }

    void CheckDirectPeopleBuilding(ActionWitness w,J row,J tool,int slot,int count){
        var p=OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") && row.S("ActionId")==tool.S("ToolCallId") &&
            SuccessfulOrder(row) && SameData(row.P("ObservedBuyout"),w.Primary.P("ObservedBuyout")) &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage") && DraftCancellationClock(tool,w.Before,w.After)
            ?ReadDirectPeopleBuilding(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".DirectPopulationBuilding",
            "bound",p!=null?"bound":"",p==null?"UnboundDirectPopulationBuilding":null);
        if(p==null)return;
        string state=DirectBuildingDelivery(w,tool,p);
        CheckValue("PurchaseIdentity",w.T,w.Seat,w.Round,w.Frame,w.Kind+".PopulationPaymentJobsAndHead",
            "bound",state is "Match" or "Partial"?"bound":"",state=="Partial"?"Match":state);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".AddedBuildingQueueCensusAndRates",
            "bound",state=="Match"?"bound":"",state);
    }
    static TargetAssessment DirectPeopleBuildingTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(checks.Where(r=>r.Stage=="GameEffect").ToArray() is not [{Status:"Match"} step] ||
            step.Key!=w.Kind+".DirectPopulationBuilding" || step.Turn!=w.T || step.Seat!=w.Seat || step.Round!=w.Round || step.Frame!=w.Frame ||
            ReadDirectPeopleBuilding(w) is not {} p || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))return Unread("UnboundDirectPeoplePair");
        var result=NativePeopleBuilding(w,a,b,p,true);
        if(result.State!="Match")return result;
        // DirectResult supplies only the selected two AsOf witnesses. Preserve
        // the queue order, progress and separately observed production reserve.
        foreach(bool last in new[]{false,true}){
            var s=last?b:a;var city=last?p.Last:p.First;var snapshot=s.Snapshot;
            var raw=Identified(s.Actual,"Settlements",p.City);var queue=raw.P("Construction");
            if(snapshot.I("Revision")<0 || snapshot.I("PopulationReadback")!=1 || snapshot.I("EconomicReadback")!=1 ||
                snapshot.I("AssignmentReadback")!=1 || !UniqueKeys(s.Actual) ||
                snapshot.List("Seats").Where(z=>z.I("Seat")==w.Seat).Take(2).ToArray() is not [var me] ||
                !me.B("IsAlive") || !me.P("Simulation").Known() || !Digest(s.Actual.GetRawText()).Same(s.NativeSha256) ||
                !Digest(me.P("Simulation").GetRawText()).Same(s.NativeSha256) ||
                DirectReserve(city) is not decimal shown || NativeDecimal(queue.P("Reserve"),s.Scale) is not decimal actual ||
                actual<0 || queue.List("Items").Any(q=>!IsReadyFlag(q,"Placed")))return Unread("IncompleteDirectBuildingPopulationOrReserve");
            if(actual!=shown)return Observed(false,"NativeDirectBuildingReserve");
        }
        return result;
    }
}
