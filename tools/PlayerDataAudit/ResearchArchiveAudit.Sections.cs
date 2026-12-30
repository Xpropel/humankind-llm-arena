using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

internal static partial class ResearchArchiveAudit
{
    private static void InspectBilateralRecords(
        RVal view, RVal meta, BigInteger seat, BigInteger turn, string bridgeVersion,
        Dictionary<string, long> findings, Dictionary<string, long> counts)
    {
        if (!IsAtLeast0619(bridgeVersion)) return;

        var known = new HashSet<BigInteger> { seat };
        foreach (RVal row in OptionalArr(meta, "KnownFameStandings"))
        {
            known.Add(RequireStrictInt(row, "EmpireIndex"));
        }

        RVal? dip = OptionalObj(view, "Diplomacy");
        var incoming = new Dictionary<(BigInteger Sender, BigInteger Index), RVal>();
        var allClaims = new HashSet<(BigInteger Sender, BigInteger Index)>();
        foreach (RVal claim in OptionalArr(dip, "Demands"))
        {
            BigInteger sender = RequireStrictInt(claim, "InitiatorEmpireIndex");
            BigInteger target = RequireStrictInt(claim, "TargetEmpireIndex");
            RVal? proof = claim.Get("IncomingReference");
            RVal? idxVal = claim.Get("Index");
            bool idxOk = idxVal is { IsInt: true } && idxVal.IntVal >= BigInteger.Zero;
            if (sender == target ||
                (seat != sender && seat != target) ||
                !known.Contains(sender) ||
                !known.Contains(target) ||
                !idxOk ||
                allClaims.Contains((sender, idxVal!.IntVal)))
            {
                Inc(findings, "InvalidClaimScope");
                continue;
            }
            BigInteger index = idxVal.IntVal;
            allClaims.Add((sender, index));
            if (seat == sender)
            {
                if (!IsNullOrMissing(proof)) Inc(findings, "UnexpectedOwnDemandSeal");
                continue;
            }
            Inc(counts, "IncomingClaims");
            if (!IsHex64(proof))
            {
                Inc(findings, "UnboundIncomingClaim");
                continue;
            }
            string material = string.Format(CultureInfo.InvariantCulture, "claim-selector/{0}/{1}/{2}",
                seat, sender, proof!.StrVal);
            byte[] digest = SHA256.HashData(ReceiptJson.Utf8NoBom.GetBytes(material));
            uint be = ((uint)digest[0] << 24) | ((uint)digest[1] << 16) | ((uint)digest[2] << 8) | digest[3];
            BigInteger expected = be & 0x7fffffffU;
            if (index != expected)
            {
                Inc(findings, "InvalidIncomingSelector");
                continue;
            }
            incoming[(sender, index)] = claim;
        }

        var offers = new HashSet<string>(StringComparer.Ordinal);
        foreach (RVal offer in OptionalArr(dip, "SurrenderPropositions"))
        {
            Inc(counts, "BilateralSurrenders");
            BigInteger winner = RequireStrictInt(offer, "WinnerEmpireIndex");
            BigInteger loser = RequireStrictInt(offer, "LoserEmpireIndex");
            RVal? editor = offer.Get("EmpireToFill");
            string? status = offer.GetStr("Status");
            RVal? reference = offer.Get("OfferReference");
            if (!IsHex64(reference) || offers.Contains(reference!.StrVal) || !IsNullOrMissing(offer.Get("PoolAllocationIndex")))
            {
                Inc(findings, "UnboundSurrenderOffer");
            }
            else
            {
                offers.Add(reference.StrVal);
            }

            bool draft = status != null && DraftStatuses.Contains(status) && ValueEqualsInt(editor, seat);
            bool badEditor = editor is { IsInt: true } && editor.IntVal >= BigInteger.Zero &&
                             editor.IntVal != winner && editor.IntVal != loser;
            if ((seat != winner && seat != loser) ||
                winner == loser ||
                !known.Contains(winner) ||
                !known.Contains(loser) ||
                badEditor ||
                (!draft && (status == null || !PublishedSurrenderStatuses.Contains(status))))
            {
                Inc(findings, "InvalidSurrenderScope");
            }

            var used = new HashSet<BigInteger>();
            foreach (RVal term in OptionalArr(offer, "DemandTerms"))
            {
                RVal? idxVal = term.Get("DemandIndex");
                RVal? proof = term.Get("IncomingReference");
                if (!(idxVal is { IsInt: true }) || idxVal.IntVal < BigInteger.Zero || used.Contains(idxVal.IntVal))
                {
                    Inc(findings, "InvalidSurrenderClaim");
                    continue;
                }
                BigInteger idx = idxVal.IntVal;
                used.Add(idx);
                if (winner == seat)
                {
                    if (!IsNullOrMissing(proof)) Inc(findings, "UnexpectedOwnSurrenderSeal");
                    continue;
                }
                if (!incoming.TryGetValue((winner, idx), out RVal? claim) ||
                    !PyFieldEqual(proof, claim.Get("IncomingReference")) ||
                    loser != seat)
                {
                    Inc(findings, "UnboundSurrenderClaim");
                    continue;
                }
                if (IsClaimCreatedNegativeOrMissing(term))
                {
                    bool incTrue = term.Get("Included") is { IsBool: true, BoolVal: true };
                    bool completeFalse = offer.Get("IncludedTermsComplete") is { IsBool: true, BoolVal: false };
                    if (!IsNullOrMissing(term.Get("CurrentValidity")) || (incTrue && !completeFalse))
                    {
                        Inc(findings, "UnverifiedSurrenderTerm");
                    }
                    continue;
                }
                bool mismatch = false;
                foreach (var pair in LinkedSurrenderFields)
                {
                    if (!PyFieldEqual(term.Get(pair.TermKey), claim.Get(pair.ClaimKey)))
                    {
                        mismatch = true;
                        break;
                    }
                }
                string? claimStatus = claim.GetStr("Status");
                RVal expectedValidity = claimStatus == "Valid" ? RVal.FromBool(true) :
                                        claimStatus == "Invalid" ? RVal.FromBool(false) : RVal.Null;
                if (mismatch || !PyFieldEqual(term.Get("CurrentValidity"), expectedValidity))
                {
                    Inc(findings, "MismatchedSurrenderTerm");
                }
            }
        }

        RVal? events = OptionalObj(view, "EventsAndNotifications");
        foreach (RVal note in OptionalArr(events, "RecentNotifications"))
        {
            if (HasForbiddenInternalKey(note.Get("Fields")) || HasForbiddenInternalKey(note.Get("Payload")))
            {
                Inc(findings, "NativeNotificationClaim");
            }
        }

        var peers = new HashSet<BigInteger>();
        foreach (RVal gift in OptionalArr(dip, "PendingGifts"))
        {
            Inc(counts, "PublishedGifts");
            BigInteger sender = RequireStrictInt(gift, "InitiatorEmpireIndex");
            BigInteger recipient = RequireStrictInt(gift, "OtherEmpireIndex");
            BigInteger peer = sender == seat ? recipient : sender;
            if (!IsNullOrMissing(gift.Get("GiftPropositionIndex"))) Inc(findings, "NativeGiftIdentifier");
            if (!IsHex64(gift.Get("Review"))) Inc(findings, "UnboundGift");

            string? status = gift.GetStr("Status");
            BigInteger proposedTurn = RequireStrictInt(gift, "ProposedAtTurn");
            bool initMatch = gift.Get("IsInitiator") is { IsBool: true } ib && ib.BoolVal == (sender == seat);
            if (sender == recipient ||
                (seat != sender && seat != recipient) ||
                !known.Contains(peer) ||
                peers.Contains(peer) ||
                !initMatch ||
                (status != "Proposed" && status != "Countered") ||
                proposedTurn < BigInteger.Zero || proposedTurn > turn)
            {
                Inc(findings, "UnexpectedGiftScope");
            }
            peers.Add(peer);
            foreach (string key in new[] { "MoneyMax", "MoneyMaxExact", "InfluenceMax", "InfluenceMaxExact" })
            {
                if (!IsNullOrMissing(gift.Get(key)))
                {
                    Inc(findings, "PublishedGiftEditorLimit");
                    break;
                }
            }
        }

        RVal? vote = OptionalObj(dip, "InternationalCongress");
        RVal? civicIndex = vote?.Get("ActiveCivicVoteIndex");
        if (!IsNullOrMissing(civicIndex))
        {
            bool isMinusOne = civicIndex!.IsInt && civicIndex.IntVal == BigInteger.MinusOne;
            if (!isMinusOne || IsTruthy(vote?.Get("AnyActiveCivicVote")))
            {
                Inc(findings, "NativeCivicVoteIdentifier");
            }
        }

        var labels = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (RVal row in OptionalArr(vote, "ActiveCrisisVotes"))
        {
            Inc(counts, "CongressCrisisRecords");
            BigInteger first = RequireStrictInt(row, "TurnBegin");
            BigInteger last = RequireStrictInt(row, "TurnEnd");
            BigInteger sender = RequireStrictInt(row, "DeclaratorEmpireIndex");
            BigInteger recipient = RequireStrictInt(row, "TargetedEmpireIndex");
            string label = string.Format(CultureInfo.InvariantCulture, "E{0}-E{1}-E{2}-T{3}-T{4}",
                seat, sender, recipient, first, last);
            if (labels.ContainsKey(label) || sender == recipient ||
                !known.Contains(sender) || !known.Contains(recipient) ||
                first < BigInteger.Zero || first > turn || last < first ||
                !ValueEqualsInt(vote?.Get("ViewerEmpireIndex"), seat))
            {
                Inc(findings, "UnexpectedCrisisScope");
            }
            if (!IsNullOrMissing(row.Get("PoolAllocationIndex")))
            {
                Inc(findings, "NativeCrisisIdentifier");
            }
            labels[label] = row.GetStr("State") == "Active" && row.Get("MyBallotKnown") is { IsBool: true, BoolVal: true };
        }

        foreach (RVal option in OptionalArr(vote, "Options"))
        {
            RVal? labelVal = option.Get("CrisisSelection");
            string? action = option.GetStr("Action");
            bool crisis = action != null && CrisisOptionActions.Contains(action);
            if (!IsNullOrMissing(option.Get("CrisisId")))
            {
                Inc(findings, "NativeCongressOptionIdentifier");
            }
            bool labelActive = labelVal is { IsStr: true } && labels.TryGetValue(labelVal.StrVal, out bool ok) && ok;
            if (!ValueEqualsInt(option.Get("ViewerEmpireIndex"), seat) ||
                (crisis && !labelActive) ||
                (!crisis && !IsNullOrMissing(labelVal)))
            {
                Inc(findings, "UnboundCongressOption");
            }
        }
    }

    private static void InspectStarRecords(
        RVal view, RVal meta, BigInteger turn, string bridgeVersion,
        Dictionary<string, long> findings, Dictionary<string, long> counts)
    {
        bool current = IsAtLeast0619(bridgeVersion);
        RVal era = RequireObj(view, "EraAndCulture");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (RVal row in OptionalArr(era, "EraStars"))
        {
            Inc(counts, "EraStarRows");
            string? key = row.GetStr("DefinitionName");
            BigInteger level = RequireStrictInt(row, "UnlockedLevel");
            BigInteger limit = RequireStrictInt(row, "MaxLevel");
            if (string.IsNullOrEmpty(key) || seen.Contains(key) || level < BigInteger.Zero || level > limit || limit <= BigInteger.Zero)
            {
                Inc(findings, "InvalidEraStar");
                continue;
            }
            seen.Add(key);
            if (current && !IsNullOrMissing(row.Get("IsLocked"))) Inc(findings, "LegacyEraStarLock");
            foreach (string name in new[] { "ExtraThreshold", "ExtraThresholdExact" })
            {
                RVal? v = row.Get(name);
                if (!IsNullOrMissing(v) && IsNegativeNumber(v!))
                {
                    Inc(findings, "InvalidEraStarBaseline");
                    break;
                }
            }
            List<RVal> thresholds = OptionalArr(row, "AllThresholdsExact");
            if (thresholds.Count == 0)
            {
                Inc(counts, "NoEraStarDetail");
            }
            else if (limit == thresholds.Count)
            {
                Inc(counts, "FullEraStarDetail");
                if (level < limit && !PyFieldEqual(row.Get("NextThresholdExact"), thresholds[(int)level]))
                {
                    Inc(findings, "InconsistentEraStarTarget");
                }
            }
            else
            {
                Inc(findings, "IncompleteEraStarTiers");
            }
            if (level == limit)
            {
                Inc(counts, "MaxedEraStars");
                foreach (string k in new[]
                {
                    "NextThreshold", "NextThresholdExact", "FameReward",
                    "FameRewardExact", "CurrentRewardBeforeFameBonus", "CurrentRewardBeforeFameBonusExact"
                })
                {
                    if (!IsNullOrMissing(row.Get(k)))
                    {
                        Inc(findings, "UnissuedEraStarForecast");
                        break;
                    }
                }
            }
            if (row.Get("FameRewardKnown") is { IsBool: true, BoolVal: true })
            {
                Inc(counts, "EraStarNextRewards");
                if (IsNullOrMissing(row.Get("FameRewardExact"))) Inc(findings, "MissingEraStarReward");
            }
            var issued = new HashSet<BigInteger>();
            foreach (RVal tier in OptionalArr(row, "EarnedTiers"))
            {
                BigInteger index = RequireStrictInt(tier, "Level");
                RVal? when = tier.Get("UnlockTurn");
                Inc(counts, "EarnedStarTiers");
                bool badWhen = !IsNullOrMissing(when) &&
                               (!(when is { IsInt: true }) || when.IntVal < BigInteger.Zero || when.IntVal > turn);
                if (index < BigInteger.One || index > level || issued.Contains(index) || badWhen)
                {
                    Inc(findings, "UnissuedEraStarTier");
                }
                issued.Add(index);
            }
        }

        RVal? empInfo = OptionalObj(meta, "EmpireInfo");
        foreach (RVal item in OptionalArr(empInfo, "EraStarCatchupInfos"))
        {
            List<RVal> awards = OptionalArr(item, "UnlockTurns");
            Inc(counts, "CatchupStarTurns", awards.Count);
            string? defName = item.GetStr("EraStarCatchupDefinitionName");
            RVal? lvlVal = item.Get("Level");
            BigInteger levelBound = BigInteger.Zero;
            if (!IsNullOrMissing(lvlVal))
            {
                if (!lvlVal!.IsInt) throw new InvalidDataException("Invalid catchup Level.");
                levelBound = lvlVal.IntVal;
            }
            bool badAward = awards.Any(x => !(x is { IsInt: true }) || x.IntVal < BigInteger.Zero || x.IntVal > turn);
            if (string.IsNullOrEmpty(defName) || awards.Count > levelBound || badAward)
            {
                Inc(findings, "InvalidCatchupStar");
            }
        }
    }

    private static void InspectCityAbilities(
        RVal view, RVal meta, BigInteger seat, BigInteger turn, BigInteger frame, string bridgeVersion,
        Dictionary<string, long> findings, Dictionary<string, long> counts)
    {
        if (!IsAtLeast0619(bridgeVersion)) return;
        RVal era = RequireObj(view, "EraAndCulture");
        RVal? menu = OptionalObj(era, "AffinityTargets");
        if (menu == null) return;

        var cities = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (RVal row in OptionalArr(view, "Settlements"))
        {
            if (row.GetStr("Status") == "City")
            {
                string key = CanonicalKey(row.Get("SettlementGuid"));
                cities[key] = cities.TryGetValue(key, out int c) ? c + 1 : 1;
            }
        }

        string ability = RequireStr(menu, "Ability");
        bool cityMenu = CityMenuAbilities.Contains(ability);
        if (!ValueEqualsInt(menu.Get("ViewerEmpireIndex"), seat) ||
            !ValueEqualsInt(menu.Get("Turn"), turn) ||
            !ValueEqualsInt(menu.Get("SandboxFrame"), frame))
        {
            Inc(findings, "StaleAbilityMenu");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (RVal row in RequireArr(menu, "Targets"))
        {
            RVal? targetVal = row.Get("TargetId");
            if (targetVal == null) throw new InvalidDataException("Missing TargetId.");
            string key = CanonicalKey(targetVal);
            RVal? valid = row.Get("CityOrderValid");
            RVal? gain = row.Get("PopulationGain");
            if (seen.Contains(key)) Inc(findings, "DuplicateAbilityTarget");
            seen.Add(key);

            if (!cityMenu)
            {
                if (!IsNullOrMissing(valid) || !IsNullOrMissing(gain)) Inc(findings, "NonCityAbilityDetails");
                continue;
            }
            bool keyEmpty = IsNullOrMissing(targetVal) || (targetVal.IsStr && targetVal.StrVal.Length == 0);
            int cityCount = cities.TryGetValue(key, out int cc) ? cc : 0;
            if (keyEmpty || cityCount != 1) Inc(findings, "UnboundCityAbility");
            Inc(counts, "CityAbilityTargets");
            if (!IsNullOrMissing(valid))
            {
                Inc(counts, "CityAbilityChecks");
                if (!valid!.IsBool) Inc(findings, "MalformedCityAbility");
            }
            bool toggledOn = row.Get("ToggledOn") is { IsBool: true, BoolVal: true };
            RVal? timer = toggledOn ? row.Get("MinActiveLockTurns") : row.Get("CooldownTurns");
            string? failureFlags = row.GetStr("FailureFlags");
            if (failureFlags == "None" && IsNullOrMissing(timer))
            {
                Inc(counts, "UnblockedCityWithoutClock");
                if (valid is { IsBool: true, BoolVal: true }) Inc(counts, "VerifiedCityWithoutClock");
            }
            if (valid is { IsBool: true, BoolVal: true } &&
                (failureFlags != "None" || (!IsNullOrMissing(timer) && IsPositiveNumber(timer!))))
            {
                Inc(findings, "ConflictingCityAbility");
            }
            if (row.IsObj && row.ObjVal.Keys.Any(k =>
                k.StartsWith("SettlementStolenFrom", StringComparison.Ordinal) ||
                k.StartsWith("NumberOfSettlementStolenFrom", StringComparison.Ordinal)))
            {
                Inc(findings, "MigrationSourceData");
            }
            if (ability == "agrarian_steal_pop") Inc(counts, "MigrationTargets");
            if (!IsNullOrMissing(gain))
            {
                Inc(counts, "MigrationTooltips");
                bool badFlag = (failureFlags ?? string.Empty).Split(',')
                    .Select(w => w.Trim())
                    .Any(w => DisallowedMigrationFlags.Contains(w));
                if (ability != "agrarian_steal_pop" || !(gain is { IsInt: true }) || gain.IntVal < BigInteger.Zero || badFlag)
                {
                    Inc(findings, "InvalidMigrationTooltip");
                }
            }
        }
    }

    private static void InspectOsmosisRecords(
        RVal view, RVal meta, BigInteger seat, string bridgeVersion,
        Dictionary<string, long> findings, Dictionary<string, long> counts)
    {
        if (!IsAtLeast0619(bridgeVersion)) return;
        var own = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (RVal city in OptionalArr(view, "Settlements"))
        {
            string key = CanonicalKey(city.Get("SettlementGuid"));
            own[key] = own.TryGetValue(key, out int c) ? c + 1 : 1;
        }
        var known = new HashSet<BigInteger>();
        foreach (RVal row in OptionalArr(meta, "KnownFameStandings"))
        {
            known.Add(RequireStrictInt(row, "EmpireIndex"));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        RVal? civics = OptionalObj(view, "CultureAndCivics");
        foreach (RVal row in OptionalArr(civics, "ActiveOsmosisEvents"))
        {
            Inc(counts, "OsmosisRows");
            RVal? token = row.Get("PlayerEventId");
            RVal? sender = row.Get("InfluencerEmpireIndex");
            if (!IsNullOrMissing(row.Get("PoolAllocationIndex"))) Inc(findings, "NativeOsmosisIdentifier");
            bool validToken = token is { IsStr: true } && token.StrVal.Length == 40 &&
                              token.StrVal.StartsWith("osmosis:", StringComparison.Ordinal) &&
                              IsLowerHexRange(token.StrVal, 8);
            if (!validToken || seen.Contains(token!.StrVal))
            {
                Inc(findings, "UnboundOsmosisOffer");
            }
            else
            {
                seen.Add(token.StrVal);
            }
            bool senderBad = !IsNullOrMissing(sender) && sender!.IsInt &&
                             sender.IntVal >= BigInteger.Zero && !known.Contains(sender.IntVal);
            if (!ValueEqualsInt(row.Get("Receiver"), seat) || ValueEqualsInt(sender, seat) || senderBad)
            {
                Inc(findings, "UnexpectedOsmosisScope");
            }
            RVal? pCheck = row.Get("PurchaseOrderValid");
            RVal? dCheck = row.Get("DiscardOrderValid");
            bool anyCheck = !IsNullOrMissing(pCheck) || !IsNullOrMissing(dCheck);
            bool isChoice = row.Get("IsChoice") is { IsBool: true, BoolVal: true };
            if (anyCheck)
            {
                RVal? guidVal = row.Get("SettlementGuid");
                string gKey = CanonicalKey(guidVal);
                int ownCount = own.TryGetValue(gKey, out int oc) ? oc : 0;
                bool guidEmpty = IsNullOrMissing(guidVal) || (guidVal!.IsStr && guidVal.StrVal.Length == 0);
                bool badCheckType = (!IsNullOrMissing(pCheck) && !pCheck!.IsBool) ||
                                    (!IsNullOrMissing(dCheck) && !dCheck!.IsBool);
                if (!isChoice || guidEmpty || ownCount != 1 || badCheckType)
                {
                    Inc(findings, "UnboundOsmosisChecks");
                }
            }
            if (isChoice)
            {
                Inc(counts, "OsmosisChoices");
                if (pCheck is { IsBool: true } && dCheck is { IsBool: true }) Inc(counts, "OsmosisPairedValidators");
                if (pCheck is { IsBool: true, BoolVal: true }) Inc(counts, "OsmosisPurchasable");
                if (dCheck is { IsBool: true, BoolVal: true }) Inc(counts, "OsmosisDiscardable");
            }
        }
    }

}
