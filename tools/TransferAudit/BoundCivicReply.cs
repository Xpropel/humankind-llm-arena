using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The standalone audit has no localization bundles. Cover only the simple
    // ASCII case where the release's CleanMarkup yields the same literal words.
    static LawRecord? PlainCivicTitle(ActionWitness w,LawRecord law)
    {
        string raw=law.Title;
        if(raw.Length is <2 or >100 || raw[^1]!=' ' || !char.IsAsciiLetter(raw[^2]))return null;
        var words=raw.Split(' ',StringSplitOptions.None);
        if(words.Length<2 || words[^1]!="" ||
            words.SkipLast(1).Any(x=>x.Length==0 || !x.All(char.IsAsciiLetter)))return null;
        string shown=string.Join(" ",words.SkipLast(1));
        if(raw!=shown+" " || string.Equals(shown,law.Choice,StringComparison.OrdinalIgnoreCase))return null;
        // Exclude any token handled by the icon/label contractions of CleanMarkup.
        string[] tokens={"Food","Industry","Money","Science","Influence","Faith","Stability",
            "War","Support","Fame","Turn","Leverage","Resource","Follower","Pop","Population"};
        if(words.Any(x=>tokens.Contains(x,StringComparer.OrdinalIgnoreCase)))return null;
        foreach(var v in new[]{w.Before,w.After}){
            if(v.P("CultureAndCivics").List("Civics").Where(c=>c.S("DefinitionName")==law.Id).ToArray() is not [var civic] ||
               !UniqueKeys(civic) || civic.List("Choices").Where(c=>c.I("ChoiceIndex")==law.Index &&
               c.S("Name")==law.Choice).ToArray() is not [var choice] || choice.S("LocalizedName")!=raw)return null;
        }
        return law with{Title=shown};
    }

    // Historical confirmation alert for one verified player. No generic
    // notice stripping. The separate order confirmation must match byte for byte.
    static bool LegacyCivicAlerts(ActionWitness w,LawRecord law,string prefix,string suffix)
    {
        if(!EnvelopeNotice(prefix,true)||!EnvelopeNotice(suffix,false))return false;
        var rows=prefix.Split('\n');
        const string race="  - Simultaneous-Turn Notice. Battle state may change before your command arrives. If you receive `BattleClosed`, check your current military panel and any available report.";
        const string cities="  - *Affected City Shifts vs previous observation `[L2.4]`*: ";
        var tail=suffix.Split('\n');
        if(rows.Length!=5 || rows[2]!=race || rows[3]!="" || rows[4]!="" ||
            tail.Length!=3 || tail[0]!="" || tail[1]!="- **Updated this turn** Influence="+Number(law.End) ||
            !tail[2].StartsWith(cities,StringComparison.Ordinal) || tail[2].Length<=cities.Length)return false;
        if(new[]{"SUCCESS:","ERROR","Previous value=","IdeologyShift=","orientation=",
            "pre-order quote","Selected choiceIndex=","Remaining Influence=","NextCivicEnactCost=",
            "Net Influence change=","Enacted `"," | EmpireYields:"," | ChoiceNote:","Quote agrees",
            "Quote differs","`"+law.Choice+"`","`"+law.Id+"`"}.Any(k=>prefix.Contains(k,StringComparison.OrdinalIgnoreCase) ||
                suffix.Contains(k,StringComparison.OrdinalIgnoreCase)))return false;
        string? prior=null;
        foreach(var v in new[]{w.Before,w.After}){
            var m=v.P("Meta");
            if(v.P("Military").List("ActiveBattles").ToArray() is not [var b] || !UniqueKeys(b) ||
               b.S("BattleState")!="Confirmation" || b.P("IsFinished").ValueKind!=JsonValueKind.False ||
               b.At("ViewerTurn.OwnContenderVerified").ValueKind!=JsonValueKind.True ||
               b.At("ViewerTurn.BattleState").Value()!="Confirmation" || b.P("ViewerTurn").I("EmpireIndex")!=w.Seat)return false;
            int left=b.I("AttackerEmpireIndex"),right=b.I("DefenderEmpireIndex"),width=m.I("WorldWidth"),
                height=m.I("WorldHeight"),tile=b.I("BattleTileIndex"),majors=m.I("NumberOfMajorEmpires");
            string id=b.P("BattleGuid").Value();
            if(!PositiveId(id) || width<=0 || height<=0 || tile<0 || tile>=(long)width*height ||
               left<0 || right<0 || left==right || left>=majors || right>=majors || left!=w.Seat && right!=w.Seat)return false;
            string location=$"`battleId=\"{id}\"` @ ({tile%width},{tile/width})";
            string state=$"State=`Confirmation`, Attacker=E{left} ";
            string who=left==w.Seat?$"Attacker=E{left} (You) vs":$"Defender=E{right} (You)";
            if(!rows[0].StartsWith(Notice+location+" ("+state,StringComparison.Ordinal) ||
               !rows[1].StartsWith(Detail+location+" | "+state,StringComparison.Ordinal) ||
               !rows.Take(2).All(s=>s.Contains($" vs Defender=E{right} ",StringComparison.Ordinal) &&
                   s.Contains(who,StringComparison.Ordinal)))return false;
            string key=$"{id}/{tile}/{width}/{height}/{left}/{right}/{majors}";
            if(prior!=null && key!=prior)return false;
            prior=key;
        }
        return true;
    }

    // The game can append category progress to the verified order itself. Compare
    // every character to a reconstruction from this player's two public frames.
    // An arbitrary second line is never evidence for the enactment.
    static string? ReadCivicMain(ActionWitness w,J tool,string signed)
    {
        int at=signed.IndexOf('\n');
        if(at<0)return signed;
        if(w.Delivery!=null || tool.I("ProviderCallSequence")<=0 ||
           w.ExactReceiver<=tool.I("ProviderCallSequence") || !tool.At("Delivery.OrderText").Known() ||
           at==0 || signed.IndexOf('\n',at+1)>=0 || signed.Contains('\r') ||
           signed.Any(c=>c!='\n' && (char.IsControl(c)||c is '\u2028' or '\u2029')) ||
           signed[..at].Contains("[ERA STAR PROGRESS]",StringComparison.OrdinalIgnoreCase) ||
           !UniqueKeys(w.Before.P("EraAndCulture")) || !UniqueKeys(w.After.P("EraAndCulture")) ||
           ScopedProgress(w,false) is not {Length:>0} progress || signed[at..]!=progress)return null;
        return signed[..at];
    }

    static bool CheckedCivicReply(ActionWitness w,J tool,LawRecord law)
    {
        var proof=tool.P("Delivery");var tag=proof.P("OrderText");
        bool absent=tag.ValueKind==JsonValueKind.Undefined;
        // Keep the existing standalone receipt path for unframed exact matches.
        if(absent && w.Delivery==null && !w.Body.Contains("[ERA STAR PROGRESS]",StringComparison.OrdinalIgnoreCase) &&
           LawDelivery(w.Body,law) &&
           (!proof.Known() || VerifiedBody(proof,w.Body)==w.Body))return true;
        var old=w.Before.P("Meta");var next=w.After.P("Meta");var obs=tool.P("Observation");
        string id=tool.S("ToolCallId");
        bool Same(J meta,string side)=>meta.I("EmpireIndex")==w.Seat && meta.I("Turn")==w.T &&
            !meta.P("WorldSeed").Known() && proof.I(side+"Frame")==meta.I("SandboxFrame") &&
            obs.I(side+"Frame")==meta.I("SandboxFrame") && Stamp(proof,side+"CapturedAtUtc")==Stamp(meta,"CapturedAtUtc") &&
            proof.P(side+"Observation").D()==meta.P("SeatObservationSequence").D();
        if(w.Delivery!=null || !UniqueKeys(tool) || !UniqueKeys(w.Primary) || !SuccessfulOrder(w.Primary) ||
           w.Kind!="activate_civic" || w.Order!="OrderActivateCivic" || w.Primary.I("OutcomeKind")!=1 ||
           id=="" || id!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" || tool.I("ProviderCallSequence")<=0 ||
           tool.S("ToolName")!="enact_civic" || tool.I("EmpireIndex")!=w.Seat || tool.I("Turn")!=w.T ||
           tool.I("Round")!=w.Round || !tool.B("Succeeded") || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
           obs.I("EmpireIndex")!=w.Seat || obs.I("Turn")!=w.T || obs.S("GameId")!=old.S("GameId") ||
           obs.S("LoadId")!=old.S("LoadId") || obs.List("ActionIds").Select(j=>j.Value()).ToArray() is not [var link] ||
           link!=id || !Same(old,"Input") || !Same(next,"Returned") || !(Stamp(old,"CapturedAtUtc")<Stamp(next,"CapturedAtUtc")) ||
           proof.P("MovementAlert").Known() || VerifiedBody(proof,w.Body)!=w.Body)return false;
        string note=w.Primary.S("VerificationMessage");
        if(string.IsNullOrWhiteSpace(note) || note!=note.TrimEnd() || note.Contains('\r'))return false;
        string signed="SUCCESS: "+note;
        if(signed.Split("SUCCESS: ").Length!=2 || !absent && BoundOrderBody(w,tool)!=signed ||
           ReadCivicMain(w,tool,signed) is not {} core || !core.EndsWith($" | Selected choiceIndex={law.Index}, "+
            $"pre-order quote {Number(law.Quote)} Influence, balance {Number(law.Start)} -> {Number(law.End)}. Quote agrees with the net decrease.",StringComparison.Ordinal))return false;
        if(absent && w.Body!=core){
            int first=w.Body.IndexOf(core,StringComparison.Ordinal);
            if(first<=0 || first+core.Length>=w.Body.Length ||
               w.Body.IndexOf(core,first+1,StringComparison.Ordinal)>=0 ||
               !LegacyCivicAlerts(w,law,w.Body[..first],w.Body[(first+core.Length)..]))return false;
        }
        // Match every original fact on the authenticated execution message alone.
        return LawDelivery(core,law) || PlainCivicTitle(w,law) is {} printed && LawDelivery(core,printed);
    }
}
