using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The camp price is not a city price. Neither movement fractions nor
    // visible deposits are proof of a native terrain or placement failure.
    private static string? ValidateSiteSelection(GameActionCommandDto cmd,EmpireCompleteHumanView v)
    {
        var p=cmd.Parameters;
        if (!ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            FieldIdentity.Army(v,id) is not {} a || a.TileIndex<0 || v.Meta.WorldWidth<=0 ||
            a.Column!=a.TileIndex%v.Meta.WorldWidth || a.Row!=a.TileIndex/v.Meta.WorldWidth)
            return "ERROR [InvalidArmy] Select one current owned army with a known position.";
        bool remembered=p.ContainsKey(SettlementCursorBinding.Evidence);
        bool current=ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20);
        if (!int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            (remembered ? !current || cmd.ActionType!="goto_and_settle" || !SettlementCursorBinding.Bound(v,p) :
                !SettlementSiteScope.Visible(v,tile)))
            return current ? "ERROR [SettlementSiteUnavailable] Direct needs the army's current visible tile. Move needs a known "+
                "site and the same army. Refresh before selecting it. No order sent." :
                "ERROR [SettlementSiteUnavailable] Choose a currently visible site. No order sent.";
        if (!bool.TryParse(p.GetValueOrDefault("convertIntoCity"),out _))
            return "ERROR [SettlementChoice] Set convertIntoCity explicitly.";
        if (cmd.ActionType=="found_outpost")
        {
            if (a.TileIndex!=tile)return DirectPosition(a);
            if (PlayerRouteInput.Keys.Any(p.ContainsKey))
                return "ERROR [UnexpectedRouteOptions] Direct settlement has no path options.";
        }
        else if (!int.TryParse(p.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int limit) ||
            limit<=0)return "ERROR [SettlementRoute] Movement requires a positive maxTurns.";
        return null;
    }

    internal static string DirectPosition(ArmyCompleteState army)=>
        $"ERROR [DirectSettlementPosition] Army {army.ArmyGuid} is at ({army.Column},{army.Row}). Direct acts only there. "+
        "For another known site explicitly select mode=move and maxTurns. No order sent.";

    private static string SiteSelectionNote(GameActionCommandDto cmd,EmpireCompleteHumanView v)
    {
        // Display the submitted player selection only. The native response
        // and the contents of the destination do not affect this note.
        var p=cmd.Parameters;
        if(cmd.ActionType!="goto_and_settle" || !SettlementCursorBinding.Bound(v,p) ||
            SettlementCursorBinding.Read(p,v.Meta.EmpireIndex,v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn) is not {} actor ||
            actor.FromFrame!=v.Meta.SandboxFrame || actor.FromFrame<0 || v.Meta.WorldWidth<=0 ||
            !int.TryParse(p["tileIndex"],NumberStyles.None,CultureInfo.InvariantCulture,out var cell) ||
            !int.TryParse(p["maxTurns"],NumberStyles.None,CultureInfo.InvariantCulture,out var horizon) || horizon<1 ||
            FieldIdentity.Army(v,actor.Formation) is not {} source || source.TileIndex!=actor.Tile ||
            source.Column!=actor.Tile%v.Meta.WorldWidth || source.Row!=actor.Tile/v.Meta.WorldWidth)return "";
        return $" Input F{actor.FromFrame}, army {actor.Formation} at ({source.Column},{source.Row}), "+
            $"selected site ({cell%v.Meta.WorldWidth},{cell/v.Meta.WorldWidth}), maxTurns={horizon}. "+
            "No alternative order was issued. A separate move alone cannot establish an outpost.";
    }

    private const string FogRejection="The move-and-found order was not confirmed. No route or site details are available under fog. "+
        "Check the selected army's current orders before choosing a new action.";

    // Only the two short summaries use this projection. Keep the signed reply
    // and any alerts untouched. All location data comes from the bound input.
    internal static string SiteRejectionBrief(LlmToolCall call,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,int seat,int turn)
    {
        const string code="SettlementCursorUnconfirmed";
        string raw=outcome.Feedback;
        if (call.Name!="found_outpost" || string.IsNullOrWhiteSpace(call.Id) ||
            call.ArgumentsJson is not {Length:>0 and <=8192} ||
            input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireGuid:>0,SeatObservationSequence:>0} m ||
            m.EmpireIndex!=seat || seat<0 || seat>=m.NumberOfMajorEmpires || m.Turn!=turn || turn<1 ||
            m.CapturedAtUtc==default || !IdentifiedObservation(input) || !PlayerViewBoundary.SameFrameScope(input,outcome.UpdatedView) ||
            outcome is not {Succeeded:false,ErrorCode:code,ReadAlert:null,TurnAlert:null,
                AuditedActions:[{Cmd:{ActionType:"goto_and_settle",Parameters:{Count:8} p} cmd,
                    Res:{ActionType:"goto_and_settle",OrderResponse:code,OrderType:"",Succeeded:false,IsTimeout:false,
                        OutcomeKind:OrderOutcomeKind.Failed,PostOrderResponse:null,PostOrderResponseValue:null,
                        FailureCode:null,PathResultStatus:null,ValidationFrame:null,ValidationStatus:null,
                        ValidationReadings:null,EngineFailureFlags:null} reply}]} ||
            reply.Message!=code+". No order sent. Refresh the relevant player panel before deciding." ||
            cmd.ActionId!=call.Id || reply.ActionId!=call.Id || outcome.TargetKey!="found_outpost:"+p.GetValueOrDefault("armyGuid"))
            return raw;
        try
        {
            string note=SiteSelectionNote(cmd,input);
            if (note.Length==0 || raw!=$"ERROR [{code}] "+FogRejection+note ||
                !ulong.TryParse(p["armyGuid"],NumberStyles.None,CultureInfo.InvariantCulture,out var army) ||
                army.ToString(CultureInfo.InvariantCulture)!=p["armyGuid"] ||
                FieldIdentity.Army(input,army) is not {Units:{Count:>0} units} actor || actor.UnitsTotalCount!=units.Count)return raw;
            int tile=int.Parse(p["tileIndex"],CultureInfo.InvariantCulture);
            int x=tile%m.WorldWidth,y=tile/m.WorldWidth;
            using var doc=JsonDocument.Parse(call.ArgumentsJson);
            var args=doc.RootElement;
            bool Text(string key,string expected)=>args.TryGetProperty(key,out var value) &&
                value.ValueKind==JsonValueKind.String && value.GetString()==expected;
            bool Number(string key,string expected)=>args.TryGetProperty(key,out var value) &&
                value.ValueKind==JsonValueKind.Number && value.GetRawText()==expected;
            if (args.ValueKind!=JsonValueKind.Object || args.EnumerateObject().Count()!=6 ||
                !Text("mode","move") || !Text("armyId",p["armyGuid"]) || !Number("maxTurns",p["maxTurns"]) ||
                !Number("x",x.ToString(CultureInfo.InvariantCulture)) || !Number("y",y.ToString(CultureInfo.InvariantCulture)) ||
                !args.TryGetProperty("convertIntoCity",out var city) || city.ValueKind is not (JsonValueKind.False or JsonValueKind.True) ||
                city.GetRawText()!=p["convertIntoCity"])return raw;

            string site=FormattableString.Invariant($"tileIndex={tile} ({x},{y}) maxTurns={p["maxTurns"]}. No order sent.");
            const string hint=" Check military orders. Recheck map_hex in live sight.";
            string prefix=$"[{code} @ {call.Name}({outcome.TargetKey})] ";
            return site+(prefix.Length+site.Length+hint.Length<=180 ? hint : " Recheck sight.");
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            System.Diagnostics.Trace.TraceWarning("Kept the original settlement summary ({0}).",ex.GetType().Name);
            return raw;
        }
    }

    internal static string? SiteRejection(GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView v)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) ||
            cmd.ActionType is not ("found_outpost" or "goto_and_settle"))return null;
        // A raw diagnostic or free-form error must not separately repeat hidden
        // tile flags, even when the verified site-specific reading was withheld.
        string response=$"Settlement response={ticket.OrderResponse}, post={ticket.PostOrderResponse??"unavailable"}.";
        if (cmd.Parameters.ContainsKey(SettlementCursorBinding.Evidence))
            return FogRejection+SiteSelectionNote(cmd,v);
        if (UnpostedCampSearch(cmd, ticket, v) is {} selection)
            return selection;
        string route=SitePathObservation(cmd,ticket,v);
        string site=SiteFailure(cmd,ticket,v);
        return response+route+(site.Length>0 ? site :
            UnconfirmedCampSite(cmd,ticket,v));
    }

    private static string UnconfirmedCampSite(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView v)
    {
        const string fallback=" No verified site reason. Check the owned army and another visible site before retrying. No alternate order was sent.";
        if (string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId ||
            ticket.ActionType!=cmd.ActionType || ticket.Succeeded || ticket.IsTimeout ||
            ticket.OutcomeKind!=OrderOutcomeKind.Failed || ticket.OrderResponse!="Invalid" ||
            ticket.PostOrderResponse!="Invalid" || ticket.ValidationStatus!="Unavailable" ||
            ticket.OrderType!=(cmd.ActionType=="goto_and_settle"?"OrderGoToAndSettle":"OrderArmySettle") ||
            cmd.Parameters.ContainsKey(SettlementCursorBinding.Evidence) || ValidateSiteSelection(cmd,v)!=null ||
            !bool.TryParse(cmd.Parameters.GetValueOrDefault("convertIntoCity"),out bool city) || city ||
            v.Meta.SandboxFrame<0 || !int.TryParse(cmd.Parameters["tileIndex"],NumberStyles.None,
                CultureInfo.InvariantCulture,out int target) || target<0 ||
            FieldIdentity.Visible(v,target) is not {} h || h.Column!=target%v.Meta.WorldWidth ||
            h.Row!=target/v.Meta.WorldWidth)return fallback;
        ulong id=ulong.Parse(cmd.Parameters["armyGuid"],CultureInfo.InvariantCulture);
        return $" No verified site reason. Input F{v.Meta.SandboxFrame} selected ({h.Column},{h.Row}) for army {id}. "+
            $"Check actions:army:{id} on the army's current tile. If CreateCamp is unavailable, eligibility is unknown. "+
            "Prefer a fresh site check and quote before another attempt. No alternate order was sent.";
    }

    // TryOrderPath publishes the player path status on this command only when
    // the entire path was visible. This is separate from the native order
    // validator and from the optional site recheck. Never parse ticket.Message.
    private static string SitePathObservation(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView v)
    {
        if (cmd.ActionType!="goto_and_settle" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
            ticket.Succeeded || ticket.IsTimeout || ticket.OutcomeKind!=OrderOutcomeKind.Failed ||
            ValidateSiteSelection(cmd,v)!=null)return "";
        bool posted=ticket.OrderType=="OrderGoToAndSettle" && ticket.OrderResponse=="Invalid" && ticket.PostOrderResponse=="Invalid";
        bool local=ticket.OrderResponse is "PlayerPathUnavailable" or "Invalid" &&
            string.IsNullOrEmpty(ticket.OrderType) && ticket.PostOrderResponse==null && ticket.PostOrderResponseValue==null;
        if (!(posted && ticket.PathResultStatus=="Success" || local && ticket.PathResultStatus=="Fail"))return "";
        int target=int.Parse(cmd.Parameters["tileIndex"],CultureInfo.InvariantCulture);
        var cell=FieldIdentity.Visible(v,target);
        if (cell==null || target<0 || cell.Column!=target%v.Meta.WorldWidth || cell.Row!=target/v.Meta.WorldWidth)return "";
        int limit=int.Parse(cmd.Parameters["maxTurns"],CultureInfo.InvariantCulture);
        string path=$" Player path to ({cell.Column},{cell.Row}) with maxTurns={limit} returned {ticket.PathResultStatus}.";
        return posted ? path+" The combined order was rejected. A path alone gives no placement approval." :
            path+" No settlement order was posted.";
    }

    internal static string SiteFailure(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView v)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) ||
            cmd.ActionType is not ("found_outpost" or "goto_and_settle") ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType || ticket.Succeeded ||
            ticket.IsTimeout || ticket.ValidationStatus!="Rechecked" || ticket.ValidationFrame is not int frame ||
            frame<v.Meta.SandboxFrame || ValidateSiteSelection(cmd,v)!=null)return "";
        var p=cmd.Parameters;
        bool convert=bool.Parse(p["convertIntoCity"]);
        int tile=int.Parse(p["tileIndex"],CultureInfo.InvariantCulture);
        string order=cmd.ActionType=="goto_and_settle"?"OrderGoToAndSettle":convert?"OrderArmyConvertToCity":"OrderArmySettle";
        string method=convert?"ArmyActionHelper.FillFoundCityFailures":"ArmyActionHelper.FillCreateCampFailures";
        if (p.ContainsKey(SettlementCursorBinding.Evidence) || !SettlementSiteScope.Visible(v,tile))return "";
        if (ticket.OrderType!=order || ticket.ValidationReadings is not [var result] || result?.Source!=method ||
            !SettlementSiteScope.Disclosable(result.Masks,SettlementSiteScope.Deposit(v,tile)))
            return "";
        var hex=FieldIdentity.Visible(v,tile);
        string hint=$" Rechecked {(convert?"city":"camp")} site ({hex.Column},{hex.Row}) at F{frame}.";
        var flags=result.Masks.SelectMany(m=>m.Names).ToArray();
        hint+=" "+method+" flags="+(flags.Length==0?"None":string.Join("|",flags))+".";
        if (!convert && cmd.ActionType=="goto_and_settle" && ticket.OutcomeKind==OrderOutcomeKind.Failed &&
            ticket.OrderResponse=="Invalid" && ticket.PostOrderResponse=="Invalid" &&
            frame<=(long)v.Meta.SandboxFrame+1 && flags.Contains("AtLeastOneSeafaringUnit",StringComparer.Ordinal) &&
            ulong.TryParse(p["armyGuid"],NumberStyles.None,CultureInfo.InvariantCulture,out ulong armyId) &&
            FieldIdentity.Army(v,armyId) is {IsOnWater:true,OwnCondition.OwnRosterVerified:true} selected &&
            SettlementSiteScope.Visible(v,selected.TileIndex))
            hint+=" The selected army was shown on water. The camp recheck reports a seafaring restriction. "+
                "If you use move_army to land separately, verify where the army stops and recheck placement before trying mode=direct there.";
        if (!convert && result.CampPrice is {} price &&
            SettlementSiteScope.SameCampPrice(price,v.Meta.GameId,v.Meta.LoadId,v.Meta.EmpireIndex,
                v.Meta.Turn,frame,ulong.Parse(p["armyGuid"],CultureInfo.InvariantCulture),tile,result.Masks))
            hint+=" "+LiveFormationPanel.SitePrice(price)+" at this recheck. This is not a debit.";
        if (!convert && result.Masks.Any(x=>x.Names.Contains("NoPOIAllowed")) && SettlementSiteScope.Deposit(v,tile))
        {
            string key=LiveMapDatabase.RevealedResourceId(hex.ResourceDepositName,LiveMapDatabase.BuildAppearedResourceSet(v));
            if (key.Length>0)hint+=$" Your map shows {key} on that site.";
        }
        return hint+$" Check view_panel(tab=\"military\",targetId=\"actions:army:{p["armyGuid"]}\") for the current tile. No alternate order was sent.";
    }
}
