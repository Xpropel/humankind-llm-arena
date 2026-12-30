using J=System.Text.Json.JsonElement;
using System.Text.Json;

internal sealed partial class Trial
{
    static void ContinuationDisplayControls(Action<bool,string> check)
    {
        static J Actor(ulong army,bool? selected,bool active=true,int owner=0)=>JsonSerializer.SerializeToElement(new{
            ArmyGuid=army,OwnerEmpireIndex=owner,OwnCondition=new{HasGoToAction=active,CanFurtherGoToAction=selected}});
        static J View(J first,J second)=>JsonSerializer.SerializeToElement(new{
            Meta=new{Turn=9,EmpireIndex=0,SandboxFrame=12,SeatObservationSequence=17,IsAlive=true},
            UnavailableSections=Array.Empty<string>(),Military=new{OwnArmiesTotalCount=2,OwnArmies=new[]{first,second}}});
        static J Wire(string ids="21",int frame=12)=>JsonSerializer.SerializeToElement(new{
            tools=new[]{new{type="function",function=new{name="army_upkeep",parameters=new{properties=new{
                op=new{type="string",examples=new[]{"continue_routes"}},armyIds=new{type="string",examples=new[]{ids},
                description="For continue_routes only. Use the latest complete CanFurtherGoToAction CSV. Live now: "+
                    $"T9 E0 F{frame} complete armyIds=\"{ids}\". Check again after movement."}
            }}}}}});
        const string title="## [L2.9] Military";
        const string left="- **Own Army `armyId=\"21\"`** @ **(2,4)** Terr#1, GoTo=`(3,4)` [DestinationTurn=0] [CanFurtherGoToAction=True]";
        const string right="- **Own Army `armyId=\"103\"`** @ **(1,5)** Terr#2, GoTo=`(9,5)` [DestinationTurn=2] [CanFurtherGoToAction=False]";
        const string footer="- T9 E0 F12 O17 | CanFurtherGoToAction marks the current continuation group. Route flags alone do not confirm movement or arrival.";
        string[] complete=[title,left,right,footer,"### Diplomacy, Trade, Grievances"];
        var view=View(Actor(21,true),Actor(103,false));var wire=Wire();
        int index=0;
        void Verify(string? status,string[]? lines=null,J? snapshot=null,J? schema=null)=>
            check(ContinuationDisplay(snapshot??view,schema??wire,lines??complete,9,0,12)==status,"opening.continuation."+(++index));

        Verify("Match");
        Verify("Match",[title,right,left,footer]);
        Verify("Match",[title,left,right.Replace("False","True"),footer],
            View(Actor(21,true),Actor(103,true)),Wire("21,103"));
        Verify(null,[title,"- **Own Army `armyId=\"21\"`** @ **(2,4)**"]);
        Verify(null,[title,"### Diplomacy, Trade, Grievances",left,right,footer]);
        Verify(null,[title,"<!-- LAYER 3: DIPLOMATIC MESSAGES -->",left,right,footer]);
        Verify("Mismatch",[title,left,right]);
        Verify("Mismatch",[title,left,footer]);
        Verify("Mismatch",[title,left,left,right,footer]);
        Verify("Mismatch",[title,left,right,footer,footer]);
        Verify("Mismatch",[title,left,right.Replace("False","True"),footer]);
        Verify("Mismatch",[title,left.Replace("True","unknown"),right,footer]);
        Verify("Mismatch",[title,left+" [CanFurtherGoToAction=True]",right,footer]);
        Verify("Mismatch",[title,left,right,footer.Replace("O17","O18")]);
        Verify("Mismatch",[title,left.Replace("21","22"),right,footer]);
        Verify("Mismatch",snapshot:View(Actor(21,true),Actor(103,null)));
        Verify("Mismatch",snapshot:View(Actor(21,true),Actor(21,false)));
        Verify("Mismatch",snapshot:View(Actor(21,true),Actor(103,false,owner:1)));
        Verify("Mismatch",snapshot:View(Actor(21,true,false),Actor(103,false)));
        Verify("Mismatch",schema:Wire("21,103"));
        Verify("Mismatch",schema:Wire("103"));
        Verify("UnverifiedMenu",schema:Wire("21",13));
        Verify("UnverifiedMenu",schema:Wire("21,21"));
        Verify("UnverifiedMenu",schema:Wire("103,21"));
    }
}
