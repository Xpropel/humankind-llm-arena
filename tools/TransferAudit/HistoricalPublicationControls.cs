using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void HistoricalPublicationControls(ActionWitness w,Check[] rows,Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Case(bool ok,string name)=>check(ok,"retained-history."+name);
        string When(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        var game=rows.Where(x=>x.Stage=="GameEffect").ToArray();
        SimulationWitness Native(bool last){
            int frame=last?147:144;
            object Holder(int viewer){
                int[] dates=[50,50,50,53,53];
                var order=Enumerable.Range(0,dates.Length);
                object[] claims=viewer==1?[]:(last?order.Reverse():order).Select(i=>(object)new{
                    Slot=i+12,Viewer=2,Target=1,Created=dates[i],Kind="UnprovokedAttack",Count=1,
                    Gain="Money",Money=2000,Valid=false,Active=true,StoredValidity=false,EffectiveMoneyValidity=true}).ToArray();
                return new{Seat=viewer,IsAlive=true,Simulation=new{Seat=viewer,Frame=frame+1,
                    PersonalReadback=1,TermReadback=1,BilateralReadback=1,OutgoingDemands=claims,
                    Partners=new[]{new{Viewer=viewer,Peer=3-viewer,Since=25,State="Peace",Stalled=viewer==1 && !last,
                        Treaty=(object?)null,Agreement=(object?)null,Updated=last?145:133}}}};
            }
            var root=JsonSerializer.SerializeToElement(new{Version=1,DetailSchema=3,Token="test",Process=1,
                Game="game",Load="load",Turn=59,Frame=frame,Revision=0,Phase="Update",One=1000,Tiles=76*43,
                TermReadback=1,PersonalReadback=1,BilateralReadback=1,BeganUtc=When(last?12:6),Utc=When(last?19:9),
                Seats=new[]{Holder(1),Holder(2)}});
            var sim=root.List("Seats").First().P("Simulation");
            return new(59,1,frame,76,43,1000,sim,Digest(sim.GetRawText()),root);
        }
        var a=Native(false);var b=Native(true);
        Case(RetainedHistoricalClaims(w,a,b,game),"paired");
        var assessment=ObserveTarget(w,a,b,default,rows);
        Case(assessment.State=="ContextOnly" &&
            assessment.Evidence=="HistoricalMoneySetRetainedStallClearedNoNativeRefuserOrCrisis","no-credit");
        Case(!RetainedHistoricalClaims(w,a,b,game.Where(x=>x.Key!=RefusedDemandEvidenceKey).ToArray()),"no-effect");
        Case(!RetainedHistoricalClaims(w,a,b,game.Concat(game).ToArray()),"duplicate-effect");
        Case(!RetainedHistoricalClaims(w,a,b,game.Select(x=>x with{Seat=2}).ToArray()),"cross-seat");
        Case(!RetainedHistoricalClaims(w,a,b,game.Select(x=>x with{Status="Mismatch"}).ToArray()),"conflicted");
        Case(!RetainedHistoricalClaims(w,a,b with{NativeSha256=a.NativeSha256},game),"wrong-sim");
        JsonNode Side(JsonNode x,int i)=>x["Seats"]![i]!["Simulation"]!;
        JsonNode Sent(JsonNode x)=>Side(x,1)["OutgoingDemands"]!;
        JsonNode PeerLink(JsonNode x,int i)=>Side(x,i)["Partners"]![0]!;
        SimulationWitness Modified(SimulationWitness s,Action<JsonNode> change){
            var root=edit(s.Snapshot,change);
            var sim=root.List("Seats").First().P("Simulation");
            return s with{Snapshot=root,Actual=sim,NativeSha256=Digest(sim.GetRawText())};
        }
        void Deny(string label,Action<JsonNode> change){
            var bad=Modified(b,change);
            Case(!RetainedHistoricalClaims(w,a,bad,game) &&
                ObserveTarget(w,a,bad,default,rows).State is not ("Match" or "ContextOnly"),label);
        }
        Deny("missing-slot",n=>Sent(n).AsArray().RemoveAt(0));
        Deny("duplicate-slot",n=>Sent(n)[1]!["Slot"]=Sent(n)[0]!["Slot"]!.GetValue<int>());
        Deny("date-swapped",n=>{Sent(n)[0]!["Created"]=50;Sent(n)[4]!["Created"]=53;});
        Deny("same-total",n=>{Sent(n)[0]!["Money"]=1999;Sent(n)[1]!["Money"]=2001;});
        Deny("wrong-validity",n=>Sent(n)[1]!["Valid"]=true);
        Deny("expired",n=>Sent(n)[2]!["EffectiveMoneyValidity"]=false);
        Deny("not-active",n=>Sent(n)[0]!["Active"]=false);
        Deny("wrong-issuer",n=>Sent(n)[2]!["Viewer"]=1);
        Deny("counter-claims",n=>Side(n,0)["OutgoingDemands"]=Sent(n).DeepClone());
        Deny("stall-persists",n=>PeerLink(n,0)["Stalled"]=true);
        Deny("reverse-stall",n=>PeerLink(n,1)["Stalled"]=true);
        Deny("partner-update",n=>PeerLink(n,1)["Updated"]=146);
        Deny("stale-both",n=>{PeerLink(n,0)["Updated"]=144;PeerLink(n,1)["Updated"]=144;});
        Deny("new-agreement",n=>PeerLink(n,1)["Agreement"]="other");
        Deny("no-treaty-field",n=>PeerLink(n,0).AsObject().Remove("Treaty"));
        Deny("inactive",n=>n["Seats"]![1]!["IsAlive"]=false);
        Deny("duplicate-seat",n=>n["Seats"]!.AsArray().Add(n["Seats"]![1]!.DeepClone()));
        Deny("other-native-tick",n=>Side(n,1)["Frame"]=147);
        Deny("missing-channel",n=>Side(n,1)["PersonalReadback"]=0);
        Deny("wrong-phase",n=>n["Phase"]="Unknown");
        Deny("clock-overlap",n=>n["BeganUtc"]=When(10));
        Deny("late",n=>n["Utc"]=When(21));
        Deny("reverse",n=>n["BeganUtc"]=When(20));
        Deny("token",n=>n["Token"]="other");
        Deny("load",n=>n["Load"]="different");
        Deny("process",n=>n["Process"]=2);
        // A tampered but internally stable slot set must still match public date multiplicities.
        void Shift(JsonNode n){foreach(var row in Sent(n).AsArray())row!["Created"]=50;}
        Case(!RetainedHistoricalClaims(w,Modified(a,Shift),Modified(b,Shift),game),"stable-wrong-distribution");
    }
}
