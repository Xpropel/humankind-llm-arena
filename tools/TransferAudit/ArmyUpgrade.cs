using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Ground formations only. A selected quote plus equal net treasury change
    // does not prove individual debits. Type and strength come from the native
    // seat projection. The inner simulation supplies roster, HP, MP and cash.
    sealed record UpgradedArmy(string Id,string[] Selected,J Source,J Current,decimal Before,decimal After,int Scale);
    // The target list is optional. When present it is an ordered per-unit
    // assertion, even when two selected units request the same definition.
    static bool UpgradeIntent(J q,J p)
    {
        bool Fields(J obj,params string[] keys)=>obj.ValueKind==JsonValueKind.Object && UniqueKeys(obj) &&
            obj.EnumerateObject().Select(x=>x.Name).Order().SequenceEqual(keys.Order());
        bool named=Fields(q,"op","armyId","units","upgradeNames");
        if(!named && !Fields(q,"op","armyId","units") ||
            q.S("op")!="upgrade" || !Fields(p,"entityGuid","unitGuids","upgradeNames"))return false;
        string id=p.S("entityGuid");var ids=p.S("unitGuids").Split(',');var requested=p.S("upgradeNames").Split(',');
        if(!PositiveId(id) || !UniquePositive(ids) || ids.Contains(id) || ids.Length!=requested.Length ||
            q.P("armyId").Value()!=id || !q.S("units").Split(',',StringSplitOptions.TrimEntries).SequenceEqual(ids) ||
            requested.Any(n=>n.Length is 0 or >256 || !n.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_')))return false;
        return !named || q.P("upgradeNames").ValueKind==JsonValueKind.String &&
            q.S("upgradeNames").Split(',',StringSplitOptions.TrimEntries).SequenceEqual(requested,StringComparer.Ordinal);
    }

    static UpgradedArmy? ReadArmyUpgrade(ActionWitness w)
    {
        var t=w.Primary;var p=w.Parameters;
        if(w.Kind!="upgrade_units" || w.Order!="OrderUpgradeUnits" || t.S("ActionId")=="" ||
            t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || !SuccessfulOrder(t) || t.I("OutcomeKind")!=1 ||
            !UpgradeIntent(w.Args,p))return null;
        string id=p.S("entityGuid");var ids=p.S("unitGuids").Split(',');var requested=p.S("upgradeNames").Split(',');
        var a=w.Before.P("Meta");var b=w.After.P("Meta");int width=a.I("WorldWidth"),height=a.I("WorldHeight");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        if(w.T<1 || w.Seat<0 || w.Round<1 || scale<1 || width<1 || height<1 || (long)width*height>int.MaxValue ||
            a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame || a.I("SandboxFrame")>=w.Frame ||
            a.P("SeatObservationSequence").D() is not decimal seq || seq<1 || !(b.P("SeatObservationSequence").D()>seq) ||
            Stamp(a,"CapturedAtUtc") is not {} time || !(Stamp(b,"CapturedAtUtc")>time) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)))return null;
        J Actor(J v){
            var m=v.P("Meta");var military=v.P("Military");var money=v.P("Economy");
            if(!m.B("IsAlive") || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || m.P("WorldSeed").Known() ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || !HasRows(v,"UnavailableSections") ||
                v.List("UnavailableSections").Any() || !HasRows(military,"OwnArmies") || !HasRows(military,"OwnSquadrons") ||
                money.I("FixedPointScale")!=scale || NativeDecimal(money.P("MoneyStockRaw"),scale) is not decimal cash ||
                cash<0 || cash!=money.P("MoneyStockExact").D() || cash!=decimal.Round(cash,3))return default;
            var forces=military.List("OwnArmies").ToArray();var squadrons=military.List("OwnSquadrons");
            if(!UniquePositive(forces.Select(x=>x.P("ArmyGuid").Value())) ||
                !UniquePositive(forces.Concat(squadrons).SelectMany(x=>x.List("Units")).Select(u=>u.P("UnitGuid").Value())) ||
                squadrons.Any(s=>s.P("SquadronGuid").Value()==id || !HasRows(s,"Units")))return default;
            var x=forces.SingleOrDefault(r=>r.P("ArmyGuid").Value()==id);
            if(!KnownPosition(ArmyMark(x),width,height,w.Seat) || !x.P("OwnCondition").B("OwnRosterVerified") ||
                x.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False || x.S("State")!="Idle" ||
                !HasRows(x,"Units") || x.I("UnitsTotalCount")!=x.List("Units").Count() || x.I("UnitsTotalCount")<1)return default;
            return x;
        }
        var first=Actor(w.Before);var last=Actor(w.After);
        if(!first.Known() || !last.Known() || !first.B("HasUpgradeRightHere") || !ExactSite(first,last,width,height))return null;
        var old=first.List("Units").ToDictionary(u=>u.P("UnitGuid").Value());
        var now=last.List("Units").ToDictionary(u=>u.P("UnitGuid").Value());
        if(!old.Keys.Order().SequenceEqual(now.Keys.Order()) || ids.Any(k=>!old.ContainsKey(k)))return null;
        decimal quote=0;
        foreach(var (key,prior) in old){
            var current=now[key];int i=Array.IndexOf(ids,key);
            if(new[]{prior,current}.Any(u=>u.S("DefinitionName").Length is 0 or >256 ||
                !u.S("DefinitionName").All(z=>char.IsAsciiLetterOrDigit(z) || z=='_') ||
                u.P("HealthRatio").D() is not (>0 and <=1) || u.P("MovementRatioExact").D() is not (>=0 and <=1) ||
                u.P("CombatStrengthExact").D() is not (>=0 and <int.MaxValue)))return null;
            if(i<0){
                if(prior.S("DefinitionName")!=current.S("DefinitionName") ||
                    prior.P("CombatStrengthExact").D()!=current.P("CombatStrengthExact").D())return null;
                continue;
            }
            if(prior.S("DefinitionName")==current.S("DefinitionName") || prior.S("UpgradeDefinitionName")!=requested[i] ||
                current.S("DefinitionName")!=requested[i] || !prior.B("HasUpgrade") || !prior.B("CanUpgradeNow") ||
                !prior.B("UpgradeResourcesMet") || prior.P("UpgradeCostExact").D() is not decimal price ||
                price<0 || price>int.MaxValue || price*scale!=decimal.Truncate(price*scale))return null;
            quote+=price;
        }
        if(w.Before.At("Economy.MoneyStockExact").D() is not decimal from || w.After.At("Economy.MoneyStockExact").D() is not decimal to ||
            from-to!=quote || quote<=0 || quote>from)return null;
        return new(id,ids,first,last,from,to,scale);
    }
    static string UpgradeHeader(UpgradedArmy change){
        string Name(J army,string unit)=>army.List("Units").Single(z=>z.P("UnitGuid").Value()==unit).S("DefinitionName");
        var facts=change.Selected.Select(id=>$"{id} {Name(change.Source,id)} → {Name(change.Current,id)}");
        return $"SUCCESS: Army {change.Id}. Verified "+string.Join(", ",facts)+
            FormattableString.Invariant($". Treasury {change.Before:0.###} -> {change.After:0.###}.");
    }
    static bool UpgradeTool(ActionWitness w,J tool)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var d=tool.P("Delivery");var o=tool.P("Observation");
        bool Clock(J m,string label)=>d.I(label+"Frame")==m.I("SandboxFrame") && o.I(label+"Frame")==m.I("SandboxFrame") &&
            d.P(label+"Observation").D()==m.P("SeatObservationSequence").D() && Stamp(d,label+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") &&
            HasRows(o.P(label),"UnavailableSections") && !o.P(label).List("UnavailableSections").Any();
        string key=w.Primary.S("ActionId");
        return key!="" && tool.S("ToolName")=="army_upkeep" && tool.S("ToolCallId")==key && tool.S("ReceiptId")!="" &&
            tool.I("Turn")==w.T && tool.I("EmpireIndex")==w.Seat && tool.I("Round")==w.Round &&
            tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 && tool.B("Succeeded") &&
            tool.P("PendingVerification").ValueKind==JsonValueKind.False && tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() &&
            o.I("Turn")==w.T && o.I("EmpireIndex")==w.Seat && o.S("GameId")==a.S("GameId") && o.S("LoadId")==a.S("LoadId") &&
            o.List("ActionIds").Select(x=>x.Value()).ToArray() is [var action] && action==key &&
            Clock(a,"Input") && Clock(b,"Returned");
    }
    static bool UpgradeFeedback(ActionWitness w,UpgradedArmy u,J tool){
        if(w.Delivery!=null || VerifiedBody(tool.P("Delivery"),w.Body) is not {} exact)return false;
        var lines=ActionBody(exact,w.Before,w.After,w.Seat).Split('\n');
        if(lines.Length<2 || lines[0]!=UpgradeHeader(u) || lines[1]!="- **Updated this turn** Money="+Number(u.After))return false;
        // These are other public sections of the same bound result. They cannot
        // supply a missing member, an alternative balance or an extra outcome.
        string[] allowed={"- Buyout estimates F"+w.Frame+", each from "+Number(u.After)+" Money | ",
            "  - *Affected City Shifts vs previous observation "+(char)96+"[L2.4]"+(char)96+"*: ",
            "  - *Empire Macro Shift vs previous observation "+(char)96+"[L2.3]"+(char)96+"*: "};
        int prior=-1;
        foreach(var line in lines.Skip(2)){
            int k=Array.FindIndex(allowed,s=>line.StartsWith(s,StringComparison.Ordinal));
            if(k<=prior || line.Length==allowed[k].Length ||
                new[]{"SUCCESS:","ERROR","WARNING","upgrade","Treasury","Money=","Verified","Army ","payment",
                    "charged","refund","LandUnit_"}.Any(p=>line.Contains(p,StringComparison.OrdinalIgnoreCase)))return false;
            prior=k;
        }
        return true;
    }
    void CheckArmyUpgrade(ActionWitness w,J tool){
        var facts=ReadArmyUpgrade(w);bool valid=facts!=null && UpgradeTool(w,tool);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"upgrade_units.SelectedTypesAndNet","bound",valid?"bound":"",
            valid?null:"Unverified");
        if(!valid)return;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"upgrade_units.EachTypeAndBalances",
            "verified",UpgradeFeedback(w,facts!,tool)?"verified":"different",w.Delivery);
    }

    static TargetAssessment UpgradeTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows){
        if(rows.Count(k=>k.Stage=="GameEffect" && k.Key=="upgrade_units.SelectedTypesAndNet" && k.Status=="Match" &&
            k.Turn==w.T && k.Seat==w.Seat && k.Round==w.Round && k.Frame==w.Frame)!=1 ||
            ReadArmyUpgrade(w) is not {} u)return Unread("UnboundUpgradeSelection");
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=w.Before.P("Meta").I("WorldWidth") || a.Height!=w.Before.P("Meta").I("WorldHeight") ||
            a.Scale!=u.Scale || !(Stamp(a.Snapshot,"Utc")<Stamp(b.Snapshot,"BeganUtc")))return Unread("NoScopedUpgradeClocks");
        bool? Verify(SimulationWitness scope,J view,J group,decimal money){
            var snapshot=scope.Snapshot;var native=scope.Actual;var meta=view.P("Meta");
            if(snapshot.I("Revision")<0 || snapshot.I("DetailSchema")!=3 || snapshot.I("Frame")!=scope.Frame ||
                snapshot.I("Turn")!=w.T || snapshot.I("One")!=u.Scale || snapshot.I("Tiles")!=(long)scope.Width*scope.Height ||
                snapshot.S("Game")!=meta.S("GameId") || snapshot.S("Load")!=meta.S("LoadId") ||
                Stamp(snapshot,"BeganUtc") is not {} started || Stamp(snapshot,"Utc") is not {} finished || started>finished ||
                !(finished<=Stamp(meta,"CapturedAtUtc")) || snapshot.I("TravelReadback")!=1 || snapshot.I("EconomicReadback")!=1 ||
                native.I("TravelReadback")!=1 || native.I("EconomicReadback")!=1 ||
                snapshot.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var outer] ||
                outer.P("Simulation").ValueKind!=JsonValueKind.Object || !Digest(outer.P("Simulation").GetRawText()).Same(scope.NativeSha256) ||
                !Digest(native.GetRawText()).Same(scope.NativeSha256) || NativeDecimal(outer.P("MoneyStock"),u.Scale) is not decimal shown ||
                NativeDecimal(native.At("Balances.Money"),u.Scale) is not decimal ledger)return null;
            var army=Identified(native,"Armies",u.Id);var leg=Identified(native,"Travel",u.Id);var raw=Identified(outer,"OwnArmies",u.Id);
            if(!HasRows(army,"Units") || !HasRows(leg,"Units") || !HasRows(raw,"Members") || MissingTravelEndpoint(leg))return null;
            string[] own=group.List("Units").Select(z=>z.P("UnitGuid").Value()).Order().ToArray();
            if(money!=shown || money!=ledger || !ExactSite(army,group,scope.Width,scope.Height) ||
                !TravelStamp(leg,group,w.Seat,scope.Width,scope.Height) || raw.I("TileIndex")!=group.I("TileIndex") ||
                raw.S("State")!=group.S("State") || army.S("State")!=group.S("State") ||
                !own.SequenceEqual(army.List("Units").Select(q=>q.Value()).Order()) ||
                !own.SequenceEqual(leg.List("Units").Select(q=>q.P("Id").Value()).Order()) ||
                !own.SequenceEqual(raw.List("Members").Select(q=>q.P("Id").Value()).Order()))return false;
            foreach(var unit in group.List("Units")){
                string uid=unit.P("UnitGuid").Value();var member=Identified(raw,"Members",uid);var motion=Identified(leg,"Units",uid);
                if(member.S("Name")=="" || NativeDecimal(member.P("StrengthRaw"),u.Scale) is not decimal strength ||
                    NativeDecimal(member.P("MovementRaw"),u.Scale) is not decimal move ||
                    NativeDecimal(member.P("HealthRaw"),u.Scale) is not decimal health ||
                    NativeDecimal(motion.P("Health"),u.Scale) is not decimal hp ||
                    NativeDecimal(motion.P("Movement"),u.Scale) is not decimal mp)return null;
                if(member.S("Name")!=unit.S("DefinitionName") || strength!=unit.P("CombatStrengthExact").D() ||
                    hp!=health || mp!=move || unit.P("MovementRatioExact").D()!=mp || unit.P("HealthRatio").D()!=hp ||
                    native.List("Armies").SelectMany(z=>z.List("Units")).Count(k=>k.Value()==uid)!=1 ||
                    native.List("Travel").SelectMany(z=>z.List("Units")).Count(k=>k.P("Id").Value()==uid)!=1 ||
                    outer.List("OwnArmies").SelectMany(z=>z.List("Members")).Count(k=>k.P("Id").Value()==uid)!=1)return false;
            }
            return true;
        }
        bool? first=Verify(a,w.Before,u.Source,u.Before),last=Verify(b,w.After,u.Current,u.After);
        if(first==false || last==false)return Observed(false,"UpgradeProjectionOrNetConflict");
        if(first==null || last==null)return Unread("MissingUpgradeMemberOrBalance");
        return Observed(true,"ProjectedMemberTypesWithNativeRosterAndNet");
    }
}
