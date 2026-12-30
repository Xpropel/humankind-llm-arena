using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A launch reaches confirmation. It does not prove the subsequent confirmation or any combat outcome.
    TargetAssessment AssaultToConfirmation(ActionWitness w,SimulationWitness a,SimulationWitness b,
        J pre,J post,Check[] action)
    {
        static bool NativeId(J x,string key)=>x.P(key).ValueKind==JsonValueKind.Number &&
            x.P(key).TryGetUInt64(out ulong value) && value>0;
        var p=w.Parameters;var arg=w.Args;string id=p.S("battleGuid");
        const string name="siege_command",kind="manage_siege",order="OrderBattleLaunchCityAssault";
        string actionId=w.Primary.S("ActionId");
        bool Pair(J row,string stage,int frame)=>row.S("ToolName")==name && row.S("ActionType")==kind &&
            row.S("ActionId")==actionId && row.S("Stage")==stage && row.I("Turn")==w.T &&
            row.I("Seat")==w.Seat && row.I("SandboxFrame")==frame;
        if(w.Kind!=kind || w.Order!=order || actionId=="" || w.Primary.S("ActionType")!=kind ||
            w.Primary.S("OrderType")!=order || w.Primary.I("OutcomeKind")!=1 || !SuccessfulOrder(w.Primary) ||
            !Pair(pre,"pre_action",a.Frame) || !Pair(post,"post_settle",b.Frame) ||
            pre.I("Seq")<0 || post.I("Seq")<=pre.I("Seq") || w.Delivery!=null ||
            !PositiveId(id) || p.S("decision")!="assault" || arg.S("action")!="assault" ||
            arg.S("battleId")!=id || !UniqueKeys(p) || !UniqueKeys(arg) ||
            p.EnumerateObject().Count()!=2 || arg.EnumerateObject().Count()!=2)
            return Unread("UnboundAssaultCommand");

        bool Passed(IEnumerable<Check> source,string stage,string key,int frame)=>
            source.Where(c=>c.Stage==stage && c.Key==key && c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round)
                .Take(2).ToArray() is [var hit] && hit.Frame==frame && hit.Status=="Match" &&
            (stage!="OrderBinding" || hit.Expected=="1" && hit.Seen=="1");
        if(!Passed(checks,"ChosenTool",name,-1) || !Passed(checks,"OrderBinding",name,-1) ||
            !Passed(checks,"ArgumentSchema",name,a.Frame) || !Passed(checks,"FeedbackInRequest",name,-1) ||
            !Passed(checks,"WholeFeedbackBody",name,w.Frame) ||
            !Passed(action,"OrderReceipt",kind,-1) || !Passed(action,"OrderReceipt",kind+".Execution",w.Frame) ||
            !Passed(action,"ExecutionPair",kind,w.Frame) || !Passed(action,"ActionFrames",kind,w.Frame) ||
            !Passed(action,"FeedbackFacts","assault.Decision",w.Frame) ||
            !new[]{"Bound","Siege","CityRole","Assault"}.All(x=>Passed(action,"GameEffect","assault."+x,w.Frame)))
            return Unread("UnboundAssaultDelivery");

        var meta=w.Before.P("Meta");var final=w.After.P("Meta");
        if(!WitnessPair(a,b,w.T,w.Seat,meta.I("SandboxFrame"),w.Frame) || meta.S("GameId")=="" ||
            meta.S("LoadId")=="" || meta.S("GameId")!=final.S("GameId") || meta.S("LoadId")!=final.S("LoadId") ||
            Stamp(meta,"CapturedAtUtc") is not {} began || Stamp(final,"CapturedAtUtc") is not {} ended || ended<=began ||
            Stamp(b.Snapshot,"BeganUtc") is not {} second || second<=began)
            return Unread("UnboundAssaultClock");

        bool Flag(J row,string key,bool value)=>row.P(key).ValueKind==(value?JsonValueKind.True:JsonValueKind.False);
        bool OneSide(SimulationWitness witness,J view,bool after,out J battle,out J siege)
        {
            battle=siege=default;
            var m=view.P("Meta");var raw=witness.Actual;var sample=witness.Snapshot;
            int revision=sample.I("Revision"),frame=witness.Frame;
            if(!m.B("IsAlive") || m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T || m.I("SandboxFrame")!=frame ||
                m.I("WorldWidth")!=witness.Width || m.I("WorldHeight")!=witness.Height ||
                view.At("Economy.FixedPointScale").D()!=witness.Scale ||
                !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") ||
                sample.I("Turn")!=w.T || sample.I("Frame")!=frame || sample.I("One")!=witness.Scale ||
                sample.I("Tiles")!=(long)witness.Width*witness.Height || CommandVersion(sample)!=1 ||
                raw.I("CommandReadback")!=1 || revision<0 ||
                Stamp(sample,"BeganUtc") is not {} start || Stamp(sample,"Utc") is not {} finish || finish<start ||
                !revisions.TryGetValue((w.T,frame),out var group) ||
                revision>=group.Count || RevisionFor(group,Stamp(m,"CapturedAtUtc"))!=revision ||
                !group[revision].Equals(sample) && group[revision].GetRawText()!=sample.GetRawText() ||
                sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var owner] ||
                !raw.Known() || !owner.P("Simulation").Known() || owner.P("Simulation").GetRawText()!=raw.GetRawText() ||
                !Digest(raw.GetRawText()).Same(witness.NativeSha256))return false;
            var military=view.P("Military");
            if(military.List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==id).Take(2).ToArray() is not [var shown] ||
               military.List("ActiveSieges").Where(x=>x.P("BattleGuid").Value()==id).Take(2).ToArray() is not [var site])return false;
            var actual=Identified(raw,"Battles",id);var controls=actual.P("Controls");
            var own=shown.P("ViewerTurn");var report=shown.P("Report");
            string phase=after?"Confirmation":"Siege";
            // A besieger may have already voted to continue. The new signal is Siege -> Confirmation.
            bool retained=!after && Flag(controls,"WantsSiege",true);
            bool wants=after || retained;
            if(retained && (site.S("SiegeState")!="WaitTurn" || !Flag(own,"CanContinueSiegeNow",false) ||
                !Flag(own,"CanAbandonSiegeNow",true)))return false;
            if(!NativeId(actual,"Id") || !NativeId(shown,"BattleGuid") || !NativeId(site,"BattleGuid") ||
                !NativeId(site,"SiegeGuid") || military.List("ActiveSieges").Count(x=>
                    x.P("SiegeGuid").Value()==site.P("SiegeGuid").Value())!=1 ||
                !OwnCommandState(actual,controls,w.Seat) || actual.S("State")!=phase || actual.S("Role")!="Attacker" ||
                !Flag(controls,"Automatic",false) || !Flag(controls,"WantsSiege",wants) ||
                !Flag(controls,"Confirmation",false) || !Flag(controls,"Deployment",false) ||
                controls.I("EndRoundCount")!=0 || controls.I("Turn")!=0 ||
                actual.P("Round").D()!=-1 || actual.I("MaxRound")<=0 || actual.I("MaxRound")!=shown.I("MaximumRoundCount") ||
                !(shown.P("CurrentRound").ValueKind==JsonValueKind.Null || shown.P("CurrentRound").D()==-1) ||
                shown.S("BattleState")!=phase || shown.S("BattleType")!="Siege" || !Flag(shown,"IsFinished",false) ||
                !Flag(shown,"IsAmbush",false) || shown.I("AttackerEmpireIndex")!=w.Seat ||
                shown.I("DefenderEmpireIndex")<0 || shown.I("DefenderEmpireIndex")==w.Seat ||
                own.I("EmpireIndex")!=w.Seat || own.S("BattleState")!=phase || own.S("ViewerRole")!="Attacker" ||
                own.S("OwnGroupRole")!="Attacker" || !own.B("OwnContenderVerified") || !own.B("PlayerControlEnabled") ||
                !Flag(own,"ForceAIControl",false) || !Flag(own,"AutoDeploy",false) ||
                !Flag(own,"OwnConfirmationReady",false) || !Flag(own,"DeploymentReady",false) ||
                !Flag(own,"WantsToContinueSiege",wants) || !Flag(own,"CanConfirmNow",after) ||
                own.I("CurrentTurn")!=controls.I("Turn") || !report.B("Available") ||
                report.S("SimulationBattleState")!=phase || report.I("OwnEndRoundCount")!=0 ||
                !PositiveId(site.P("SiegeGuid").Value()) || site.S("ViewerRole")!="Besieger" ||
                !site.B("IsVisibleToViewer") || !Flag(site,"SiegeDataStale",false) ||
                site.I("BesiegerEmpireIndex")!=w.Seat || site.I("DefenderEmpireIndex")!=shown.I("DefenderEmpireIndex") ||
                !Flag(site,"CanLaunchAssault",!after) || !Flag(site,"CanLaunchSortie",false) ||
                !Flag(site,"WaitingForBesiegerFirstAction",!wants))return false;
            battle=shown;siege=site;return true;
        }
        if(!OneSide(a,w.Before,false,out var first,out var siege) || !OneSide(b,w.After,true,out var last,out var next) ||
            first.I("DefenderEmpireIndex")!=last.I("DefenderEmpireIndex") ||
            first.I("MaximumRoundCount")!=last.I("MaximumRoundCount") ||
            siege.P("SiegeGuid").Value()!=next.P("SiegeGuid").Value())return Unread("NoIndependentAssaultTransition");
        if(first.P("ViewerTurn").B("WantsToContinueSiege")){
            // Require positive, already disclosed target identity for this additional case only.
            // Do not look up an undisclosed city or rely on a later confirmation order.
            int tile=siege.I("TileIndex");
            string decision=$"Battle {id} verified assault. Phase=Confirmation. You are the tactical attacker.";
            string body=ActionBody(w.Body,w.Before,w.After,w.Seat);
            if(next.S("SiegeState")!="Assault" || !NativeId(siege,"SettlementGuid") || !NativeId(next,"SettlementGuid") ||
                siege.P("SettlementGuid").Value()!=next.P("SettlementGuid").Value() ||
                tile<0 || tile>=(long)a.Width*a.Height || next.I("TileIndex")!=tile ||
                meta.I("SeatObservationSequence")<=0 || final.I("SeatObservationSequence")<=meta.I("SeatObservationSequence") ||
                w.Primary.S("VerificationMessage")!=decision || body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
                body.Split('\n',2)[0].TrimEnd('\r')!="SUCCESS: "+decision)
                return Unread("NoIndependentAssaultTransition");
        }
        return Observed(true,"OwnAssaultAwaitingConfirmation");
    }
}
