using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampMenuBudgetTests(Action<string,Action> run)
    {
        run("SR37-18 disabled camp button prices are general minima with an exact matched currency and clock",()=>
        {
            FormationButton Button(bool influence=true){
                string label=influence?"NotEnoughMinimumInfluence":"NotEnoughMinimumMoney";
                return new(){Name="CreateCamp",Ready=false,OwnRestrictions=[label],
                    FailureFlags=[new(){EnumType="ArmyActionFailureFlags_Part1",MaskHex="0x0",Names=[]},
                        new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex=influence?"0x10":"0x08",Names=[label]}],
                    Influence=5,InfluenceExact=5,Money=10.625f,MoneyExact=10.625m};
            }
            string Read(FormationButton? b,bool influence=true,decimal? balance=3,float? shown=3,int frame=363)=>
                CampAffordability.ButtonMinimum(b,balance,shown,363,frame,influence);
            string general=Read(Button());
            Assert(general.Contains("General minimum Influence=5") && general.Contains("Button shortfall=2") &&
                general.Contains("separate quote") && !general.Contains("Money=") && !general.Contains("Camp site quote"),
                "Combined money and influence or certified an unaffordable site");
            string money=Read(Button(false),false,0,0);
            Assert(money.Contains("General minimum Money=10.625") && money.Contains("Button shortfall=10.625") &&
                !money.Contains("Influence="),"Missing or mislabeled zero-stock amount");
            Assert(Read(null)=="" && Read(Button(),false)=="" && Read(Button(false))=="" &&
                Read(Button(),frame:362)=="" && Read(Button(),frame:364)=="" &&
                Read(Button(),balance:null)=="" && Read(Button(),shown:2)=="" && Read(Button(),balance:5,shown:5)=="",
                "Stale balance, unknown stock or wrong button accepted");
            foreach(Action<FormationButton> change in new Action<FormationButton>[]{
                b=>b.Ready=true,b=>b.Ready=null,b=>b.Name="FoundCity",
                b=>b.InfluenceExact=0,b=>b.InfluenceExact=null,b=>b.InfluenceExact=int.MaxValue,b=>b.Influence=float.NaN,
                b=>b.Influence=4,b=>b.FailureFlags[1].MaskHex="0x8",b=>b.FailureFlags[1].MaskHex="0x0",
                b=>b.FailureFlags[1].Names=["NotEnoughInfluence"],
                b=>b.FailureFlags[1].Names=["NotEnoughMinimumInfluence","NotEnoughMinimumMoney"],
                b=>b.FailureFlags[0].Names=["NoPOIAllowed"],b=>b.FailureFlags.RemoveAt(0),b=>b.FailureFlags=null!}){
                var b=Button();change(b);Assert(Read(b)=="","Ambiguous minimum price disclosed");
            }
        });
    }
}
