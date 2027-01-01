using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ActionNameControls(Action<bool,string> check)
    {
        void Case(string name,string json,bool expected)
        {
            using var doc=JsonDocument.Parse(json);
            var view=doc.RootElement;
            check(UniqueViewKeys(view,true)==expected && UniqueViewKeys(view)==expected &&
                UniqueKeys(view)==expected,"R313.keys."+name);
        }
        Case("escaped", """[{"Name":1},{"Na\u006de":1},{"Name":1,"name":2}]""",true);
        Case("reordered", """[{"k":1,"id":2},{"id":3,"k":4},{"id":5},{"k":6,"extra":7}]""",true);
        Case("aliased", """[{"k":1,"id":2},{"id":3,"\u0069d":4}]""",false);
        Case("parent", """{"x":[[{"x":1}],[{"x":2}]],"\u0078":3}""",false);
        Case("empty", """[{"":1},[{"":1,"":2}]]""",false);
        Case("unicode", """[{"\u03A9":1},{"\u03A9":2,"\u03C9":3},{"\uD83C\uDF0D":4}]""",true);
        string wide=string.Join(",",Enumerable.Range(0,90).Select(i=>"\"k"+i+"\":0"));
        string longKey="\""+new string('x',128)+"\":0";
        Case("overflow","[{"+wide+"},{"+wide+","+longKey+"}]",true);
        Case("overflow-duplicate","[{"+wide+"},{"+wide+",\"k1\":0}]",false);
        Case("long-duplicate","[{"+longKey+"},{"+longKey+","+longKey+"}]",false);
        string prefix="{\"Map\":{\"ExploredHexTiles\":["+string.Concat(Enumerable.Repeat(
            """{"TileIndex":1,"Flags":{"A":1,"B":true},"Id":4},""",2048));
        Case("final-cell",prefix+"""{"TileIndex":2,"Flags":{"A":1,"B":false},"Id":5}]}}""",true);
        Case("final-cell-nested-duplicate",prefix+"""{"TileIndex":2,"Flags":{"A":1,"\u0041":false},"Id":5}]}}""",false);
    }

    // The regular reader supplies a detached control. Run the same two calls
    // through the borrowed path, then inspect all stored facts after disposal.
    static void ActionPageLifetimeControls(Trial trial,Trial baseline,J owner,J alias,string label,Action<bool,string> check)
    {
        void Test(bool ok,string name)=>check(ok,"R313.order-page."+label+"."+name);
        trial.hasDecisionMarkers=baseline.hasDecisionMarkers=true;
        // No player timestamp in this fixture. A matching native frame with
        // two revisions must remain ambiguous. Other frames stay unpaired.
        const string marker="00000000000000000000000000000001";
        int frame=label=="packed"?27:31;
        string Sample(int revision)=>JsonSerializer.Serialize(new{
            Game="game",Load="load",Token=marker,Process=7,Version=1,DetailSchema=3,Turn=3,Frame=frame,
            One=1000,Tiles=24,Revision=revision,BeganUtc=DateTimeOffset.UnixEpoch.AddSeconds(revision*3+1),
            Utc=DateTimeOffset.UnixEpoch.AddSeconds(revision*3+2),
            Seats=Enumerable.Range(0,4).Select(seat=>new{Seat=seat,Reading=revision})});
        var bytes=System.Text.Encoding.UTF8.GetBytes(Sample(0)+"\n"+Sample(1)+"\n");
        foreach(var audit in new[]{trial,baseline}){
            using var stream=new MemoryStream(bytes,false);
            audit.ReadSampleRows(stream,audit.live,7,marker);
        }
        J Old(J row)=>baseline.ReadView(row.S("RelativePath"),3,1,27,row.S("Sha256"),false);
        var prior=Old(owner);
        var following=Old(alias);
        using(var first=trial.OpenOrderPage(owner,3,1,"battle_command","battle_tactical",false,out var before))
        using(var last=trial.OpenOrderPage(alias,3,1,"battle_command","battle_tactical",false,out var after)){
            Test(first!=null && last!=null && before.Equals(first.RootElement) && after.Equals(last.RootElement) &&
                !before.Equals(after) && before.GetRawText()==prior.GetRawText() &&
                after.GetRawText()==following.GetRawText() && before.P("Sample")[0].GetRawText()=="1.00" &&
                after.P("Sample")[1].GetRawText()=="1E-3","both-active");
        }
        Test(trial.actionPages.Values.All(x=>x.Inspected) && trial.fieldViews.SetEquals(baseline.fieldViews) &&
            trial.decisionImages.SetEquals(baseline.decisionImages) && trial.decisionImages.Count==1 &&
            trial.sampledViews.SetEquals(baseline.sampledViews) && trial.sampledViews.Count==1 &&
            trial.checks.SequenceEqual(baseline.checks) && trial.referenceDigest==Digest(bytes) &&
            trial.revisions[(3,frame)] is [var zero,var one] && zero.Equals(trial.samples[(3,frame)]) &&
            one.I("Revision")==1 && trial.directByView.Count==0 &&
            (frame==27 ? trial.checks is [{Stage:"NativeClock",Status:"Ambiguous"},
                {Stage:"NativeRevision",Status:"Ambiguous"},{Stage:"EngineFrame",Status:"Ambiguous"}] :
                trial.checks is [{Stage:"EngineFrame",Status:"NoNativeFrame"}]) &&
            JsonSerializer.Serialize(trial.FieldReport())==JsonSerializer.Serialize(baseline.FieldReport()),
            "same-effects-after-scope");
        // Both index entries describe the same bytes and the same perspective.
        // A second archive reference must not create a second decision clock.
        var expectedImage=new DecisionImage(3,1,27,false,owner.S("Sha256"),0,null);
        Test(owner.S("Sha256")==alias.S("Sha256") && trial.decisionImages.Contains(expectedImage) &&
            baseline.decisionImages.Contains(expectedImage),"single-unclocked-image");
        void Detached(string tool,string action,bool paired)
        {
            J saved;
            using(var ownerDoc=trial.OpenOrderPage(alias,3,1,tool,action,paired,out saved))
                Require(ownerDoc==null,"Unexpected scoped page for a retained witness");
            Test(saved.GetRawText()==following.GetRawText() && saved.P("Sample")[2].GetString()=="\u00e9",
                "detached-"+action);
        }
        Detached("move_army","move_army",true);
        Detached("trade_buy","trade_resource",false);
        Detached("army_cursor_order","army_cursor_order",false);
        Detached("future_tool","unknown",false);
        Test(trial.decisionImages.SetEquals(new[]{expectedImage}) && trial.sampledViews.Count==1 &&
            trial.checks.SequenceEqual(baseline.checks),"retained-reads-stay-deduplicated");
        Test(UseScopedOrderPage("move_army","move_army",false) &&
            UseScopedOrderPage("city_buyout","buyout_construction",false) &&
            UseScopedOrderPage("city_queue","enqueue_construction",false) &&
            UseScopedOrderPage("research_queue","move_technology",false) &&
            !UseScopedOrderPage("move_army","trade_resource",false),"allow-list");
        bool blocked=false;
        using(var resident=trial.OpenOrderPage(owner,3,1,"move_army","move_army",false,out var held)){
            try{
                using var wrong=trial.OpenOrderPage(alias,3,2,"move_army","move_army",false,out _);
            }catch(InvalidDataException){blocked=true;}
            Test(resident!=null && blocked && held.GetRawText()==prior.GetRawText(),"wrong-second-seat");
        }
    }

    // A repeated frame makes the real CompareActions loop leave before any
    // execution file is opened. The action and its missing clock remain visible.
    static void ActionPageStopControls(Func<Trial> open,Action<J> order,Action<J[]> rows,
        J owner,J alias,Action<bool,string> check)
    {
        var id=new string('b',32);
        const string name="battle_command",kind="battle_tactical";
        J Index(J record,string stage)=>PE(record,n=>{
            n["ActionId"]="test";n["ActionType"]=kind;n["ToolName"]=name;n["Stage"]=stage;
        });
        order(PJ(new{Turn=3,EmpireIndex=1,SubPhaseIndex=1,Round=1,ActionId="test",ActionType=kind,
            ToolCallId="test",ReceiptId=id,OrderType="OrderBattleAttack",Outcome="Applied",
            Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>()}));
        rows([Index(owner,"pre_action"),Index(alias,"post_settle")]);
        var audit=open();
        var tool=PJ(new{Turn=3,EmpireIndex=1,Round=1,ToolCallId="test",ReceiptId=id,ToolName=name,OrderRows=1,
            ProviderCallSequence=1});
        audit.CompareActions(3,1,1,1,tool,"",null);
        check(audit.outcomes is [{State:"MissingFrames",NativePaired:false,Frame:27,InputFrame:27}] &&
            audit.actionPages.Values.All(x=>x.Inspected) && audit.fieldViews.Count==1 &&
            audit.checks.Count(c=>c.Stage=="ActionFrames" && c.Status=="Mismatch")==1 &&
            audit.executionRequired==0,"R313.order-page.same-frame-no-credit");
    }
}
