using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // A balance pair does not identify an investor action, its target or its recipient.
    // This annotation never participates in target, delivery or feedback scoring.
    sealed record InvestmentEconomy(int RevisionBefore,int RevisionAfter,decimal NetMoney,decimal NetInfluence)
    {
        public bool DiagnosticOnly=>true;
        public string Observation=>"OwnBalancesAgreeWithVisibleQuote";
        public string Target=>"NoIndependentDepositRecord";
    }

    InvestmentEconomy? OwnInvestmentReading(ActionWitness w,J row,J tool,J pre,J post,
        SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        bool Index(J i,string stage,int frame)=>UniqueKeys(i) && i.S("Stage")==stage && i.S("ToolName")=="use_affinity" &&
            i.S("ActionType")==w.Kind && i.S("ActionId")==row.S("ActionId") && i.I("Seat")==w.Seat && i.I("Turn")==w.T &&
            i.I("SandboxFrame")==frame && i.S("Sha256").Length==64 && i.S("Sha256").All(char.IsAsciiHexDigit);
        bool Linked(string step,string key,int frame,string expected)=>rows.Where(x=>x.Stage==step && x.Key==key).Take(2)
            .ToArray() is [var hit] && hit==new Check(step,w.T,w.Seat,w.Round,frame,key,"Match",expected,expected);
        if(!Index(pre,"pre_action",a.Frame) || !Index(post,"post_settle",b.Frame) ||
            pre.I("Seq")<0 || pre.I("Seq")>=post.I("Seq") || pre.S("Sha256").Same(post.S("Sha256")) ||
            !Linked("OrderReceipt",w.Kind,-1,"1") || !Linked("ActionFrames",w.Kind,w.Frame,"pair") ||
            !Linked("ExecutionPair",w.Kind,w.Frame,"1") || !Linked("OrderReceipt",w.Kind+".Execution",w.Frame,"1") ||
            rows.Count(x=>x.Stage=="GameEffect")!=1 ||
            !Linked("GameEffect","PowerInvestor.VisibleInvestmentAndOwnBalances",w.Frame,"bound") ||
            MerchantReadings(w,row,tool,0,1) is not {} pair ||
            !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            Stamp(w.Before.P("Meta"),"CapturedAtUtc") is not {} first || a.Scale!=1000 ||
            a.Snapshot.I("Process")<=0 || string.IsNullOrWhiteSpace(a.Snapshot.S("Token")))return null;

        // Use the usual as-of selection. An earlier, contradictory same-frame own
        // balance cannot be discarded to make an interval look consistent.
        bool Bound(SimulationWitness s,J view,MerchantPoint point,DateTimeOffset? previous){
            var m=view.P("Meta");int r=s.Snapshot.I("Revision"),tile=point.Tile;
            if(s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") ||
                view.P("Economy").I("FixedPointScale")!=s.Scale || tile<0 || tile>=(long)s.Width*s.Height ||
                Stamp(m,"CapturedAtUtc") is not {} capture || !revisions.TryGetValue((w.T,s.Frame),out var group) ||
                r<0 || r>=group.Count || RevisionFor(group,capture)!=r || !group[r].Equals(s.Snapshot) ||
                Digest(s.Actual.GetRawText())!=s.NativeSha256)return false;
            for(int i=0;i<=r;i++){
                var q=group[i];
                if(q.I("Version")!=1 || EconomyVersion(q)!=1 || q.I("Revision")!=i || q.I("One")!=s.Scale ||
                    q.I("Turn")!=w.T || q.I("Frame")!=s.Frame || q.I("Tiles")!=(long)s.Width*s.Height ||
                    q.I("Process")!=a.Snapshot.I("Process") || q.S("Token")!=a.Snapshot.S("Token") ||
                    q.S("Game")!=m.S("GameId") || q.S("Load")!=m.S("LoadId") ||
                    Stamp(q,"BeganUtc") is not {} began || Stamp(q,"Utc") is not {} end ||
                    began>end || end>capture || previous.HasValue && began<=previous.Value ||
                    q.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var own] ||
                    !own.B("IsAlive") || !UniqueKeys(own) || NativeDecimal(own.P("MoneyStock"),s.Scale)!=point.Money ||
                    NativeDecimal(own.P("InfluenceStock"),s.Scale)!=point.Influence)return false;
                var sim=own.P("Simulation");
                if(sim.I("Seat")!=w.Seat || !PublishedAt(sim.I("Frame"),s.Frame) || sim.I("EconomicReadback")!=1 ||
                    i==r && Digest(sim.GetRawText())!=s.NativeSha256 ||
                    NativeDecimal(sim.At("Balances.Money"),s.Scale)!=point.Money ||
                    NativeDecimal(sim.At("Balances.Influence"),s.Scale)!=point.Influence)return false;
                foreach(string channel in new[]{"ExploredMask","VisibleMask"})
                    if(own.P(channel).ValueKind!=JsonValueKind.String || !own.P(channel).TryGetBytesFromBase64(out var mask) ||
                        mask.Length!=((long)s.Width*s.Height+7)/8 || (mask[tile>>3]&(1<<(tile&7)))==0)return false;
                previous=end;
            }
            return true;
        }
        if(!Bound(a,w.Before,pair.A,null) || !Bound(b,w.After,pair.B,first))return null;
        decimal? Change(string key)=>NativeDecimal(b.Actual.At("Balances."+key),b.Scale)-
            NativeDecimal(a.Actual.At("Balances."+key),a.Scale);
        return Change("Money") is decimal money && Change("Influence") is decimal influence
            ?new(a.Snapshot.I("Revision"),b.Snapshot.I("Revision"),money,influence):null;
    }
}
