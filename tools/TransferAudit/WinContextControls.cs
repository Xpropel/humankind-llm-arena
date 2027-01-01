using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reuse the verified single-land fixture. The visible control markers do
    // not identify a permanent owner or establish any territorial transfer.
    static void WinContextControls(Action<bool,string> check,ActionWitness add,ActionWitness send,
        ActionWitness paidAdd,ActionWitness paidSend,Func<J,SimulationWitness> sample)
    {
        (string Flags,string Link)[] shapes=[
            ("CityCenterNotOccupied","None"),("ContainsBoroughBeingBesieged","NotValid"),("None","None")];
        static JsonNode Offer(JsonNode v)=>v["Diplomacy"]!["SurrenderPropositions"]![0]!;
        static JsonArray Options(JsonNode v)=>Offer(v)["TerritoryTerms"]!.AsArray();
        static JsonArray Areas(JsonNode v)=>v["Map"]!["ExploredTerritories"]!.AsArray();
        static ActionWitness Reviewed(ActionWitness w){
            string key=CanceledDraftReview(w.Before.P("Diplomacy").List("SurrenderPropositions").Single());
            return w with{Parameters=PE(w.Parameters,n=>n["review"]=key)};
        }
        static ActionWitness Example(ActionWitness source,params (string Flags,string Link)[] extras){
            J WithOptions(J view)=>PE(view,v=>{
                var rows=Options(v);var map=Areas(v);
                bool draft=Offer(v)["Status"]!.GetValue<string>()=="None";
                while(rows.Count>1)rows.RemoveAt(rows.Count-1);
                rows[0]!["Connectivity"]="OccupiedCity";
                map.Clear();
                map.Add(new JsonObject{["TerritoryIndex"]=rows[0]!["TerritoryIndex"]!.GetValue<int>(),
                    ["Claimed"]=true,["OwnerEmpireIndex"]=source.Seat});
                int id=11;
                foreach(var (flags,link) in extras){
                    if(draft)rows.Add(new JsonObject{["TerritoryIndex"]=id,["Included"]=false,["FailureFlags"]=flags,
                        ["Connectivity"]=link,["TargetedByDemandCount"]=0,["WarCost"]=id,["WarCostExact"]=id});
                    map.Add(new JsonObject{["TerritoryIndex"]=id,["Claimed"]=true,["OwnerEmpireIndex"]=source.Args.I("empireId")});
                    id++;
                }
            });
            return Reviewed(source with{Before=WithOptions(source.Before),After=WithOptions(source.After)});
        }

        foreach(var step in new[]{WinStep.Add,WinStep.Send}){
            bool editing=step==WinStep.Add;
            var basis=editing?add:send;
            var w=Example(basis,shapes);
            void Verify(bool ok,string label)=>check(ok,"context-"+step+"-"+label);
            void Reject(ActionWitness changed,string label)=>Verify(ReadWinTerms(changed)==null,label);
            // Rebuild the review after deliberate edits so the row checks
            // themselves must reject bad inputs, even with a matching digest.
            void Mutate(Action<JsonNode> edit,string label){
                J Change(J view)=>PE(view,n=>edit(Options(n)[1]!));
                Reject(Reviewed(w with{Before=Change(w.Before),After=editing?Change(w.After):w.After}),label);
            }
            void Map(bool before,Action<JsonArray> change,string label){
                J Edit(J v)=>PE(v,n=>change(Areas(n)));
                Reject(before?w with{Before=Edit(w.Before)}:w with{After=Edit(w.After)},label+(before?"-pre":"-post"));
            }
            var proof=ReadWinTerms(w);
            Verify(proof!=null && proof.Step==step && proof.Terms.Coins==0 &&
                proof.Terms.Chosen is [{Link:"OccupiedCity",Flags:"None"} land] &&
                proof.Terms.Estimate==land.Cost && proof.Start==proof.End &&
                proof.Terms.Options.Length==(editing?shapes.Length+1:1),"exact");
            foreach(var shape in shapes)
                Verify(ReadWinTerms(Example(basis,shape))!=null,"one-"+shape.Flags);
            Verify(ReadWinTerms(Example(basis,shapes[2],shapes[2]))!=null,"different-ids-same-flags");
            Check[] facts=[new("GameEffect",w.T,w.Seat,w.Round,w.Frame,WinStepKey(step),"Match","verified","verified")];
            Verify(WinTarget(w,sample(w.Before),sample(w.After),facts).State=="ContextOnly","no-native-credit");
            Reject(Example(editing?paidAdd:paidSend,shapes),"positive-reparations");
            Reject(w with{Parameters=basis.Parameters},"old-review");
            Reject(Example(basis,shapes[1],("None","NearBorder")),"unrelated-enabled-option");
            Reject(Example(basis,shapes[1],("None","OccupiedCity")),"second-occupied-city");
            Mutate(n=>n["FailureFlags"]="WrongOwner","wrong-owner-flag");
            Mutate(n=>n["FailureFlags"]="CityCenterNotOccupied, NotClaimed","compound");
            Mutate(n=>n["Connectivity"]="NearBorder","mixed-flags");
            Mutate(n=>n["Connectivity"]="Unknown","unknown-link");
            Mutate(n=>n["Included"]=true,"blocked-selection");
            Mutate(n=>n["Included"]=null,"unknown-inclusion");
            Mutate(n=>n["TargetedByDemandCount"]=1,"demand");
            Mutate(n=>n["WarCostExact"]=null,"unknown-price");
            Mutate(n=>n["WarCost"]=null,"no-mirror");
            Mutate(n=>n["WarCost"]=5,"cost-mirror");
            Mutate(n=>n.AsObject().Remove("TargetedByDemandCount"),"missing-count");
            Mutate(n=>{n["WarCost"]=0;n["WarCostExact"]=0;},"empty-price");
            Mutate(n=>n["TerritoryIndex"]=12,"duplicate");
            Mutate(n=>n["Other"]=false,"extra-field");
            Mutate(n=>n["territoryIndex"]=11,"ambiguous-name");
            foreach(bool before in new[]{false,true}){
                Map(before,rows=>rows.RemoveAt(1),"incomplete-map");
                Map(before,rows=>rows.Add(rows[0]!.DeepClone()),"duplicate-marker");
                Map(before,rows=>rows[1]!["Claimed"]=false,"no-claim");
                Map(before,rows=>rows[0]!["Claimed"]=null,"unknown-claim");
                Map(before,rows=>rows[0]!["OwnerEmpireIndex"]=w.Args.I("empireId"),"other-holder");
                Map(before,rows=>rows[1]!["OwnerEmpireIndex"]=w.Seat,"selected-holder-on-context");
                Map(before,rows=>rows[1]!["OwnerEmpireIndex"]=null,"unknown-holder");
                Map(before,rows=>rows[0]!["ownerEmpireIndex"]=0,"ambiguous-holder");
            }
            Reject(w with{After=PE(w.After,n=>Options(n)[0]!["Connectivity"]="NearBorder")},"changed-link");
            Reject(w with{After=PE(w.After,n=>Offer(n)["IncludedTermsComplete"]=false)},"partial");
            Reject(w with{After=PE(w.After,n=>Offer(n)["IncludedTerritoriesCostExact"]=1)},"unrelated-charge");
            Reject(w with{After=PE(w.After,n=>Offer(n)["MoneyRetributionCount"]=null)},"unobserved-zero");
            if(editing){
                Reject(w with{After=PE(w.After,n=>Options(n).RemoveAt(2))},"lost-row");
                Reject(w with{After=PE(w.After,n=>Options(n)[1]!["FailureFlags"]="None")},"changed-context");
                Reject(w with{After=PE(w.After,n=>{
                    Options(n)[1]!["WarCost"]=19;Options(n)[1]!["WarCostExact"]=19;
                })},"changed-price");
                var signed=PJ(new{Delivery=new{Schema=1,BodyChars=w.Body.Length,BodySha256=Digest(w.Body)}});
                Verify(proof!=null && WinBodyResult(w,proof,signed)=="Match","unchanged-legacy-body");
                Verify(proof!=null && WinBodyResult(w,proof,signed,new WinReturn(8,MissingClock:true))=="Unverified",
                    "no-clock-no-receipt");
            }else{
                Reject(w with{After=PE(w.After,n=>Options(n).Add(Options(JsonNode.Parse(w.Before.GetRawText())!)[1]!.DeepClone()))},
                    "unselected-in-offer");
                Reject(w with{After=PE(w.After,n=>Options(n).Clear())},"missing-proposed-land");
            }
        }
    }
}
