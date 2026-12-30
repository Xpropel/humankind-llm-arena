using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MarchControls(Action<bool,string> check)
    {
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        J Edit(J j,Action<JsonNode> change){
            var copy=JsonNode.Parse(j.GetRawText())!;change(copy);return Data(copy);
        }
        PairedControls(check,Edit);
        var arg=Data(new{armyId="690",x=30,y=31,maxTurns=2});
        var p=Data(new{armyGuid="690",tileIndex="2386",maxTurns="2"});
        bool Admitted(J a,J cmd)=>MoveSelection(a,cmd,76,43);
        check(Admitted(arg,p) && !Admitted(Edit(arg,n=>n["maxTurns"]=1),p) &&
            !Admitted(Edit(arg,n=>n["armyId"]=690),p) && !Admitted(Edit(arg,n=>n["x"]=31),p) &&
            !Admitted(arg,Edit(p,n=>n["maxTurns"]=2)) && !Admitted(arg,Edit(p,n=>n["other"]="1")) &&
            !Admitted(Edit(arg,n=>n["ghost"]=true),p),"04.march.intent");
        var via=Edit(arg,n=>n["forcedPenultimateTile"]=2462);var bound=Edit(p,n=>n["forcedPenultimateTile"]="2462");
        check(Admitted(via,bound) && !Admitted(via,p) && !Admitted(arg,bound) &&
            !Admitted(Edit(via,n=>n["forcedPenultimateTile"]=2461),bound) &&
            !Admitted(Edit(via,n=>n["forcedPenultimateTile"]=5000),Edit(bound,n=>n["forcedPenultimateTile"]="5000")),
            "04.march.selected-approach");
        foreach(string key in new[]{"acceptFriendlyAtDestination","acceptHostileAtDestination","acceptDirectTransition",
            "lastTransitionShouldNotEmbarkOrDisembark","oneStepBeforeDestinationMustBeStoppable"}){
            var on=Edit(arg,n=>n[key]=true);var off=Edit(arg,n=>n[key]=false);
            var yes=Edit(p,n=>n[key]="True");var no=Edit(p,n=>n[key]="false");
            check(Admitted(on,yes) && Admitted(off,no) && !Admitted(on,no) && !Admitted(off,yes) &&
                !Admitted(off,p) && !Admitted(arg,no) && !Admitted(Edit(arg,n=>n[key]="false"),no) &&
                !Admitted(Edit(arg,n=>n[key]=null),no) && !Admitted(off,Edit(p,n=>n[key]=" false ")) &&
                !Admitted(off,Edit(p,n=>n[key]=false)),"04.march."+key);
        }
        var m=Data(new{Viewer=2,Army=690,Turn=4,Width=7,Height=5,Roster=Digest("691,877")});
        var middle=Data(new{Tile=15,Frame=44});
        byte[] mask=[255,255,255,255,7];
        var witness=Data(new{Turn=4,Frame=44,TravelReadback=1,CommandReadback=1,BilateralReadback=1,EconomicReadback=1,DetailSchema=3,Tiles=35,
            Seats=new[]{new{Seat=2,VisibleMask=mask,ExploredMask=mask,OwnArmies=new[]{new{Id=690,TileIndex=15}},
                Simulation=new{Seat=2,Frame=45,TravelReadback=1,Travel=new[]{new{Viewer=2,Id=690,Column=1,Row=2,
                    Units=new[]{new{Id=877},new{Id=691}}}}}}}});
        string Validate(J sample)=>ValidateMarchPoint(sample,m,middle);
        check(Validate(witness)=="Match" && Validate(Edit(witness,n=>n["Seats"]![0]!["OwnArmies"]![0]!["TileIndex"]=16))=="Mismatch" &&
            Validate(Edit(witness,n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Row"]=1))=="Mismatch" &&
            Validate(Edit(witness,n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Units"]![0]!["Id"]=691))=="Mismatch",
            "04.march.corroborated-positions");
        check(Validate(Edit(witness,n=>n["Seats"]![0]!["VisibleMask"]="AA=="))=="NoVisiblePosition" &&
            Validate(Edit(witness,n=>n["Seats"]![0]!["ExploredMask"]="invalid"))=="NoVisiblePosition" &&
            Validate(Edit(witness,n=>n["Seats"]![0]!["Simulation"]!["Frame"]=48))!="Match" &&
            Validate(Edit(witness,n=>n["Frame"]=42))!="Match" && Validate(Edit(witness,n=>n["Turn"]=3))!="Match" &&
            Validate(Edit(witness,n=>n["Seats"]![0]!["Seat"]=1))!="Match","04.march.as-of-scope");
    }
}
