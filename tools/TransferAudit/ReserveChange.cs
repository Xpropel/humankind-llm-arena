using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void ReserveChange(ActionWitness w,J old,J current,string op)
    {
        var (t,e,_,r,frame,_,native,p,arg,b,f,body,delivery)=w;
        void Step(string key,bool correct)=>CheckValue("GameEffect",t,e,r,frame,op+"."+key,"1",correct?"1":"0");
        string uid=p.S("battleUnitGuid");
        var va=old.P("ViewerTurn");var vz=current.P("ViewerTurn");
        J[] Own(J view)=>view.P("Report").List("Units").Where(row=>row.I("EmpireIndex")==e &&
            row.P("BattleUnitGuid").Value()==uid && row.B("IsVisibleToViewer") && row.P("IsDead").Value()=="False").ToArray();
        var early=Own(old);var latest=Own(current);
        Step("Unit",ulong.TryParse(uid,out ulong n) && n>0 && uid==arg.P("battleUnitId").Value() &&
            early.Length==1 && latest.Length==1 && va.B("OwnContenderVerified") && vz.B("OwnContenderVerified") &&
            va.S("OwnGroupRole")==vz.S("OwnGroupRole") && p.S("tileIndex")=="-1");
        if(early.Length!=1 || latest.Length!=1)return;
        var before=early[0];var after=latest[0];
        Step("SameActor",before.P("UnitGuid").D()>0 && before.P("UnitGuid").Value()==after.P("UnitGuid").Value() &&
            before.P("ArmyGuid").Value()==after.P("ArmyGuid").Value() && before.S("DefinitionName")==after.S("DefinitionName") &&
            before.P("TileIndex").Value()==p.S("from"));
        string[] Ids(J list)=>list.List("Units").Select(u=>u.Value()).ToArray();
        J[] Queue(J side)=>side.List("OwnReserves").Where(group=>Ids(group).Contains(uid)).ToArray();
        var beforeQueues=Queue(va);var afterQueues=Queue(vz);
        Step("Queue",va.B("OwnReserveQueuesComplete") && vz.B("OwnReserveQueuesComplete") && beforeQueues.Length==1 &&
            Ids(beforeQueues[0]).Distinct().Count()==Ids(beforeQueues[0]).Length &&
            "reserve:"+string.Join(",",Ids(beforeQueues[0]))==p.S("target"));
        if(beforeQueues.Length!=1)return;
        var source=beforeQueues[0];
        if(op=="reorder_reserve"){
            int position=arg.I("position");
            var list=Ids(source).ToList();
            Step("Reorder",native=="OrderBattleChangeReserveUnitOrder" && position>=1 && position<=list.Count &&
                position.ToString()==p.S("reservePosition") && source.List("Reorderable").Any(x=>x.Value()==uid) &&
                afterQueues.Length==1 && old.S("BattleState")==current.S("BattleState") && va.I("CurrentTurn")==vz.I("CurrentTurn") &&
                old.I("CurrentRound")==current.I("CurrentRound"));
            if(position<1 || position>list.Count || afterQueues.Length!=1)return;
            int previous=list.IndexOf(uid);list.RemoveAt(previous);list.Insert(position-1,uid);
            Step("Position",list.SequenceEqual(Ids(afterQueues[0])) && previous!=position-1);
        }else{
            int wdt=f.P("Meta").I("WorldWidth"),height=f.P("Meta").I("WorldHeight");
            int x=after.I("Column"),y=after.I("Row");
            Step("Deployment",native=="OrderBattleUnitConfirmDeployment" && before.S("BattleUnitState") is "Reserve" or "Deploying" &&
                after.S("BattleUnitState")=="Deployed" && after.P("IsUndeployed").Value()=="False" && afterQueues.Length==0 &&
                x>=0 && y>=0 && x<wdt && y<height && after.I("TileIndex")==y*(long)wdt+x);
        }
    }
}
