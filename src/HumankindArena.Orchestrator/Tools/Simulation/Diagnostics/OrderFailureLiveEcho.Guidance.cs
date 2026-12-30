namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// R21 (P1-C1): Extended Bridge failure-flag guidance covering Diplomacy, Grievances, Surrender
/// Territory &amp; Submission, International Congress, Consulate Agreements &amp; Leverage Actions,
/// Minor Treaties &amp; Patronage, Trade, Air Squadrons, and Tactical/Siege/Reinforcement Battles.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    private static string ExtendedBridgeFailureGuidance(
        string allLower,
        string actionType,
        Dictionary<string, string>? p)
    {
        bool Has(string token) => allLower.Contains(token, StringComparison.Ordinal);

        // --- Surrender Territory & Surrender Submission (SurrenderTerritoryFailureFlags / SurrenderSubmissionFailureFlags) ---
        if (Has("notenoughtofulfilldemands") || Has("notenoughwarscore"))
            return "your available War Score does not cover the selected surrender demands/territories/submission — remove lower-priority terms or earn more War Score before submitting.";
        if (Has("citycenternotoccupied") || Has("occupiedbysomeoneelse"))
            return "that territory's City Center/Main Plaza is not occupied by you — occupy the city center first or pick a different territory in surrender terms.";
        if (Has("citybeingbesieged") || Has("containsboroughbeingbesieged"))
            return "a city or district in that territory is currently under siege — resolve the siege first before adding it to surrender terms.";
        if (Has("invalidconnectivity") || Has("linkedtodemand") || Has("notclaimed"))
            return "that territory cannot be toggled because of surrender connectivity/claim/demand-link rules — keep demanded or connected territories together and inspect surrender terms in diplomacy.";
        if (Has("hasaliege"))
            return "a vassalized empire already has a liege and cannot be submitted as a vassal — remove vassalization from the surrender terms.";

        // --- Diplomatic Actions (DiplomaticActionFailureFlags) ---
        if (Has("otherhasdemand") || Has("ownerhasdemand") || Has("pendingdemand"))
            return "an unresolved bilateral Demand blocks this diplomatic action — accept, refuse, withdraw, or resolve active demands first (view_panel(tab=\"diplomacy\")).";
        if (Has("answeragreementfirst") || Has("answerpropositionfirst") || Has("answerconsulatagreementfirst") || Has("answergiftpropositionfirst") || Has("ongoingproposition") || Has("giftpropositioninprogress"))
            return "there is already an open bilateral proposal/agreement/gift awaiting a reply — accept, refuse, or cancel the pending proposition first.";
        if (Has("belowformalwarmoralthreshold") || Has("belowsurprisewarmoralthreshold") || Has("nomoremoral") || Has("cannotaffordmoralcost") || Has("notenoughwarmoral") || Has("wrongmoralforceothertosurrender"))
            return "your War Support (morale) does not meet the engine threshold for this war/diplomatic action — build War Support via grievances/battles or choose a legal diplomatic option.";
        if (Has("useformalwarinstead"))
            return "you already qualify for a Formal War — declare FormalWar instead of SurpriseWar.";
        if (Has("alreadyatwar") || Has("notatwar"))
            return "the war/peace state with this partner does not match the requested diplomatic action — refresh view_panel(tab=\"diplomacy\") and pick an action valid for the current state.";
        if (Has("cantproposeagainyet") || Has("insulted") || Has("treatyrefusedby") || Has("agreementrefusedby") || Has("consulatagreementrefusedby") || Has("demandrefused"))
            return "a recent refusal/cooldown blocks repeating this proposal right now — wait for the diplomatic timeout to expire or pick a different action.";
        if (Has("isvassal") || Has("otherisvassal") || Has("atwarbetweenourliege") || Has("atwarwithmyliege") || Has("atwarwithyourliege"))
            return "vassal/liege diplomatic restrictions block this bilateral action — check liege relationships in view_panel(tab=\"diplomacy\").";
        if (Has("wrongongoingsurrenderstate") || Has("wrongforceothertosurrenderstate") || Has("wrongsurrendertootherstate") || Has("ongoingsurrenderproposition") || Has("finishsurrenderfirst"))
            return "an active surrender negotiation is in progress — complete or cancel the surrender terms first via surrender_terms.";
        if (Has("pendinginternationalcrisis") || Has("ongoinginternationalcrisis") || Has("ongoingcrisis") || Has("notincrisis"))
            return "an International Congress crisis state governs this bilateral action — resolve or vote on the active crisis in congress_action first.";
        if (Has("inprehistory") || Has("notavailableinprehistory"))
            return "this diplomatic/society action is unavailable in the Neolithic Era — advance to the Ancient Era first.";
        if (Has("agreementsattheirhighest") || Has("canonlytradewithally") || Has("othercanonlytradewithally") || Has("alreadystalling") || Has("alreadycountered") || Has("wrongtreatystatus") || Has("wrongescalationstatus") || Has("wrongdiplomaticaction"))
            return "the current treaty/agreement tier or bilateral state does not permit this action — re-read available actions in view_panel(tab=\"diplomacy\").";

        // --- Diplomatic Grievances (DiplomaticGrievanceActionFailureFlags) ---
        if (Has("noavailablegrievances") || Has("grievancehasbeenoverrided") || Has("grievanceisrenounced"))
            return "that grievance is no longer actionable (already demanded, renounced, or expired) — refresh view_panel(tab=\"diplomacy\") for current grievance IDs.";

        // --- Consulate Agreements & Leverage Actions (ConsulatActionFailureFlags) ---
        if (Has("initiatorhasnofunctionalconsulat") || Has("otherhasnofunctionalconsulat") || Has("initiatorconsulat") || Has("otherconsulat") || Has("noconsulatbuilt"))
            return "both sides need a functional Embassy/Consulate (and the Diplomacy expansion active) — build/repair your Embassy before retrying.";
        if (Has("notenoughleveragepoints") || Has("notenoughleverage"))
            return "you do not have enough Leverage points against this partner — collect Leverage Intel or renounce grievances before retrying.";
        if (Has("agreementalreadyactive") || Has("agreementalreadyproposed") || Has("noagreementinproposition"))
            return "the Consulate agreement state changed (already active/proposed or no open proposal) — refresh view_panel(tab=\"diplomacy\") and pick an enabled action.";
        if (Has("nodemandtoenforce") || Has("othercantcrossyourterritory") || Has("otherisexpansionist") || Has("empiresdontknoweachothers"))
            return "the target does not meet this Consulate/Leverage prerequisite — refresh view_panel(tab=\"diplomacy\") and check the live option flags.";

        // --- International Congress (InternationalFailureFlags) ---
        if (Has("internationaldisabled") || Has("notincorrectera") || Has("notenoughempiresmet") || Has("sessionhasnotstarted"))
            return "the Congress of Humankind session is not yet unlocked or active — wait until Congress opens.";
        if (Has("wrongsessionleader") || Has("noproposablecivic") || Has("wrongcivicproposal"))
            return "only the current Congress session leader can propose a listed eligible civic — inspect view_panel(tab=\"diplomacy\") for the active leader and proposable civics.";
        if (Has("alreadyvoted") || Has("voteinactive") || Has("voteactive") || Has("nocrisisvote") || Has("nocivicvote") || Has("wrongvotechoice"))
            return "the Congress ballot state changed (already voted, vote closed, or invalid choice index) — refresh view_panel(tab=\"diplomacy\") before voting.";
        if (Has("notenoughsway") || Has("notenoughaction"))
            return "you lack the required Congress Sway/Actions for this Congress vote or bribe — check live Congress costs in view_panel(tab=\"diplomacy\").";

        // --- Minor Treaties & Patronage (Simulation.FailureFlags) ---
        if (Has("minorpatronizationnothighenough"))
            return "your Patronage level with this Independent People is too low for this treaty — invest Money/Influence via minor_action(op=\"patronize\") first.";
        if (Has("notincontactwithminor") || Has("minorfactionindecline") || Has("minorempirenotvalidstate") || Has("minorcrisisfromsourceempire") || Has("cannotassimilateminorundersiege") || Has("targetnotminorempire"))
            return "this Independent People cannot accept the action (missing contact, in decline, under siege, or hostile crisis) — inspect view_panel(tab=\"minors\").";

        // --- Trade (TradeFailureFlags) ---
        if (Has("nopath") && actionType.Contains("trade", StringComparison.OrdinalIgnoreCase))
            return "there is no valid unblocked trade route to this seller — secure sea/land connectivity or open borders first.";
        if (Has("notradepermission") || Has("tradelinksuspended") || Has("nocontactwithempire") || Has("empireisdead"))
            return "trade with this partner is currently blocked (missing treaty/permission, suspended link, or war) — check active agreements in view_panel(tab=\"trade\").";
        if (Has("nomoreresourcestobuy") || Has("nomoreresourcestostopbuying") || Has("noresourcetostopbuying") || Has("invalidamountselected") || Has("noextractor") || Has("invalidresource") || Has("cannotchangesharedresource") || Has("cannotselltolesser") || Has("cannotselltomyself"))
            return "the requested trade quantity/resource is no longer valid for this seller — refresh view_panel(tab=\"trade\") and use a live available count.";

        // --- Air Squadrons & Strikes (SquadronActionFailureFlags) ---
        if (Has("squadronispatrolling"))
            return "the squadron is currently on patrol — turn patrol OFF via air_command(op=\"patrol\", enabled=false) before issuing another mission.";
        if (Has("noactionremaining") || Has("alreadyperformingaction"))
            return "this squadron/unit has no actions left this turn (or is busy) — end_turn to refresh air actions.";
        if (Has("squadronlockedbybattle") || Has("cannotflyinbattle"))
            return "this squadron is locked by an active battle — resolve the battle first.";
        if (Has("targetoutofrange") || Has("bombardmentpositionnotvalid") || Has("notargetontile") || Has("positionnotvisible") || Has("cannotbombardanambush"))
            return "the strike target is out of range, not visible, or has no valid bombardable target — check strike preview/range and select a visible in-range tile.";
        if (Has("cannotnuclearstrikesametarget") || Has("cannotnuclearstrikewithmultipleunits") || Has("diplomaticabilitycannotnuclearstrike") || Has("diplomaticabilitycannotattack") || Has("diplomaticabilitydoesntallowwar"))
            return "diplomatic or nuclear-strike rules block this strike (single silo/unit only, valid hostile target, no duplicate nuclear strike on the same tile).";
        if (Has("notenoughstrategicresources"))
            return "your empire lacks the Strategic Resource access (e.g. Oil/Uranium) required for this unit/air action — inspect view_panel(tab=\"economy\").";

        // --- Tactical Battle, Attack, Reinforcement & Retreat (UIBattleActionsFailureFlags / BattleAttackFailureFlags / BattleReinforcementFailureFlags / BattleRetreatFailureFlags) ---
        if (Has("notyourturntoplay") || Has("incorrectbattlestate") || Has("wrongbattlerole") || Has("waitingforbesiegerfirstaction") || Has("automaticbattleison"))
            return "the battle phase or active player changed (or AI battle control is ON) — refresh view_panel(tab=\"military\", targetId=\"battle:<id>\") and issue an action valid for the current phase.";
        if (Has("alreadyplayed") || Has("noattackplayability") || Has("nomoveplayability") || Has("outofroundmovement") || Has("alreadyconfirmed") || Has("alreadyendeddeployment") || Has("alreadywantstocontinuesieging"))
            return "this unit or battle phase has already acted — select a remaining idle unit or end the current battle round/phase.";
        if (Has("toofar") || Has("outofsight") || Has("outofarea") || Has("outofdeploymentarea") || Has("outofrangenomove") || Has("needtomovefirst") || Has("invalidattacktransition") || Has("blockedbyneighbour") || Has("cannotmeleeattackhover") || Has("landseaincompatible") || Has("sealandincompatible") || Has("cannotattacktargettype") || Has("tileisnotempty"))
            return "the battle cell/target is illegal for this unit (range, line-of-sight, terrain/domain, zone-of-control, or occupied tile) — inspect battle:<id>:unit:<buId>:<x>:<y> to verify legal targets.";
        if (Has("cannotjoinparticipant") || Has("cannotjoininnerareaofbattle") || Has("armyalreadyinbattle") || Has("cannotjoinambushbattle") || Has("cannotjoinduringretreat") || Has("invalidposition") || Has("occupiedposition"))
            return "this army cannot reinforce the battle from its current tile or battle state — move to an open valid reinforcement edge tile or wait for the battle phase.";
        if (Has("retreatmidbattle") || Has("unitwontretreat") || Has("isambush") || Has("retreatedstatus") || Has("isbesieged"))
            return "retreat is disallowed in this battle state (ambush, besieged, mid-battle restriction, or already retreated) — fight or surrender instead.";
        if (Has("novalidunitforsortie") || Has("novalidunitforassault") || Has("participantsarenotdeployed") || Has("noidleunits") || Has("nounitsleft"))
            return "no eligible units are available for this battle/siege command — refresh the live battle panel for valid actions.";

        return string.Empty;
    }
}
