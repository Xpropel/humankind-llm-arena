using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Verify only the renderer boundary. Never emit a mailbox finding or read the
    // subject/body of a telegram. Public route facts still require MovePairReceipt.
    private static bool MoveInboxStep(J earlier,J later,J stable,int seat,int turn,out string notice)
    {
        notice="";
        var a=earlier.P("Meta");var b=later.P("Meta");var c=stable.P("Meta");
        bool head=stable.Known();
        if(!HasRows(later,"IncomingTelegrams") ||
           later.List("IncomingTelegrams").LastOrDefault() is not {ValueKind:JsonValueKind.Object} incoming)return false;
        int peer=incoming.I("SenderEmpireIndex"),count=b.I("NumberOfMajorEmpires");
        if(seat<0 || seat>=count || turn<=0 || peer<0 || peer>=count || peer==seat ||
           b.S("GameId")=="" || b.S("LoadId")=="" || !PositiveId(b.P("EmpireGuid").Value()) ||
           a.I("SandboxFrame")<0 || !(a.I("SandboxFrame")<b.I("SandboxFrame")) ||
           a.I("SeatObservationSequence")<1 || !(a.I("SeatObservationSequence")<b.I("SeatObservationSequence")) ||
           Stamp(a,"CapturedAtUtc") is not {} from || Stamp(b,"CapturedAtUtc") is not {} to || from>=to ||
           head && (c.I("SandboxFrame")<=b.I("SandboxFrame") || c.I("SeatObservationSequence")<=b.I("SeatObservationSequence") ||
             !(Stamp(c,"CapturedAtUtc")>to)) ||
           incoming.I("Turn")!=turn || incoming.I("RecipientEmpireIndex")!=seat ||
           incoming.P("IsPublicBroadcast").ValueKind!=JsonValueKind.False ||
           Stamp(incoming,"CreatedAtUtc") is not {} created || created<=from || created>to)return false;
        var prior=earlier.List("IncomingTelegrams").ToArray();
        var now=later.List("IncomingTelegrams").ToArray();
        if(now.Length!=prior.Length+1)return false;
        foreach(var v in head?new[]{earlier,later,stable}:new[]{earlier,later}){
            var m=v.P("Meta");
            if(m.I("EmpireIndex")!=seat || m.I("Turn")!=turn || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
               m.S("GameId")!=b.S("GameId") || m.S("LoadId")!=b.S("LoadId") || m.S("BridgeVersion")!=b.S("BridgeVersion") ||
               m.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() || m.I("NumberOfMajorEmpires")!=count ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(v,"IncomingTelegrams") ||
               m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)!=1 ||
               v.P("Diplomacy").List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==peer).ToArray() is not [var contact] ||
               !contact.B("IsFullyKnown") || !contact.B("OtherIsAlive"))return false;
            ulong last=0;
            foreach(var item in v.List("IncomingTelegrams")){
                if(item.ValueKind!=JsonValueKind.Object ||
                   item.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=item.EnumerateObject().Count() ||
                   item.I("MailboxEmpireIndex")!=seat || item.S("MailboxLoadId")!=b.S("LoadId") ||
                   item.P("TelegramId").ValueKind!=JsonValueKind.Number || !item.P("TelegramId").TryGetUInt64(out ulong id) ||
                   id<=last || item.I("Turn")<0 || item.I("Turn")>turn)return false;
                last=id;
            }
        }
        static bool Metadata(J[] x,J[] y)=>x.Length==y.Length && x.Zip(y).All(t=>
            new[]{"TelegramId","MailboxEmpireIndex","MailboxLoadId","SenderEmpireIndex","RecipientEmpireIndex",
                "IsPublicBroadcast","Turn","CreatedAtUtc"}.All(k=>t.First.P(k).Known() && SameData(t.First.P(k),t.Second.P(k))));
        if(!Metadata(prior,now[..^1]) || head && !Metadata(now,stable.List("IncomingTelegrams").ToArray()))return false;
        notice=PlayerInboxLine(peer);
        return true;
    }

    // A measured march with a sea forecast has two independent middle lines.
    // Neither the inbox label nor a forecast alone proves the selected route.
    private static bool MeasuredInboxRoute(ActionWitness w,J tool,MovePairFact pair,string[] lines,TransitEcho? received)
    {
        var proof=tool.P("Delivery");var march=proof.P("March");var sea=proof.P("SeaForecast");
        return received is {Immediate:true,Tools:>0} && received.Issued==tool.I("ProviderCallSequence") &&
            received.Received>received.Issued && received.Round==w.Round+1 &&
            received.ActionSha==Digest(tool.S("ToolCallId")) && received.ReceiptSha==Digest(tool.S("ReceiptId")) &&
            lines.Length==4 && lines[1].StartsWith($"Observed army {pair.Id} positions in T{w.T} ",StringComparison.Ordinal) &&
            lines[2].StartsWith(SeaHeader,StringComparison.Ordinal) && pair.Text.EndsWith(TransitMapNote,StringComparison.Ordinal) &&
            march.ValueKind==JsonValueKind.Object && !march.P("MarkerPendingAt").Known() &&
            sea.ValueKind==JsonValueKind.Object && MarchBody(w,tool,march) &&
            w.Args.P("forcedPenultimateTile").D()==sea.At("Preview.Via").D() &&
            (!sea.P("Preview").B("Direct") || w.Args.B("acceptDirectTransition")) &&
            ForecastCells(w.After,march,sea,w.Body);
    }

    private static string? StrictMoveNotice(ActionWitness w,J tool,MovePairFact pair,J previous=default,TransitEcho? received=null)
    {
        var proof=tool.P("Delivery");
        if(!pair.Active || w.Delivery!=null || tool.S("TargetKey")!=pair.Id || !UniqueKeys(tool) ||
           tool.S("ErrorCode")!="" || tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=w.Phase ||
           tool.S("ToolName")!="move_army" || w.Kind!="move_army" || w.Order!="OrderGoTo" ||
           tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat ||
           tool.I("Round")!=w.Round || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
           !tool.B("Succeeded") || proof.I("MovePairVersion")!=1 ||
           VerifiedBody(proof,w.Body)!=w.Body || w.Body.Contains('\r') || w.Body.Split(PlayerInboxBanner).Length!=2 ||
           w.Body.Split("SUCCESS:").Length!=2 || string.IsNullOrWhiteSpace(w.Primary.S("VerificationMessage")))return null;
        string text="SUCCESS: "+w.Primary.S("VerificationMessage");
        var lines=text.Split('\n');
        if(proof.P("March").Known()){
            if(!previous.Known() || !MeasuredInboxRoute(w,tool,pair,lines,received))return null;
        }else if(lines.Length!=2)return null;
        if(lines[^1]!=pair.Text || !lines[0].StartsWith($"SUCCESS: Army `{pair.Id}` ",StringComparison.Ordinal))return null;
        if(previous.Known()){
            var tag=proof.P("OrderText");
            if(!tag.P("Leading").Known() || tag.P("Trailing").Known() || !proof.P("MovementAlert").Known() ||
               BoundOrderBody(w,tool)!=text || !MoveInboxStep(previous,w.Before,w.After,w.Seat,w.T,out string header) ||
               w.Body!=header+"\n\n"+text)return null;
        }else{
            if(proof.P("OrderText").ValueKind!=JsonValueKind.Undefined || proof.P("MovementAlert").ValueKind!=JsonValueKind.Undefined ||
               !MoveInboxStep(w.Before,w.After,default,w.Seat,w.T,out string footer) || w.Body!=text+"\n"+footer)return null;
        }
        return text;
    }

    private bool FramedRouteWithInbox(ActionWitness w,J tool,J pre)
    {
        if(!w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal) || w.Delivery!=null ||
           pre.I("Seq")<1 || pre.S("Stage")!="pre_action" || pre.S("ActionId")!=w.Primary.S("ActionId") ||
           pre.S("ActionType")!="move_army" || pre.S("ToolName")!="move_army" ||
           pre.I("Turn")!=w.T || pre.I("Seat")!=w.Seat || pre.I("SandboxFrame")!=w.Before.At("Meta.SandboxFrame").D() ||
           ReadMovePair(w) is not {Active:true} pair || !MovePairReceipt(w,tool,pair))return false;
        var prior=views.Where(x=>x.I("Seat")==w.Seat && x.I("Turn")==w.T && x.I("Seq")<pre.I("Seq"))
            .OrderByDescending(x=>x.I("Seq")).FirstOrDefault();
        if(!prior.Known() || prior.I("Seq")<1 || prior.I("SandboxFrame")<0 || prior.I("SandboxFrame")>=pre.I("SandboxFrame") ||
           views.Count(x=>x.I("Seq")==prior.I("Seq"))!=1 || views.Count(x=>x.I("Seq")==pre.I("Seq"))!=1)return false;
        var previous=DecodeVerifiedView(prior.S("RelativePath"),w.T,w.Seat,prior.I("SandboxFrame"),prior.S("Sha256"),false);
        if(StrictMoveNotice(w,tool,pair,previous,transitEchoes.GetValueOrDefault(tool)) is not {} reply)return false;
        J Actor(J v)=>v.P("Military").List("OwnArmies").Single(x=>x.P("ArmyGuid").Value()==pair.Id);
        var m=w.Before.P("Meta");
        return DeferredMessage(reply,Actor(w.Before),Actor(w.After),m.I("WorldWidth"),m.I("WorldHeight"),w.Seat,
            int.Parse(w.Parameters.S("tileIndex")));
    }
}
