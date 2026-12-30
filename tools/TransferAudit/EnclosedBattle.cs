using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record DeliveredBattle(int Turn,int Seat,int Round,int Frame,string Battle,string State,string Role,string Digest);
    sealed record ReturnedNotice(int Turn,int Seat,int Round,int Frame,string Battle,string Army,string Target,int Peer,string Receipt,string Digest);
    readonly HashSet<DeliveredBattle> currentBattlePages=[];
    readonly HashSet<ReturnedNotice> returnedNotices=[];
    static DeliveredBattle? AttackerPage(J direct,string[] pages,int turn,int seat,int round,int frame,string digest){
        if(digest.Length!=64 || seat<0 || turn<=0 || round<=0 || frame<0 || direct.S("Role")!="Attacker" ||
            !PositiveId(direct.P("Id").Value()) || direct.S("State")!="Confirmation")return null;
        string id=direct.P("Id").Value();
        if(pages.Where(x=>x.StartsWith("## Battle ",StringComparison.Ordinal) && x.Contains(" | State=",StringComparison.Ordinal))
                .Take(2).ToArray() is not [var header] ||
            Match(header,@"^## Battle (\d+)\b")!=id || Match(header,@" \| State=(\w+)")!="Confirmation" ||
            pages.Where(x=>x.StartsWith("Current tactical OwnRole=",StringComparison.Ordinal)).Take(2).ToArray()
                is not ["Current tactical OwnRole=Attacker"])return null;
        return new(turn,seat,round,frame,id,"Confirmation","Attacker",digest);
    }

    // Keep two separately observed receipts around an intervening, directly
    // checked panel. Never invent a receipt for the panel frame itself.
    static bool Enclosed(PendingFight q,OwnFight[] hits,DeliveredBattle page){
        if(page.Seat!=q.Seat || page.Turn!=q.Turn || page.Round<=q.Round || page.Frame<=q.Frame ||
            page.State!="Confirmation" || page.Role!="Attacker" || page.Digest.Length!=64 ||
            !PositiveId(q.Target) || !PositiveId(page.Battle) || hits.Length<2 ||
            !hits.All(x=>LaterFight(q,x) && x.Battle==page.Battle) || hits.Any(x=>x.Frame==page.Frame))return false;
        var left=hits.Where(x=>x.Frame<page.Frame).MaxBy(x=>x.Frame);
        var right=hits.Where(x=>x.Frame>page.Frame).MinBy(x=>x.Frame);
        return left!=null && right!=null && hits.Where(z=>z.Frame>=left.Frame && z.Frame<=right.Frame)
            .All(z=>z.Turn==page.Turn && z.Target==q.Target && z.State==page.State);
    }

    // This is an after-order notice carried by a different tool. Use its
    // returned observation, never that tool's input frame or its target.
    static ReturnedNotice? AttachedAlert(ActionWitness w,J tool,J sim){
        var proof=tool.P("Delivery");var m=w.After.P("Meta");
        if(w.Delivery!=null || w.Kind!="enqueue_construction" || w.Order!="OrderEnqueueConstructible" ||
            !SuccessfulOrder(w.Primary) || tool.S("ToolName")!="city_queue" || tool.I("EmpireIndex")!=w.Seat ||
            tool.I("Turn")!=w.T || tool.I("Round")!=w.Round || !tool.B("Succeeded") || w.Round<=0 ||
            w.T<=0 || w.Seat<0 || w.Frame<0 || m.I("SandboxFrame")!=w.Frame || m.I("Turn")!=w.T ||
            m.I("EmpireIndex")!=w.Seat || m.P("WorldSeed").Known() || string.IsNullOrWhiteSpace(m.S("GameId")) ||
            string.IsNullOrWhiteSpace(m.S("LoadId")) || !HasRows(w.After,"UnavailableSections") ||
            w.After.List("UnavailableSections").Any() || proof.I("ReturnedFrame")!=w.Frame ||
            proof.I("ReturnedObservation")<=0 || m.I("SeatObservationSequence")!=proof.I("ReturnedObservation") ||
            Stamp(proof,"ReturnedCapturedAtUtc") is not {} captured || captured==default || Stamp(m,"CapturedAtUtc")!=captured ||
            sim.I("Seat")!=w.Seat || !PublishedAt(sim.I("Frame"),w.Frame) ||
            VerifiedBody(proof,w.Body) is not {} message)return null;
        var lines=message.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        const string headline="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** ";
        const string info="  - Telemetry: ";
        if(lines.Where(x=>x.StartsWith(headline,StringComparison.Ordinal)).Take(2).ToArray() is not [var header] ||
            lines.Where(x=>x.StartsWith(info,StringComparison.Ordinal)).Take(2).ToArray() is not [var data])return null;
        string id=Match(header,"^"+Regex.Escape(headline)+"`battleId=\\\"([1-9]\\d*)\\\"` @ ");
        var battles=w.After.P("Military").List("ActiveBattles").ToArray();
        if(!PositiveId(id) || battles.Where(x=>x.P("BattleGuid").Value()==id).ToArray() is not [var b] ||
            b.P("IsFinished").ValueKind!=JsonValueKind.False || b.S("BattleState")!="Confirmation" ||
            b.At("ViewerTurn.ViewerRole").Value()!="Attacker")return null;
        string receipt=b.S("OwnEngagementReceipt"),actor=b.P("AttackerMainArmyGuid").Value(),target=b.P("DefenderMainArmyGuid").Value();
        if(!Guid.TryParseExact(receipt,"N",out var trace) || trace==Guid.Empty || battles.Count(x=>x.S("OwnEngagementReceipt")==receipt)!=1 ||
            !PositiveId(actor) || !PositiveId(target) || actor==target || !CurrentOwnContender(b,w.Seat,actor) ||
            sim.List("Battles").Where(z=>z.P("Id").Value()==id).Take(2).ToArray() is not [var direct] ||
            direct.S("Role")!="Attacker" || direct.S("State")!="Confirmation" ||
            sim.List("Armies").Where(z=>z.P("Id").Value()==actor).Take(2).ToArray() is not [var own] ||
            own.I("Column")<0 || own.I("Row")<0 || own.I("Column")!=b.I("BattleColumn") || own.I("Row")!=b.I("BattleRow"))return null;
        int peer=b.I("DefenderEmpireIndex");
        string place=$"`battleId=\"{id}\"` @ ({own.I("Column")},{own.I("Row")})";
        string sides=$"`Confirmation`, Attacker=E{w.Seat} (You) vs Defender=";
        bool Prefix(string line,string marker){
            string value=marker+sides;
            if(!line.StartsWith(value,StringComparison.Ordinal))return false;
            var rest=line[value.Length..];
            return rest.StartsWith("E"+peer+" ",StringComparison.Ordinal) ||
                Regex.IsMatch(rest,@"^Independent People `[^`\r\n]{1,150}` \(Minor #"+peer+@", Peaceful=(True|False)\)");
        }
        if(!Prefix(header,headline+place+" (State=") || !Prefix(data,info+place+" | State=") ||
            data.Split("EngagedArmies=[Atk: Army ",StringSplitOptions.None).Length!=2 ||
            data.Split(" vs Def: Army ",StringSplitOptions.None).Length!=2 ||
            !data.Contains("EngagedArmies=[Atk: Army "+actor+"(",StringComparison.Ordinal) ||
            !data.Contains(" vs Def: Army "+target+"(",StringComparison.Ordinal))return null;
        return new(w.T,w.Seat,w.Round,w.Frame,id,actor,target,peer,receipt,proof.S("BodySha256"));
    }
    static bool BoundNotice(PendingFight q,OwnFight[] hits,ReturnedNotice notice)=>
        notice.Receipt==q.Receipt && notice.Army==q.Army && PositiveId(q.Target) && q.Target==notice.Target &&
        q.Peer==notice.Peer && notice.Turn==q.Turn && notice.Seat==q.Seat && notice.Round>=q.Round &&
        notice.Frame>q.Frame && notice.Digest.Length==64 &&
        hits.Any(x=>LaterFight(q,x) && x.Frame==notice.Frame && x.Battle==notice.Battle && x.State=="Confirmation" &&
            x.Target==notice.Target && x.Turn==notice.Turn);
}