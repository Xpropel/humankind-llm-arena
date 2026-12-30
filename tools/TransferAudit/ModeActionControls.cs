using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void ModeActionControls(Action<bool,string> verify)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Change(J src,Action<JsonNode> change){
            var root=JsonNode.Parse(src.GetRawText())!;change(root);return Data(root);
        }
        var origin=new {ability=ScientistMode,settlementGuid="757"};
        var selected=new {ability=ScientistMode,cityId="757"};
        J Player(int frame,bool on)=>Data(new{
            Meta=new{EmpireIndex=2,Turn=4,SandboxFrame=frame,WorldWidth=12,WorldHeight=19,GameId="session",LoadId="scope",
                BridgeVersion="0.6.20",CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame),SeatObservationSequence=frame},
            EraAndCulture=new{AffinityOrientation="Scientist",AffinityTargets=new{Turn=4,SandboxFrame=frame,ViewerEmpireIndex=2,
                Ability=ScientistMode,Targets=new[]{new{TargetId=757,ToggledOn=on,ActiveTurnsRemaining=on?2:0,MinActiveLockTurns=0,
                    CooldownDuration=5,CooldownTurns=on?0:5}}}},
            Settlements=new[]{new{Status="City",SettlementGuid=757,TileIndex=15,MainTerritoryIndex=8,Column=3,Row=1,
                IndustryModeActive=false,ScienceModeActive=on,LiveMeasures=new{
                    ExactYields=new{Industry=on?0:9,Science=on?14:3,Money=2,ProductionNetBeforeAffinityBonus=9,ScienceNetBeforeAffinityBonus=3},
                    ProductionNetAfterAffinityBonusesExact=9,ScienceNetAfterAffinityBonusesExact=on?14:3}}},
            Economy=new{ResearchNetExact=on?15.875m:4.875m,MoneyNetExact=on?-2:0},UnavailableSections=Array.Empty<string>()});
        SimulationWitness SourceAt(int f,bool on){
            var record=Data(new{ModeReadback=1,EconomicReadback=1,Frame=f+1,Seat=2,
                Balances=new{ResearchRate=on?15875:4875,EconomyRate=on?-2000:0},
                Settlements=new[]{new{Id=757,Status="City",Column=3,Row=1,Modes=new{Flags=new{Industry=false,Science=on},
                    Industry=9000,Science=on?14000:3000}}}});
            return new(4,2,f,12,19,1000,record,Digest(record.GetRawText()));
        }
        string text="scientist_science_mode (cityId=757) | ModeState=OFF | post-off cooldown 5t | "+
            "City raw/turn: Ind 0 -> 9, Sci 14 -> 3, Money 2 -> 2 | City affinity-adjusted: Ind 9->9 then 9->9, Sci 3->14 then 3->3 | "+
            "Empire net/turn: Research 15.875 -> 4.875, Money -2 -> 0. Observed rates F167 -> F171 | city queue Industry +9 | "+
            "empire Research -11, Money +2 per turn. These are net changes across the whole interval. | CooldownRemaining=5t";
        var w=new ActionWitness(4,2,0,2,171,"use_affinity_ability","OrderToggleScienceModeAt",Data(origin),Data(selected),
            Player(167,true),Player(171,false),text,null);
        var early=SourceAt(167,true);var late=SourceAt(171,false);
        bool MatchAction(ActionWitness v)=>ModeTransition(v,out var x,out var y) && ModeFeedback(v,x,y);
        string Direct(SimulationWitness b)=>ModeTarget(w,early,b).State;
        verify(MatchAction(w) && Direct(late)=="Match","22.mode.stop-science");
        string reform=text.Replace("City raw/turn: Ind 0 -> 9, Sci 14 -> 3, Money 2 -> 2 | City affinity-adjusted:",
            "City per turn: Queue input 0 -> 9, City Science 14 -> 3, City Money 2 -> 2 | City modifiers by frame:")
            .Replace("whole interval.","whole interval. Use queue input for construction and empire net for the budget.");
        verify(MatchAction(w with{Body=reform}) && !MatchAction(w with{Body=reform.Replace("Industry +9","Industry 0")}) &&
            !MatchAction(w with{Body=text.Replace("Industry +9","Industry 0")}),"61.mode.actual-production");
        int seq139=0;void Mode(bool trueValue)=>verify(trueValue,"139.production."+(++seq139));
        const string flag=" City production for 757: disabled at F167 -> enabled at F171. Check the current queue menu for new entries.";
        J AddFlag(J v,bool value)=>Change(v,x=>{
            x["Meta"]!["IsAlive"]=true;var site=x["Settlements"]![0]!;
            site["IsAbleToProduce"]=value;site["MoneyModeActive"]=false;
            site["ConstructionQueue"]=new JsonArray();site["ObservedConstructionQueueLength"]=0;
        });
        var withFlag=w with{Before=AddFlag(w.Before,false),After=AddFlag(w.After,true),Body=reform.Replace("budget.","budget."+flag)};
        Mode(MatchAction(withFlag));Mode(MatchAction(withFlag with{Body=reform}));
        Mode(!MatchAction(w with{Body=withFlag.Body}));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["WorldSeed"]=1,x=>x["Meta"]!["IsAlive"]=false,
            x=>x["Settlements"]![0]!["IsAbleToProduce"]=null,
            x=>x["Settlements"]![0]!["MoneyModeActive"]=true,
            x=>x["Settlements"]![0]!["ObservedConstructionQueueLength"]=1,
            x=>x["Settlements"]![0]!["ConstructionQueue"]=null}){
            Mode(!MatchAction(withFlag with{Before=Change(withFlag.Before,change)}));
            Mode(!MatchAction(withFlag with{After=Change(withFlag.After,change)}));
        }
        Mode(!MatchAction(withFlag with{Before=AddFlag(w.Before,true)}));
        Mode(!MatchAction(withFlag with{After=AddFlag(w.After,false)}));
        foreach(string token in new[]{"production for 757","enabled at","disabled at","F167 -> enabled","F171. Check","queue menu","new entries."})
            Mode(!MatchAction(withFlag with{Body=withFlag.Body.Replace(token,"wrong")}));
        Mode(!MatchAction(withFlag with{Body=withFlag.Body+flag}));
        Mode(!MatchAction(withFlag with{Body=text+flag}));
        var wrong=w with{Before=Change(w.Before,n=>n["Settlements"]![0]!["LiveMeasures"]!["ExactYields"]!["Industry"]=9)};
        verify(!MatchAction(wrong) && ModeTarget(wrong,early,late).State=="Mismatch","61.mode.wrong-queue");
        var old=w with{Before=Change(w.Before,n=>n["Settlements"]![0]!["LiveMeasures"]!["ExactYields"]!["Science"]=3)};
        verify(!MatchAction(old) && ModeTarget(old,early,late).State=="Mismatch","61.mode.wrong-science");
        verify(!MatchAction(w with{Args=Data(selected with{ability=BuilderMode})}) &&
            !MatchAction(w with{Args=Data(selected with{cityId="758"})}) &&
            !MatchAction(w with{Order="OrderToggleIndustryModeAt"}) &&
            !MatchAction(w with{After=Player(171,true)}),"22.mode.issued-and-actual");
        verify(!MatchAction(w with{Body=text.Replace("757","7570")}) && !MatchAction(w with{Body=text+" ModeState=ON"}) &&
            !MatchAction(w with{Body=text.Replace("-11","+11")}) && !MatchAction(w with{Body=text.Replace("-2 -> 0","-2 -> 1")}) &&
            !MatchAction(w with{Body=text.Replace("CooldownRemaining=5t","CooldownRemaining=4t")}),"22.mode.exact-body");
        verify(Direct(late with{Actual=Change(late.Actual,r=>r["Settlements"]![0]!["Modes"]!["Flags"]!["Science"]=true)})=="Mismatch" &&
            Direct(late with{Actual=Change(late.Actual,r=>r["Settlements"]![0]!["Column"]=7)})=="Mismatch" &&
            Direct(late with{Viewer=1})=="Mismatch" && Direct(late with{Frame=173})=="Mismatch","22.mode.bound-native");
        verify(Direct(late with{Actual=Change(late.Actual,r=>r["Settlements"]![0]!["Modes"]!["Science"]=3001)})=="Mismatch" &&
            Direct(late with{Actual=Change(late.Actual,r=>r["Balances"]!["EconomyRate"]=1)})=="Mismatch" &&
            Direct(late with{Actual=Change(late.Actual,r=>r["Balances"]!["ResearchRate"]=4876)})=="Mismatch",
            "22.mode.exact-thousandths");
        verify(Direct(late with{Actual=Change(late.Actual,r=>r["ModeReadback"]=null)})=="Unavailable" &&
            Direct(late with{Actual=Change(late.Actual,r=>r["Settlements"]![0]!["Modes"]!["Science"]=int.MaxValue)})=="Unavailable",
            "22.mode.legacy-or-missing");
        checks.Clear();CheckMode(w);
        verify(checks.Count==2 && checks.All(c=>c.Status=="Match"),"22.mode.joined");
        checks.Clear();CheckMode(w with{Delivery="NoFollowingRequest"});
        verify(checks.Single(c=>c.Stage=="GameEffect").Status=="Match" &&
            checks.Single(c=>c.Stage=="FeedbackFacts").Status=="NoFollowingRequest","22.mode.delivery-unavailable");
        checks.Clear();
    }
}
