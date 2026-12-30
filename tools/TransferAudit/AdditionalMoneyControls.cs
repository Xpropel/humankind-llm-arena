using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void AdditionalMoneyControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness seed,J action,J tool,J pre,J post,SimulationWitness left,SimulationWitness right)
    {
        void Case(bool result,string key)=>check(result,"AdditionalMoney."+key);
        J D(object obj)=>JsonSerializer.SerializeToElement(obj);
        static JsonNode Clone(J item)=>JsonNode.Parse(item.GetRawText())!;
        static JsonNode Diplomacy(JsonNode n)=>n["Diplomacy"]!;
        static JsonNode Relation(JsonNode n)=>Diplomacy(n)["MajorRelations"]![0]!;
        static JsonNode Gr(JsonNode n,int i)=>Diplomacy(n)["Grievances"]![i]!;
        static JsonNode Dem(JsonNode n,int i)=>Diplomacy(n)["Demands"]![i]!;
        static JsonNode Sent(JsonNode n,int i)=>n["OutgoingDemands"]![i]!;
        // Deliberately different card, selected-id, demand and native orders.
        int[] ids=[0,2,3,4,5],born=[50,47,49,45,46],slots=[4,2,3,0,1];
        J Page(bool terminal)=>edit(terminal?seed.After:seed.Before,n=>{
            var cards=new JsonArray();var prices=new JsonArray();var choices=new JsonArray();
            for(int i=0;i<ids.Length;i++){
                var card=Clone(seed.Before.P("Diplomacy").List("Grievances").First());
                card["Index"]=ids[i];card["TurnCreated"]=born[i];
                card["LinkedDemandIndex"]=!terminal && slots[i]>=3?-1:slots[i];
                cards.Add(card);
                if(!terminal && slots[i]>=3)continue;
                var claim=Clone(seed.After.P("Diplomacy").List("Demands").First());
                claim["Index"]=slots[i];claim["TurnCreated"]=slots[i]<3?47:50;
                prices.Add(claim);
            }
            if(!terminal)foreach(string op in new[]{"RenounceGrievance","CreateDemand"})
            foreach(int index in new[]{2,0}){
                var entry=Clone(Peer(seed.Before,2,1).List("GrievanceOpportunities").First(x=>x.S("Action")==op));
                entry["GrievanceIndex"]=ids[index];entry["NumberOfUsableGrievances"]=2;
                entry["TurnObserved"]=born[index];choices.Add(entry);
            }
            Diplomacy(n)["Grievances"]=cards;Diplomacy(n)["Demands"]=prices;
            Relation(n)["GrievanceOpportunities"]=choices;
            Relation(n)["Conflict"]!["CrisisStatus"]=terminal?"OnGoing":"DemandRefused";
            n["Meta"]!["MandatoryTurnBlockers"]=new JsonArray();
            n["Military"]=new JsonObject{["ActiveBattles"]=new JsonArray()};
            n["EventsAndNotifications"]=new JsonObject{["PendingNarrativeEvents"]=new JsonArray(),["HasPendingNarrativeChoice"]=false};
        });
        var initial=Page(false);var final=Page(true);
        var selected=Peer(initial,2,1).List("GrievanceOpportunities").Where(x=>x.S("Action")=="CreateDemand").ToArray();
        var p=edit(seed.Parameters,n=>{n["grievanceIndices"]="3,0";n["review"]=ReviewedMoneyLinks(initial,1,selected);});
        var args=edit(seed.Args,n=>n["grievanceIds"]="3,0");
        const string vm="E1 CreateDemand confirmed for grievance IDs [3,0]. Grievance#3 → Demand#3 created, validity=Valid. "+
            "Grievance#0 → Demand#4 created, validity=Valid.";
        const string body="SUCCESS: "+vm;
        var w=seed with{Before=initial,After=final,Parameters=p,Args=args,Body=body,
            Primary=edit(seed.Primary,n=>n["VerificationMessage"]=vm)};
        var cmd=edit(action,n=>{n["Parameters"]=Clone(p);n["VerificationMessage"]=vm;});
        var issued=edit(tool,n=>{
            n["ArgumentsJson"]=args.GetRawText();n["Delivery"]!["BodyChars"]=body.Length;
            n["Delivery"]!["BodySha256"]=Digest(body);
        });
        var batch=ReadMoneyBatch(w);
        Case(batch is {Previous.Length:3,Links.Length:2} && body.Length==155 &&
            batch.Previous.Select(x=>x.Grievance).SequenceEqual([4,5,2]) &&
            batch.Links.Select(x=>x.Grievance).SequenceEqual([3,0]) &&
            batch.Links.Select(x=>x.Slot).SequenceEqual([3,4]),"ordered");
        Case(OwnSingleActionBound(w,cmd,issued,0,1,"grievance") &&
            TrespassBinding(w,cmd,issued,pre,post,0,1),"execution");
        SimulationWitness Sample(bool terminal,Action<JsonNode>? mutation=null)
        {
            var s=terminal?right:left;
            var sim=edit(s.Actual,n=>{
                var terms=new JsonArray();
                foreach(int slot in new[]{1,4,0,3,2}){
                    if(!terminal && slot>=3)continue;
                    var price=Clone(right.Actual.List("OutgoingDemands").First());
                    price["Slot"]=slot;price["Created"]=slot<3?47:50;terms.Add(price);
                }
                n["OutgoingDemands"]=terms;
                mutation?.Invoke(n);
            });
            var raw=edit(s.Snapshot,n=>n["Seats"]![0]!["Simulation"]=Clone(sim));
            return s with{Actual=sim,NativeSha256=Digest(sim.GetRawText()),Snapshot=raw};
        }
        var a=Sample(false);var b=Sample(true);
        var good=new Check("GameEffect",w.T,w.Seat,w.Round,w.Frame,MoneyBatchEffect,"Match","bound","bound");
        var mark=good with{Stage="FeedbackFacts",Expected=AdditionalClaimKey,Seen=AdditionalClaimKey};
        var proof=MoneyBatchTarget(w,a,b,[good,mark]);
        Case(proof is {State:"Match",Evidence:"OwnAddedMoneySlotsWithUnchangedEarlierTerms",
                OwnMoneyDemandSlots:{AmountInActionCore:false,PaymentEstablished:false,EarlierUnchanged.Length:3,
                    Feedback:"SignedAddedLinksWithMenuAndExpiry",NativeOutgoing.Length:2} result} &&
            result.NativeOutgoing.Select(x=>x.Slot).SequenceEqual([3,4]) &&
            result.NativeOutgoing.All(x=>x.Amount==2000 && !x.StoredValidity && x.EffectiveMoneyValidity),"native");
        Case(MoneyBatchTarget(w,a,b,[good]).OwnMoneyDemandSlots?.Feedback=="Unconfirmed" &&
            MoneyBatchTarget(w,a,b,[mark]).State!="Match","independent-of-receiver");
        int num=0;
        foreach(var mutation in new Action<JsonNode>[]{
            n=>Relation(n)["Conflict"]!["CrisisStatus"]="None",n=>Relation(n)["Conflict"]!["CrisisStatus"]="OnGoing",
            n=>Gr(n,1)["LinkedDemandIndex"]=-1,n=>Gr(n,3)["LinkedDemandIndex"]=1,
            n=>Gr(n,2)["LinkedDemandIndex"]=4,n=>Gr(n,1)["Index"]=4,
            n=>Dem(n,0)["InitiatorEmpireIndex"]=0,n=>Dem(n,1)["TargetEmpireIndex"]=3,
            n=>Dem(n,2)["TurnCreated"]=50,n=>Diplomacy(n)["Demands"]!.AsArray().RemoveAt(1),
            n=>Relation(n)["GrievanceOpportunities"]![2]!["NumberOfUsableGrievances"]=5,
            n=>Relation(n)["GrievanceOpportunities"]![3]!["IsAvailable"]=false})
            Case(ReadMoneyBatch(w with{Before=edit(initial,mutation)})==null,"before-"+(++num));
        foreach(var mutation in new Action<JsonNode>[]{
            n=>Gr(n,1)["TurnCreated"]=48,n=>Gr(n,4)["GrievanceType"]="Trespassing",
            n=>Gr(n,3)["Renounced"]=true,n=>Gr(n,0)["LinkedDemandIndex"]=0,
            n=>{Gr(n,2)["LinkedDemandIndex"]=4;Gr(n,0)["LinkedDemandIndex"]=3;},
            n=>{Gr(n,1)["LinkedDemandIndex"]=1;Gr(n,4)["LinkedDemandIndex"]=2;},
            n=>Dem(n,1)["IncomingReference"]="invalid",n=>Dem(n,3)["GrievanceCount"]=2,
            n=>Dem(n,4)["Index"]=3,n=>Dem(n,0)["Status"]="Invalid",
            n=>Dem(n,3)["TargetGainParamName"]="extra",n=>Gr(n,2)["MoneyValueExact"]=3000})
            Case(ReadMoneyBatch(w with{After=edit(final,mutation)})==null,"after-"+(++num));
        // Reject a consistent but stale or malformed prior term on *both* pages.
        foreach(var mutation in new Action<JsonNode>[]{
            n=>Gr(n,1)["IsCurrentlyValid"]=false,n=>Gr(n,1)["OverridedByDemand"]=true,
            n=>Gr(n,3)["TargetEntityGuid"]=0,n=>Gr(n,4)["OffenderEmpireIndex"]=0,
            n=>Gr(n,4)["TargetGainType"]="Territory",n=>Gr(n,1)["TurnCreated"]=49,
            n=>Gr(n,1)["MoneyValueExact"]=2010,n=>Gr(n,3)["TargetTerritoryIndex"]=3,
            n=>Gr(n,3)["MaxDuration"]=2})
            Case(ReadMoneyBatch(w with{Before=edit(initial,mutation),After=edit(final,mutation)})==null,
                "unchanged-invalid-"+(++num));
        foreach(var mutation in new Action<JsonNode>[]{
            n=>Sent(n,0)["Active"]=false,n=>Sent(n,0)["Valid"]=true,n=>Sent(n,0)["Count"]=2,
            n=>Sent(n,0)["Target"]=3,n=>Sent(n,0)["Viewer"]=1,n=>Sent(n,0)["Slot"]=0,
            n=>Sent(n,0)["Money"]=2000000,n=>Sent(n,0)["EffectiveMoneyValidity"]=null,
            n=>Sent(n,0)["Created"]=49,n=>Sent(n,0)["Kind"]="Trespassing",n=>n["OutgoingDemands"]!.AsArray().RemoveAt(0)})
            Case(MoneyBatchTarget(w,Sample(false,mutation),Sample(true,mutation),[good]).State!="Match",
                "stale-owner-"+(++num));
        foreach(var mutation in new Action<JsonNode>[]{
            n=>{Sent(n,0)["Valid"]=true;Sent(n,0)["StoredValidity"]=true;},
            n=>Sent(n,1)["Created"]=47,n=>Sent(n,3)["EffectiveMoneyValidity"]=false,
            n=>Sent(n,1)["Slot"]=3,n=>n["OutgoingDemands"]!.AsArray().RemoveAt(1),
            n=>{Sent(n,1)["Money"]=2100;Sent(n,3)["Money"]=1900;}})
            Case(MoneyBatchTarget(w,a,Sample(true,mutation),[good]).State!="Match","new-owner-"+(++num));
        AdditionalMoneyNoticeControls(check,edit,w,cmd,issued,pre,post,a,b);
    }
}
