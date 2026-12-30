using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    const string MajorNotice="  - Simultaneous-Turn Notice. Battle state may change before your command arrives. "+
        "If you receive \u0060BattleClosed\u0060, check your current military panel and any available report.";
    const string MajorBombard="BombardPreview=OnDemand(view_panel military bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>)";
    static string MajorNumber(float n)=>float.IsFinite(n) && n>=0?n.ToString("0.###",CultureInfo.InvariantCulture):"Unknown";

    // Only the signed action and the exact public battle alert can establish the
    // selected army, phase and choices. Supplementary unit names are localized.
    // Treat them as bounded labels, never as proof of membership or identity.
    static string? MajorFormation(J view,string army,bool own)
    {
        var row=JoinedOne(view.P("Military"),own?"OwnArmies":"VisibleForeignArmies","ArmyGuid",army);
        var units=row.List("Units").ToArray();
        if(units.Length==0 || row.I("UnitsTotalCount")!=units.Length || !UniqueKeys(row))return null;
        static string? Strength(J x){
            if(x.P("CombatStrengthExact").D() is decimal exact && exact>=0)return Number(exact);
            var legacy=x.P("CombatStrength");
            return !x.P("CombatStrengthExact").Known() && legacy.ValueKind==JsonValueKind.Number &&
                legacy.TryGetSingle(out float n) && n>=0 && float.IsFinite(n)?MajorNumber(n):null;
        }
        if(Strength(row) is not {} total)return null;
        var shown=new List<string>();
        foreach(var u in units.Take(4)){
            var health=u.P("HealthRatio");
            if(health.ValueKind!=JsonValueKind.Number || !health.TryGetSingle(out float hp) ||
               hp is <0 or >1 || !float.IsFinite(hp) || Strength(u) is not {} str)return null;
            shown.Add(@"[A-Za-z][A-Za-z0-9 '_-]{0,70}"+Regex.Escape($"(Str={str},HP={MajorNumber(hp*100f)}%)"));
        }
        string end=units.Length>4?$", +{units.Length-4})":")";
        return Regex.Escape($"Army {army}(Str={total}, {units.Length}u: ")+string.Join(", ",shown)+Regex.Escape(end);
    }

    static string? MajorReport(J b,int seat,int participants)
    {
        var report=b.P("Report");
        var units=report.List("Units").ToArray();
        int limit=report.I("MaximumRoundPerTurn");
        if(limit<0 || units.Length!=participants || units.Length==0 ||
           units.Any(x=>!x.B("IsVisibleToViewer") || x.I("EmpireIndex")!=seat || !FieldFalse(x,"IsDead")) ||
           !report.B("SupportRosterAvailable") || !report.B("SupportRosterComplete") ||
           !HasRows(report,"ExternalSupports") || report.B("WaitingForThirdPartyReinforcement") ||
           report.B("IsAmbush") || b.P("BombardPreview").Known() || !HasRows(b,"Reinforcements"))return null;
        var supports=report.List("ExternalSupports").Count(x=>x.B("IsVisibleToViewer") && x.I("EmpireIndex")==seat);
        var kills=units.Select(x=>x.P("UnitsKilled")).ToArray();
        string count=kills.All(x=>x.D() is >=0 and <=int.MaxValue)?
            MajorNumber(kills.Sum(x=>x.GetSingle())):"Unknown";
        string header=$"Report=(MaxRoundPerTurn={limit},VisibleUnits={units.Length}/Kills={count},OwnSupports={supports})";
        var rein=b.List("Reinforcements").Where(x=>x.I("EmpireIndex")==seat && x.B("IsVisibleToViewer")).ToArray();
        if(rein.Length<1)return null;
        int able=rein.Count(x=>x.B("CanJoin"));
        int missing=rein.Count(x=>x.B("OwnCandidate") && !x.B("CanJoin") &&
            (!x.P("CanJoinHere").Known() || x.I("DestinationTileIndex")>=0 && !x.P("CanJoinAtDestination").Known()));
        int third=rein.Count(x=>x.B("IsThirdParty"));
        string suffix=header+$", Reinforcements=(OwnVisible={rein.Length},CanJoin={able}"+
            (missing>0?$",OwnJoinUnknown={missing}":"")+(third>0?$",ThirdPartyRole={third}":"")+
            (missing>0 && third>0?"; subsets overlap OwnVisible":"")+"), "+MajorBombard;
        return suffix.Length<=340?suffix:null;
    }

    // The full body has already been checked. Only a single exact, independently mirrored
    // counter is eligible here. It describes the player, not the result of the attack.
    static string[] MajorFieldLines(ActionWitness w,J tool)
    {
        var lines=w.Body.Split('\n');
        if(lines.Length==5)return lines;
        const string prefix="- **Updated this turn** Fame=";
        if(lines.Length!=7 || lines[1]!="" || !lines[0].StartsWith(prefix,StringComparison.Ordinal) ||
           !UniqueKeys(tool) || tool.S("StateDiffSummary")!=lines[0] || tool.S("ToolName")!="attack" ||
           tool.I("EmpireIndex")!=w.Seat || tool.I("Turn")!=w.T || tool.I("Round")!=w.Round ||
           w.Phase!=1 || !DraftCancellationClock(tool,w.Before,w.After))return [];
        foreach(var v in new[]{w.Before,w.After}){
            var m=v.P("Meta");var exact=m.P("OwnFameExact");
            if(!UniqueKeys(m) || m.S("BridgeVersion")!="0.6.20" || m.I("Turn")!=w.T ||
               m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") || m.I("OwnFame")<0 ||
               exact.D() is not decimal score || score!=m.I("OwnFame") || prefix+Number(score)!=lines[0] ||
               !Regex.IsMatch(exact.GetRawText(),@"\A(?:0|[1-9][0-9]{0,9})(?:\.0{1,28})?\z",
                   RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150)))return [];
        }
        return lines[2..];
    }

    static bool MajorFieldReceipt(ActionWitness w,J tool,FieldStart d,J b)
    {
        var proof=tool.P("Delivery");string text=w.Body;
        if(w.Delivery!=null || !UniqueKeys(proof) || VerifiedBody(proof,text)!=text || proof.P("OrderText").Known() ||
           proof.P("MovementAlert").Known() || text.Length>4000 || text.IndexOfAny(['\r','\0','\u2028','\u2029'])>=0 ||
           text.Contains(w.Primary.S("EngagementReceipt"),StringComparison.OrdinalIgnoreCase) ||
           MajorFieldLines(w,tool) is not [var head,var alert,var hard,var detail,MajorNotice] ||
           w.After.P("Meta").List("MandatoryTurnBlockers").ToArray() is not [var blocker] ||
           blocker.S("Category")!="ActiveBattle" || blocker.P("ReferenceId").Value()!=d.Battle ||
           w.After.P("Diplomacy").List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==d.Peer).Take(2).ToArray()
               is not [var peer] || !UniqueKeys(peer) || !peer.B("IsFullyKnown") || !peer.B("OtherIsAlive") ||
           !Regex.IsMatch(peer.S("OtherEmpireName"),@"\A[A-Za-z][A-Za-z0-9 _'-]{0,70}\z"))return false;
        string id=$"battleId=\"{d.Battle}\"";
        string at=$"\u0060{id}\u0060 @ ({d.Origin%d.Width},{d.Origin/d.Width})";
        string roles=$"State=\u0060Confirmation\u0060, Attacker=E{w.Seat} (You) vs Defender=E{d.Peer} ({peer.S("OtherEmpireName")})";
        string menu=$"Options via \u0060battle_command({id}, action=<confirm|retreat>)\u0060.";
        string opening=$"Engagement verified for army {d.Actor} in battleId={d.Battle} (Confirmation). "+menu;
        if(head!="SUCCESS: "+opening || alert!=$"- **[NEW ACTIVE BATTLE ALERT]** {at} ({roles}). {menu}" ||
           w.Primary.S("VerificationMessage")!=opening+"\n"+alert ||
           hard!=$"{Notice}{at} ({roles}) => Call \u0060battle_command({id}, action=\"confirm\" | \"retreat\")\u0060" ||
           MajorFormation(w.After,d.Actor,true) is not {} attack || MajorFormation(w.After,d.Selected,false) is not {} defend ||
           MajorReport(b,w.Seat,d.Participants.Length) is not {} report)return false;
        string instant=b.B("CanHumanInstantResolve")?"\u0060True\u0060 (engine flag; disabled by manual-battles policy)":"\u0060False\u0060";
        string start=$"{Detail}{at} | {roles}, Round=\u0060unknown/{d.Limit}\u0060, CanHumanInstantResolve={instant}, "+
            "YourConfirmReady=\u0060False\u0060, EngagedArmies=[Atk: ";
        return Regex.IsMatch(detail,@"\A"+Regex.Escape(start)+attack+" vs Def: "+defend+
            Regex.Escape("], "+report)+@"\z",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    }
}
