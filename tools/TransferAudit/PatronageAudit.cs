using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A change to the viewer's recurring investment is distinct from the
    // relationship tier, accrued patronage, standing and treaty masks.
    sealed record PatronSide(int Frame,int Money,int Influence,int MoneySince,int InfluenceSince,
        int Applied,int Score,decimal Accrued,decimal Share,decimal PersonalRate,decimal Cash,decimal Stock,
        decimal CashRate,decimal Rate,decimal Science,int Active,int Permission,decimal Low,decimal Medium,decimal High)
    {
        internal decimal? Commitment=>Influence switch{0=>0m,1=>Low,2=>Medium,3=>High,_=>null};
    }
    sealed record PatronChange(int Peer,int Width,int Height,int Scale,PatronSide A,PatronSide B);

    static bool PatronIncome(J e,string name,int scale,out decimal rate)
    {
        // Income may be negative. Do not pass it through the price reader.
        rate=0;
        if(scale<=0 || e.P(name+"Exact").D() is not decimal value ||
            value<=int.MinValue/(decimal)scale || value>=int.MaxValue/(decimal)scale ||
            value*scale!=decimal.Truncate(value*scale) || e.P(name).ValueKind!=JsonValueKind.Number ||
            !e.P(name).TryGetSingle(out var f) || f!=(float)value)return false;
        rate=value;return true;
    }

    static bool PatronArguments(J arg,J p,out int peer,bool appliedChange=false)
    {
        // An expired medium offer is not a completed change. Validate its separate shape.
        peer=arg.I("minorId");
        return peer>=0 && arg.ValueKind==JsonValueKind.Object && p.ValueKind==JsonValueKind.Object &&
            UniqueKeys(arg) && UniqueKeys(p) && arg.EnumerateObject().Count()==4 && p.EnumerateObject().Count()==3 &&
            p.S("minorEmpireIndex")==peer.ToString(CultureInfo.InvariantCulture) && arg.S("op")=="patronize" &&
            p.S("currency")=="Influence" && arg.S("currency")=="Influence" &&
            (p.S("investment")=="Medium" || appliedChange && p.S("investment") is "High" or "None") && arg.S("level")==p.S("investment");
    }

    static PatronChange? PatronViews(ActionWitness w)
    {
        var t=w.Primary;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(w.Kind!="patronize_minor" || w.Order!="OrderPatronizeMinorEmpire" || !SuccessfulOrder(t) ||
            t.S("ActionId")=="" || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || t.I("OutcomeKind")!=1 ||
            !PatronArguments(w.Args,w.Parameters,out int peer,true) || w.Seat<0 || w.T<=0 || w.Round<=0 ||
            a.I("NumberOfMajorEmpires")<=w.Seat || peer<a.I("NumberOfMajorEmpires") ||
            a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires") || width<=0 || height<=0 || scale<=0 ||
            (long)width*height>int.MaxValue || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame ||
            b.I("SandboxFrame")!=w.Frame || a.I("SeatObservationSequence")<1 ||
            a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)))return null;
        PatronSide? Side(J v){
            var m=v.P("Meta");var economy=v.P("Economy");var d=v.P("Diplomacy");
            if(m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height ||
                m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                d.List("KnownMinorFactions").Where(x=>x.I("MinorEmpireIndex")==peer).ToArray() is not [var r] ||
                !r.B("HasActiveViewerPatronage") || r.S("PatronizeFailures")!="None" ||
                !r.B("EnactedTreatiesKnown") || !HasRows(r,"EnactedTreaties") ||
                r.I("EnactedTreatiesCount")!=r.List("EnactedTreaties").Count() ||
                r.I("MoneyInvestmentLevel") is <0 or >3 ||
                r.I("MoneyInvestmentTurnBegin")<0 && !(r.I("MoneyInvestmentLevel")==0 &&
                    r.P("MoneyInvestmentTurnBegin").ValueKind==JsonValueKind.Null) ||
                r.I("MoneyInvestmentTurnBegin")>w.T || r.I("InfluenceInvestmentLevel") is <0 or >3 ||
                (r.I("InfluenceInvestmentLevel")==0 ? r.P("InfluenceInvestmentTurnBegin").ValueKind!=JsonValueKind.Null :
                    r.I("InfluenceInvestmentTurnBegin")<0 || r.I("InfluenceInvestmentTurnBegin")>w.T) ||
                r.I("PatronageLevelApplied")<0 || r.I("PatronageLevelForScore")<0 ||
                !Price39(r,"MyPatronageNet",out var rate) || !Price39(r,"MyPatronageStock",out var accrued) ||
                !Price39(r,"MyPatronageShare",out var share) || share>1 ||
                economy.I("FixedPointScale")!=scale || !Price39(economy,"InfluenceStock",out var stock) ||
                !PatronIncome(economy,"InfluenceNet",scale,out var inf) || !Price39(economy,"MoneyStock",out var cash) ||
                !PatronIncome(economy,"MoneyNet",scale,out var money) || !Price39(economy,"ResearchNet",out var science) ||
                NativeDecimal(economy.P("MoneyStockRaw"),scale)!=cash || NativeDecimal(economy.P("InfluenceStockRaw"),scale)!=stock)return null;
            int mask=MinorMask(r.List("EnactedTreaties").Select(x=>x.Value()),MinorNames);
            int permission=MinorPermissionOf(r.S("CurrentPermission"));
            if(mask<0 || permission<0 || (mask&1)==0 || (permission&32)==0)return null;
            var tiers=r.List("InvestmentTiers").ToArray();
            if(tiers.Length!=6)return null;
            decimal[] cost=new decimal[3];
            foreach(var currency in new[]{"Influence","Money"}){
                int index=0;
                foreach(var level in new[]{"Low","Medium","High"}){
                    if(tiers.Where(x=>x.S("Tier")==level && x.S("Currency")==currency).ToArray() is not [var row] ||
                        !Price39(row,"Cost",out var price) || !Price39(row,"PatronageGain",out var gain) ||
                        gain<=0 || price<=0 || r.P(level+currency+"PatronageCost").D()!=price)return null;
                    if(currency=="Influence")cost[index]=price;
                    index++;
                }
            }
            return new(m.I("SandboxFrame"),r.I("MoneyInvestmentLevel"),r.I("InfluenceInvestmentLevel"),
                r.I("MoneyInvestmentTurnBegin"),r.I("InfluenceInvestmentTurnBegin"),r.I("PatronageLevelApplied"),
                r.I("PatronageLevelForScore"),accrued,share,rate,cash,stock,money,inf,science,mask,permission,cost[0],cost[1],cost[2]);
        }
        if(Side(w.Before) is not {} l || Side(w.After) is not {} r ||
            l.InfluenceSince<0 || l.InfluenceSince>=w.T ||
            l.Money!=r.Money || l.MoneySince!=r.MoneySince || l.Applied!=r.Applied || l.Score!=r.Score ||
            l.Accrued!=r.Accrued || l.Share!=r.Share || l.Cash!=r.Cash || l.Stock!=r.Stock ||
            l.CashRate!=r.CashRate || l.Science!=r.Science || l.Active!=r.Active || l.Permission!=r.Permission ||
            l.Medium<=l.Low || l.High<=l.Medium || l.Low!=r.Low || l.Medium!=r.Medium || l.High!=r.High ||
            l.Commitment is not decimal oldPrice || r.Commitment is not decimal newPrice ||
            l.Rate-r.Rate!=newPrice-oldPrice)return null;
        if(w.Parameters.S("investment")=="None"){
            // Require an active earlier contribution. A null effective turn after a stop
            // has a different meaning from a missing field. No personal income can
            // remain in this tested profile when neither currency has a commitment.
            if(l.Influence<=0 || r.Influence!=0 || l.PersonalRate<=r.PersonalRate ||
               r.Money!=0 || r.PersonalRate!=0 || r.InfluenceSince!=-1)return null;
        }else if(l.Influence!=1 || r.Influence!=(w.Parameters.S("investment")=="High"?3:2) || r.InfluenceSince!=w.T ||
                 l.PersonalRate>=r.PersonalRate)return null;
        return new(peer,width,height,scale,l,r);
    }
    static bool PatronEcho(ActionWitness w,J tool){
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var d=tool.P("Delivery");var o=tool.P("Observation");
        bool Side(string label,J m)=>o.I(label+"Frame")==m.I("SandboxFrame") && d.I(label+"Frame")==m.I("SandboxFrame") &&
            d.I(label+"Observation")==m.I("SeatObservationSequence") && Stamp(d,label+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") &&
            HasRows(o.P(label),"UnavailableSections") && !o.P(label).List("UnavailableSections").Any();
        return tool.S("ToolName")=="minor_action" && tool.S("ToolCallId")==w.Primary.S("ActionId") &&
            tool.S("ReceiptId")!="" && tool.I("Turn")==w.T && tool.I("Round")==w.Round && tool.I("EmpireIndex")==w.Seat &&
            tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 && tool.B("Succeeded") &&
            tool.P("PendingVerification").ValueKind==JsonValueKind.False && tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() &&
            o.I("Turn")==w.T && o.I("EmpireIndex")==w.Seat && o.S("GameId")==a.S("GameId") && o.S("LoadId")==a.S("LoadId") &&
            o.List("ActionIds").Select(u=>u.Value()).ToArray() is [var id] && id==w.Primary.S("ActionId") &&
            Side("Input",a) && Side("Returned",b);
    }
    static string PatronSigned(decimal n)=>n.ToString("+0.0###########################;-0.0###########################;0.0",CultureInfo.InvariantCulture);
    static string PatronHeader(PatronChange c)=>
        $"SUCCESS: Patronage minorId={c.Peer} | Money L{c.A.Money} -> L{c.B.Money}, Influence L{c.A.Influence} -> L{c.B.Influence}, "+
        $"MyPatronageNet={PatronSigned(c.A.PersonalRate)} -> {PatronSigned(c.B.PersonalRate)}/t.";

    // A host alert can be prepended to the game result. Its table has different
    // clocks. Check the historical game fields separately. Never claim a death.
    static string? PatronRateLine(ActionWitness w,PatronChange c){
        if(c.A.Commitment is not decimal prior || c.B.Commitment is not decimal current ||
            c.A.Applied<0 || c.B.Applied<0 || c.A.Applied==int.MaxValue || c.B.Applied==int.MaxValue)return null;
        string state=c.B.Influence==0?"stopped":FormattableString.Invariant($"active from T{w.T}");
        return FormattableString.Invariant($" Influence investment {state}. Cost per turn {prior:G29} -> {current:G29}. Observed empire net {c.A.Rate:G29} -> {c.B.Rate:G29} per turn, stock {c.A.Stock:G29} -> {c.B.Stock:G29}. Applied patronage tier {c.A.Applied} -> {c.B.Applied}.");
    }
    string? PatronEnvelope(ActionWitness w,PatronChange c,string body){
        string expected=PatronHeader(c);
        if(PatronRateLine(w,c) is {Length:>0} rates && body.EndsWith(rates,StringComparison.Ordinal))
            expected+=rates;
        if(body==expected)return "CoreOnly";
        var lines=body.Replace("\r\n","\n").Split('\n');
        if(lines.Length is not (3 or 4) || lines[^2]!="" || lines[^1]!=expected)return null;
        var a=w.Before.P("Meta");
        bool Earlier(SimulationWitness s)=>s.Turn==w.T && s.Viewer==w.Seat && s.Frame<c.A.Frame && s.Frame>=0 &&
            s.Scale==c.Scale && s.Width==c.Width && s.Height==c.Height && s.Actual.I("Seat")==w.Seat &&
            s.Snapshot.I("Turn")==w.T && s.Snapshot.I("Frame")==s.Frame && s.Snapshot.I("One")==s.Scale &&
            s.Snapshot.S("Game")==a.S("GameId") && s.Snapshot.S("Load")==a.S("LoadId") &&
            PublishedAt(s.Actual.I("Frame"),s.Frame) && Digest(s.Actual.GetRawText()).Same(s.NativeSha256) &&
            Stamp(s.Snapshot,"Utc")<Stamp(a,"CapturedAtUtc") &&
            s.Snapshot.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is [var linked] &&
            linked.P("Simulation").Known() && Digest(linked.P("Simulation").GetRawText()).Same(s.NativeSha256);
        var prior=directByView.Values.Where(Earlier).OrderByDescending(s=>s.Frame).ThenByDescending(s=>s.Snapshot.I("Revision")).ToArray();
        if(prior.Length==0)return null;
        var prev=prior[0];var seat=prev.Snapshot.List("Seats").Single(x=>x.I("Seat")==w.Seat);
        var old=seat.List("OwnArmies").ToArray();
        var start=w.Before.P("Military").List("OwnArmies").ToArray();var end=w.After.P("Military").List("OwnArmies").ToArray();
        string[] Keys(J[] source,string key)=>source.Select(row=>row.P(key).Value()).Order().ToArray();
        var oldIds=Keys(old,"Id");var ids=Keys(start,"ArmyGuid");
        if(!UniquePositive(oldIds) || !UniquePositive(ids) || !ids.SequenceEqual(Keys(end,"ArmyGuid")) ||
            ids.Except(oldIds).Any() || oldIds.Except(ids).ToArray() is not [var removed])return null;
        var gone=Identified(seat,"OwnArmies",removed);int cell=gone.I("TileIndex");
        var previous=gone.List("Members").ToArray();
        if(cell<0 || cell>=(long)c.Width*c.Height || previous is not [var member] ||
            NativeDecimal(member.P("StrengthRaw"),c.Scale) is not decimal strength || strength<0 ||
            Identified(prev.Actual,"Armies",removed) is not {ValueKind:JsonValueKind.Object} army ||
            TileOf(army,prev)!=cell || army.List("Units").Select(z=>z.Value()).ToArray() is not [var moved] ||
            moved!=member.P("Id").Value())return null;
        var members=Keys(old.SelectMany(z=>z.List("Members")).ToArray(),"Id");
        if(!UniquePositive(members) || ids.Intersect(members).Any() || oldIds.Intersect(members).Any() ||
            old.Any(z=>!HasRows(z,"Members") || !z.List("Members").Any()) ||
            member.S("Name")=="" || a.S("BridgeVersion")!="0.6.20" ||
            a.P("WorldWrap").Value()!=w.After.P("Meta").P("WorldWrap").Value() ||
            a.P("WorldSeed").Known() || w.After.P("Meta").P("WorldSeed").Known() ||
            !HasRows(army,"Units") || !HasRows(gone,"Members"))return null;
        string? receiver=null;
        foreach(var set in new[]{start,end}){
            if(set.Any(o=>o.I("OwnerEmpireIndex")!=w.Seat || !o.P("OwnCondition").B("OwnRosterVerified") ||
                !HasRows(o,"Units") || o.I("UnitsTotalCount")<1 || o.I("UnitsTotalCount")!=o.List("Units").Count()) ||
                !members.SequenceEqual(Keys(set.SelectMany(z=>z.List("Units")).ToArray(),"UnitGuid")) ||
                set.Where(z=>z.List("Units").Any(y=>y.P("UnitGuid").Value()==moved)).ToArray() is not [var now])return null;
            string key=now.P("ArmyGuid").Value();
            if(now.List("Units").Where(y=>y.P("UnitGuid").Value()==moved).ToArray() is not [var retained] ||
                retained.S("DefinitionName")!=member.S("Name"))return null;
            if(receiver!=null && key!=receiver)return null;
            receiver=key;
        }
        decimal total=0;
        foreach(var current in end){
            if(current.P("CombatStrengthExact").D() is not decimal n || n<0 || n>int.MaxValue)return null;
            total+=n;
        }
        if(w.After.At("Economy.UnitCollectionUpkeepExact").D() is not decimal upkeep)return null;
        string expense=upkeep.ToString("0.0###########################",CultureInfo.InvariantCulture);
        string alert=$"- **[LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT]**: Army `{removed}` @ ({cell%c.Width},{cell/c.Width}) "+
            $"[Str=`{Number(strength)}`, Units=`1`] destroyed/removed mid-turn during simultaneous play! Live `OwnArmies={end.Length}` "+
            $"(`TotalStrength={Number(total)}`, `UnitUpkeep={expense}/t`). All HUD panels and map tools now reflect your live surviving roster.";
        string relocated=$"- **[OWN ARMY MEMBERS RELOCATED]** Former armyId={removed} is no longer listed. "+
            $"Your roster still shows unitId={moved} now in own armyId={receiver} (F{prev.Frame} -> F{c.A.Frame}).";
        bool retainedNotice=lines[0]==relocated;
        if(lines[0]!=alert && !retainedNotice)return null;
        // An obsolete loss notice can never be graded as a correct whole reply.
        // The current notice only states continued presence under a new army.
        if(lines.Length==3)return retainedNotice?"Retained":"LegacyLossNotice";
        foreach(var earlier in prior.Where(k=>retainedNotice?k.Frame==prev.Frame:k.Frame<prev.Frame)){
            if(earlier.Actual.I("EconomicReadback")!=1 ||
                NativeDecimal(earlier.Actual.At("Balances.EconomyRate"),c.Scale) is not decimal money ||
                NativeDecimal(earlier.Actual.At("Balances.ResearchRate"),c.Scale) is not decimal science ||
                money==c.B.CashRate || science==c.B.Science)continue;
            string macro="  - *Empire Macro Shift vs previous observation `[L2.3]`*: "+
                $"MoneyNet `{PatronSigned(money)}->{PatronSigned(c.B.CashRate)}/t`, SciNet `{PatronSigned(science)}->{PatronSigned(c.B.Science)}/t`";
            if(lines[1]==macro)return retainedNotice?"Retained":"LegacyLossNotice";
        }
        return null;
    }
    void CheckPatronage(ActionWitness w,J tool){
        var x=PatronViews(w);bool valid=x!=null && PatronEcho(w,tool);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Patronage.InvestmentAndRates","observed",valid?"observed":"",
            valid?null:"Unverified");
        if(!valid)return;
        var body=w.Delivery==null?VerifiedBody(tool.P("Delivery"),w.Body):null;
        string? classification=body==null?null:PatronEnvelope(w,x!,body);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Patronage.TwoTiersAndNet","exact",
            classification!=null?"exact":"different",w.Delivery);
        if(classification!=null && body!=null && PatronRateLine(w,x!) is {Length:>0} suffix && body.EndsWith(suffix,StringComparison.Ordinal))
            CheckValue("PatronageContext",w.T,w.Seat,w.Round,w.Frame,"RecurringAndObserved","exact","exact");
        if(classification is "LegacyLossNotice" or "Retained"){
            bool retained=classification=="Retained";
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Patronage.AttachedMembership","retained",
                retained?"retained":"loss-warning",retained?null:"LegacyLossNotice");
            CheckValue("PatronageHostContext",w.T,w.Seat,w.Round,w.Frame,"PreviousFormationMemberRetained","separate",
                "separate",classification);
        }
    }

    static TargetAssessment PatronTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] proof)
    {
        if(PatronViews(w) is not {} c ||
            proof.Count(x=>x.Stage=="GameEffect" && x.Key=="Patronage.InvestmentAndRates" && x.Status=="Match" &&
                x.Turn==w.T && x.Seat==w.Seat && x.Frame==w.Frame && x.Round==w.Round)!=1 ||
            !WitnessPair(a,b,w.T,w.Seat,c.A.Frame,c.B.Frame) || a.Width!=c.Width || a.Height!=c.Height ||
            a.Scale!=c.Scale || !(Stamp(a.Snapshot,"Utc")<Stamp(b.Snapshot,"BeganUtc")))return Unread("NoScopedPatronage");
        bool? Side(SimulationWitness witness,J view,PatronSide claim){
            var raw=witness.Snapshot;var sim=witness.Actual;var meta=view.P("Meta");
            if(raw.I("Turn")!=w.T || raw.I("Frame")!=witness.Frame || raw.I("Revision")<0 || raw.I("DetailSchema")!=3 ||
                raw.I("Tiles")!=c.Width*c.Height || raw.I("One")!=c.Scale || raw.S("Game")!=meta.S("GameId") ||
                raw.S("Load")!=meta.S("LoadId") || raw.I("MinorTreatyReadback")!=1 || sim.I("MinorTreatyReadback")!=1 ||
                raw.I("EconomicReadback")!=1 || sim.I("EconomicReadback")!=1 ||
                Stamp(raw,"BeganUtc") is not {} begin || Stamp(raw,"Utc") is not {} end || begin>end ||
                !(end<=Stamp(meta,"CapturedAtUtc")) || raw.List("Seats").Where(s=>s.I("Seat")==w.Seat).ToArray() is not [var self] ||
                !self.P("Simulation").Known() || !Digest(self.P("Simulation").GetRawText()).Same(witness.NativeSha256) ||
                !Digest(sim.GetRawText()).Same(witness.NativeSha256))return null;
            var masks=sim.P("MinorTreaties");
            if(masks.I("Viewer")!=w.Seat || masks.List("Relations").Where(d=>d.I("Minor")==c.Peer).ToArray() is not [var relation] ||
                relation.I("Viewer")!=w.Seat || relation.I("ActiveMask") is <0 or >511 ||
                relation.I("PermissionMask") is <0 or >511)return null;
            if(relation.I("ActiveMask")!=claim.Active || relation.I("PermissionMask")!=claim.Permission)return false;
            foreach(var (name,field,value) in new[]{("MoneyStock","Money",claim.Cash),("InfluenceStock","Influence",claim.Stock),
                ("MoneyNet","EconomyRate",claim.CashRate),("InfluenceNet","InfluenceRate",claim.Rate),
                ("ResearchNet","ResearchRate",claim.Science)}){
                if(NativeDecimal(self.P(name),c.Scale) is not decimal shown ||
                    NativeDecimal(sim.P("Balances").P(field),c.Scale) is not decimal native)return null;
                if(shown!=value || native!=value)return false;
            }
            return true;
        }
        bool? first=Side(a,w.Before,c.A),last=Side(b,w.After,c.B);
        if(first==false || last==false)return Observed(false,"PatronageRateWalletOrMaskConflict");
        if(first==null || last==null)return Unread("MissingPatronageContext");
        return new("ContextOnly","WalletRatesAndTreatyMasksWithoutInvestmentTier");
    }

    // Count these attempts separately. Nothing is added to posted, applied
    // or direct-success numerators. The next actual tool receipt is required.
    void CheckPatronExpiry(J order,J tool,J ticket,string body,string? delivery){
        int t=order.I("Turn"),s=order.I("EmpireIndex"),r=order.I("Round");
        var d=tool.P("Delivery");var o=tool.P("Observation");
        bool NoPost(J z)=>z.S("OrderResponse")=="DispatchExpired" && z.P("OrderType").ValueKind==JsonValueKind.String &&
            z.S("OrderType")=="" && z.P("Succeeded").ValueKind==JsonValueKind.False && z.P("IsTimeout").ValueKind==JsonValueKind.False &&
            z.P("PostOrderResponse").ValueKind==JsonValueKind.Null && z.P("PostOrderResponseValue").ValueKind==JsonValueKind.Null &&
            z.S("ActionType")=="patronize_minor" && z.S("ActionId")!="" && z.S("ActionId")==tool.S("ToolCallId");
        bool valid=t>0 && s>=0 && r>0 && ticket.I("OutcomeKind")==0 && NoPost(ticket) && NoPost(order) &&
            !Dispatched(order) && !Preflight(order) && order.S("Outcome")=="Rejected" && order.S("ReceiptId")!="" &&
            order.S("ReceiptId")==tool.S("ReceiptId") && tool.S("ToolName")=="minor_action" && tool.I("Turn")==t &&
            tool.I("EmpireIndex")==s && tool.I("Round")==r && tool.S("ErrorCode")=="DispatchExpired" &&
            tool.P("PendingVerification").ValueKind==JsonValueKind.False && tool.P("Succeeded").ValueKind==JsonValueKind.False &&
            tool.I("OrderRows")==1 && tool.I("VerifiedActions")==0 &&
            o.I("Turn")==t && o.I("EmpireIndex")==s && o.I("InputFrame")==d.I("InputFrame") &&
            o.I("ReturnedFrame")==d.I("ReturnedFrame") && d.I("InputFrame")>=0 && d.I("ReturnedFrame")>d.I("InputFrame") &&
            d.I("InputObservation")>0 && d.I("ReturnedObservation")>d.I("InputObservation") &&
            Stamp(d,"ReturnedCapturedAtUtc")>Stamp(d,"InputCapturedAtUtc") &&
            PatronArguments(Parse(tool.S("ArgumentsJson")),order.P("Parameters"),out int peer) && peer!=s;
        CheckValue("PatronageNoPost",t,s,r,d.I("InputFrame"),"ExpiredBeforeSubmission","bound",valid?"bound":"different");
        if(!valid)return;
        bool matched=delivery==null && VerifiedBody(d,body)==
            "ERROR [DispatchExpired] DispatchExpired. No order sent. Refresh the relevant player panel before deciding.";
        CheckValue("PatronageNoPost",t,s,r,d.I("InputFrame"),"ExpiredReceipt","exact",matched?"exact":"different",delivery);
    }
}
