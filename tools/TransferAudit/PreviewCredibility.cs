using System.Globalization;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A read-only tool has no movement-attack validation receipt. The
    // approach query and direct checks have independent meanings.
    static string RoutedPreviewAudit(J tool,string body)
    {
        if(tool.S("ToolName")!="battle_preview")return "Skip";
        var args=Parse(tool.S("ArgumentsJson"));
        if(!args.P("maxTurns").Known())return "Skip";
        if(!UniqueKeys(args) || args.I("maxTurns")<=0 || tool.P("OrderRows").D()!=0 || !tool.P("Delivery").Known())return "Unbound";
        if(Regex.IsMatch(body,@"GoToOrderValid\s*=\s*(?:true|false)\b",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromSeconds(1)))return "UnvalidatedOrderClaim";
        if(!tool.B("Succeeded")){
            if(tool.S("ErrorCode")!="BattlePreviewUnavailable" || !body.Contains("UnavailableReason=`ApproachUnavailable`"))return "OtherRefusal";
            if(tool.P("Succeeded").ValueKind!=System.Text.Json.JsonValueKind.False)return "ContradictoryRefusal";
            if(WithheldPreview(args,body))return "Withheld";
            // Early builds could withhold the route correctly while suggesting
            // a direct preview after reporting that the army was not adjacent.
            // A specific mismatch is recorded only for the full known shape.
            const string obsolete="For a direct preview from your current position, omit all route fields.";
            const string scoped="A direct preview requires adjacency. Omitting route fields here would still leave the army out of reach.";
            return body.Contains(obsolete,StringComparison.Ordinal) && body.Contains("[DirectEngagementPreview] Status=NotAdjacent",StringComparison.Ordinal) &&
                WithheldPreview(args,body.Replace(obsolete,scoped,StringComparison.Ordinal))
                ?"AdviceRequiresAdjacency":"ContradictoryRefusal";
        }
        var lines=body.Replace("\r","").Split('\n');
        string One(string prefix){
            var set=lines.Where(s=>s.StartsWith(prefix,StringComparison.Ordinal)).Take(2).ToArray();
            return set.Length==1?set[0]:"";
        }
        string head=One("- Origin tile="),direct=One("[DirectEngagementPreview] Status="),route=One("[ApproachRoutePreview] Status="),
            state=One("[BattleCreationEligibility] Visible=");
        var m=Regex.Match(head,@"^- Origin tile=(\d{1,9}) PathResultStatus=Success frame=(\d{1,10})$");
        if(!m.Success || !int.TryParse(m.Groups[2].Value,out int frame) || frame<tool.P("Delivery").I("InputFrame") ||
            tool.P("Delivery").I("InputFrame")<0 || !body.Contains("Direct attack order = UNVERIFIED. No order sent.") ||
            !route.StartsWith("[ApproachRoutePreview] Status=Confirmed maxTurns="+args.I("maxTurns")+" ",StringComparison.Ordinal) ||
            !route.EndsWith(" Pathfinding did not validate a movement attack order.",StringComparison.Ordinal) ||
            !state.Contains($"Visible=true@F{frame} | Previewable=true | DirectOrderValid=unverified@F{frame} | GoToOrderValid=unverified | PublicReason=none") ||
            lines.Count(x=>x.Contains("GoToOrderValid="))!=1)return "Unbound";
        if(direct=="[DirectEngagementPreview] Status=NotChecked at the army's current position. No order sent." &&
            route.Contains($"Matchup=Confirmed at approach tile {m.Groups[1].Value}."))return "Separated";
        if(direct=="[DirectEngagementPreview] Status=Confirmed (read-only; no order sent)." &&
            !route.Contains("Matchup="))return "SameOriginNotCompared";
        return "WrongPreviewOrigin";
    }

    // The unknown marker describes the withheld route. It cannot certify a
    // direct check, a cause, or an action. Match complete renderer records.
    static bool WithheldPreview(J args,string body,bool currentSplit=false)
    {
        const string noVerdict="UnavailableReason=\u0060ApproachUnavailable\u0060. No combat verdict was returned.";
        const string error="ERROR [BattlePreviewUnavailable]: ";
        const string compact=noVerdict+" NO order was dispatched.\n[ApproachRoutePreview] Status=Unavailable\nGoToOrderValid=unknown";
        string original=body;
        body=body.Replace("\r\n","\n");
        // Preserve the compact record. The unframed suffix is only a routing
        // fragment; BoundPreviewOrder still requires the error header.
        if(body==compact)return !currentSplit;
        static bool Id(J arg)=>ulong.TryParse(arg.Value(),NumberStyles.None,CultureInfo.InvariantCulture,out var id) && id>0;
        if(!Id(args.P("armyId")))return false;
        if(body==error+"no approach.\n- "+compact)return !currentSplit;
        var lines=body.Split('\n');
        if(lines.Length is not (7 or 8) ||
           !lines[0].StartsWith(error,StringComparison.Ordinal) ||
           (!currentSplit && lines[1]!="- "+noVerdict) ||
           lines[2]!="- READ-ONLY: NO order was dispatched and no attack semantics were changed." ||
           lines[^2]!="[ApproachRoutePreview] Status=Unavailable — EntireRouteVisible preserved; no fog path revealed.")return false;
        string reason=lines[0][error.Length..];
        if(reason is not ("Cannot confirm this route in the current player view." or "Refresh this army and its destination." or
            "Incomplete player route. No order sent." or "battle preview unavailable." or
            "Player path request Unavailable. No order sent." or "Player path request DispatchUnavailable. No order sent." or
            "Player path request RequestFailed. No order sent."))return false;
        const string retry="- Next steps: The current view establishes neither a route nor a blocker. Check the army position and target visibility.";
        const string legacy="- Next steps: verify the target with \u0060map_hex\u0060/\u0060view_panel(tab=\"military\")\u0060 and retry.";
        if(lines[3] is not (retry or legacy))return false;

        // A separate direct preview can return a result even with no route.
        const string direct="[DirectEngagementPreview] Status=";
        const string adjacent="NotAdjacent — Attacker is not adjacent to the target tile for a direct preview without movement. No order sent.";
        const string finished=" — Direct RequestBattlePreview marked this battle finished. No order sent.";
        const string projection=" — Direct preview projection unavailable; retry shortly. No order sent.";
        if(!lines[^3].StartsWith(direct,StringComparison.Ordinal))return false;
        string result=lines[^3][direct.Length..];
        string order=result switch {
            adjacent=>"unknown",
            "Confirmed DirectEngineValid=True DirectIsFinished=False — Direct RequestBattlePreview succeeded at the current position (read-only; omit route fields to view full matchup). No order sent."=>"unverified",
            "EngineInvalid DirectEngineValid=False DirectIsFinished=False — Direct RequestBattlePreview returned IsValid=false at the current position. No rejection code was supplied. No order sent."=>"unverified",
            "Finished DirectEngineValid=False DirectIsFinished=True"+finished=>"unverified",
            "Finished DirectEngineValid=True DirectIsFinished=True"+finished=>"unknown",
            "Stale"+projection or "Unavailable"+projection or
            "Stale — The selected entities or their visibility changed before direct preview projection." or
            "Stale — The selected entities or their visibility changed during direct preview projection." or
            "Stale — Direct RequestBattlePreview coordinates no longer matched the visible target."=>"unknown",
            _ when Regex.IsMatch(result,@"\AUnavailable — Direct RequestBattlePreview did not complete \((Unavailable|Timeout|Stale|DispatchUnavailable|RequestFailed|AiSnapshotBusy)\)\. No order sent\.\z",
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))=>"unknown",
            _=>""
        };
        if(order=="" || lines[^1]!="[BattleCreationEligibility] Visible=unknown@F? | Previewable=unknown | DirectOrderValid="+order+
            "@F? | GoToOrderValid=unknown | PublicReason=ApproachUnavailable")return false;
        // R283 reports a direct result independently of the withheld approach.
        // Recognize only the host's exact bodies, after the signed read and selector checks.
        if(currentSplit){
            const string answered="UnavailableReason=\u0060ApproachUnavailable\u0060. No combat verdict for the requested approach. See the separate direct check.";
            string status=result.Split(' ')[0]; // Full direct line and eligibility already matched above.
            bool directRead=status is "Confirmed" or "EngineInvalid" or "Finished";
            bool city=args.P("targetCityId").Known();
            if(reason!="Cannot confirm this route in the current player view." ||
               lines[1]!="- "+(directRead?answered:noVerdict) || lines[3]!=retry ||
               lines.Length!=(city?7:8) || status=="NotAdjacent")return false;
            if(original!=body && original!=string.Join("\r\n",lines.Take(4))+(city?"":"\n"+lines[4])+
               "\r\n"+lines[^3]+"\r\n"+lines[^2]+"\n"+lines[^1])return false;
            if(city)return directRead;
            if(status!="Confirmed")
                return lines[4]=="The requested approach has no visible result. Neither a path nor a blocker is established. "+
                    (directRead?"Wait for a change before repeating this direct preview.":
                                "Refresh the player view before another direct preview.");
        }
        if(lines.Length==7)return true;
        // Additional selector advice requires the corresponding single selector.
        if(args.P("targetX").Known() || args.P("targetY").Known() || args.P("targetTileIndex").Known() ||
           args.P("targetDistrictId").Known() || args.P("targetId").Known())return false;
        if(args.P("targetCityId").Known())
            return Id(args.P("targetCityId")) && !args.P("targetArmyId").Known() &&
                lines[3]==retry && result==adjacent &&
                lines[4]=="The city selector targets the city center. A direct preview requires adjacency to that center. "+
                    "Changing route options cannot change the army's current position. "+
                    "Wait for a change in position or visibility before repeating this preview.";
        return Id(args.P("targetArmyId")) &&
            lines[4]=="The requested approach has no visible result. Neither a path nor a blocker is established. "+
                "An AttackArmy menu check does not validate a route. For an occupied destination, review the tool card option for allowing a foreign army at the endpoint. "+
                (result==adjacent ? "A direct preview requires adjacency. Omitting route fields here would still leave the army out of reach. " :
                    "For a direct preview from your current position, omit all route fields. ")+
                "Keep the target visible and refresh the army position before another attempt.";
    }

    static string BoundPreviewOrder(J tool,string original)=>BoundPreviewPosition(tool,original,out _);

    static string BoundPreviewPosition(J tool,string original,out PreviewOriginPoint? origin)
    {
        origin=null;
        var d=tool.P("Delivery");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),f=d.I("InputFrame");
        if(!UniqueKeys(tool) || tool.S("ToolName")!="battle_preview" || !IsReadyFlag(tool,"Succeeded") ||
           tool.I("OrderRows")!=0 || tool.I("Round")<1 || t<1 || e<0 || f<0 || d.I("ReturnedFrame")!=f ||
           d.I("InputObservation")<1 || d.I("InputObservation")!=d.I("ReturnedObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} captured || Stamp(d,"ReturnedCapturedAtUtc")!=captured ||
           VerifiedBody(d,original)!=original || string.IsNullOrWhiteSpace(tool.S("ArgumentsJson")))return "Unbound";
        string split=PanelAnswer(tool,original,out var core);
        if(split is not ("AsRecorded" or "Separated"))return "Unbound";
        string adviceCore=core;
        string headingLf=FormattableString.Invariant($"[Player view T{t} E{e} F{f}]\n");
        string headingCrlf=FormattableString.Invariant($"[Player view T{t} E{e} F{f}]\r\n");
        if(adviceCore.StartsWith(headingLf,StringComparison.Ordinal))adviceCore=adviceCore[headingLf.Length..];
        else if(adviceCore.StartsWith(headingCrlf,StringComparison.Ordinal))adviceCore=adviceCore[headingCrlf.Length..];
        string body=adviceCore.Replace("\r\n","\n");
        if(body.Contains('\r') || body.Contains("[Player view",StringComparison.OrdinalIgnoreCase) ||
           body.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) ||
           body.Contains("[Superseded",StringComparison.OrdinalIgnoreCase) ||
           body.Contains("This exact read has failed",StringComparison.OrdinalIgnoreCase) ||
           body.Contains("[Rechecked.",StringComparison.OrdinalIgnoreCase))return "Unbound";
        if(!SplitOrigin(tool,ref body,out var position))return "Unbound";
        if(position==null && split is ("AsRecorded" or "Separated") && ArmyAdviceKey(tool,adviceCore,split=="Separated") is {} advice)return advice;
        string result=RoutedPreviewAudit(tool,body);
        if(position!=null && result!="Withheld")return "Unbound";
        if(result=="Separated"){
            var arg=Parse(tool.S("ArgumentsJson"));
            string own=arg.P("armyId").Value();
            if(!PositiveId(own) || !body.StartsWith("## Battle Preview (READ-ONLY, no order dispatched): Army \x60"+own+"\x60 @(",StringComparison.Ordinal) ||
               body.IndexOf("## Battle Preview",1,StringComparison.Ordinal)>=0)return "Unbound";
        }
        if(result=="Withheld" && (!body.StartsWith("ERROR [BattlePreviewUnavailable]",StringComparison.Ordinal) ||
            body.Split("[ApproachRoutePreview]").Length!=2 || body.Split("GoToOrderValid=").Length!=2 ||
            body.Contains("SUCCESS:",StringComparison.OrdinalIgnoreCase)))return "Unbound";
        origin=position;
        return result;
    }

    void CheckPreviewLabels(J tool,string text,string? state,int adviceReceiver=0)
    {
        if(tool.S("ToolName")!="battle_preview")return;
        CheckPreviewInputScope(tool,text,state);
        if(!Parse(tool.S("ArgumentsJson")).P("maxTurns").Known())return;
        PreviewOriginPoint? origin=null;
        var actual=state==null?BoundPreviewPosition(tool,text,out origin):"Unbound";
        if(actual is ArmyWarningOnly or SplitAdviceOnly){
            armyAdvicePending.Add((tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),tool.P("Delivery").I("InputFrame"),
                tool.I("ProviderCallSequence"),adviceReceiver,actual));
            return;
        }
        if(actual=="Withheld" && origin!=null)VerifyOriginPosition(tool,origin);
        bool approved=actual is "Separated" or "Withheld";
        CheckValue("PreviewOrderBoundary",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),tool.P("Delivery").I("InputFrame"),
            actual,"bounded",approved?"bounded":actual, state??(actual is "OtherRefusal" or "SameOriginNotCompared" or "Unbound" ?actual:null));
    }
}