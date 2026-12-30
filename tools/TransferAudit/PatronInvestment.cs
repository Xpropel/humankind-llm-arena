using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Invoked ONLY after the existing player and independent wallet/mask gates.
    // This protocol additionally reads the viewer's own investment levels and
    // effective turns. It carries no personal patronage yield or payment event.
    TargetAssessment WithPatronInvestment(ActionWitness w,SimulationWitness a,SimulationWitness b,TargetAssessment prior)
    {
        if(w.Kind!="patronize_minor" || w.Order!="OrderPatronizeMinorEmpire" ||
            prior is not {State:"ContextOnly",Evidence:"WalletRatesAndTreatyMasksWithoutInvestmentTier"})return prior;
        static J Link(SimulationWitness x)=>x.Actual.P("MinorTreaties");
        static bool Legacy(J box)=>box.P("PatronageReadback").ValueKind==JsonValueKind.Undefined &&
            box.List("Relations").All(r=>r.P("Patronage").ValueKind==JsonValueKind.Undefined);
        // Never reinterpret archived v1 treaty masks as investment observations.
        if(Legacy(Link(a)) || Legacy(Link(b)))return prior;
        if(PatronViews(w) is not {} c || !WitnessPair(a,b,w.T,w.Seat,c.A.Frame,c.B.Frame) ||
            w.Seat is <0 or >3 || w.Before.P("Meta").I("NumberOfMajorEmpires")!=4 ||
            a.Width!=c.Width || a.Height!=c.Height || a.Scale!=c.Scale || c.Scale<=0 ||
            w.Before.At("Meta.WorldWrap").ValueKind!=w.After.At("Meta.WorldWrap").ValueKind ||
            w.Before.At("Meta.WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            Stamp(w.Before.P("Meta"),"CapturedAtUtc") is not {} issuedView ||
            !(Stamp(b.Snapshot,"BeganUtc")>issuedView))return Unread("PatronInvestmentWindow");

        // Reject a stale or overlapping same-frame replacement even if the older
        // revision agrees with the player view. Never search neighboring frames.
        bool Selected(SimulationWitness shot,J view){
            var m=view.P("Meta");var h=shot.Snapshot;var raw=shot.Actual;
            if(!revisions.TryGetValue((w.T,shot.Frame),out var set) || h.I("Revision")<0 ||
                RevisionFor(set,Stamp(m,"CapturedAtUtc"))!=h.I("Revision") ||
                h.GetRawText()!=set[h.I("Revision")].GetRawText() || h.I("Turn")!=w.T || h.I("Frame")!=shot.Frame ||
                h.I("One")!=c.Scale || h.I("Tiles")!=(long)c.Width*c.Height || h.I("DetailSchema")!=3 ||
                h.S("Game")!=m.S("GameId") || h.S("Load")!=m.S("LoadId") || m.I("SandboxFrame")!=shot.Frame ||
                h.I("MinorTreatyReadback")!=1 || raw.I("MinorTreatyReadback")!=1 ||
                !PublishedAt(raw.I("Frame"),shot.Frame) || raw.I("Seat")!=w.Seat ||
                h.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var own] ||
                !own.B("IsAlive") || !own.P("Simulation").Known() ||
                !Digest(own.P("Simulation").GetRawText()).Same(shot.NativeSha256) ||
                !Digest(raw.GetRawText()).Same(shot.NativeSha256) || !UniqueKeys(Link(shot)))return false;
            return true;
        }
        if(!Selected(a,w.Before) || !Selected(b,w.After))return Unread("PatronInvestmentRevision");

        static bool Exact(J x,params string[] fields)=>x.ValueKind==JsonValueKind.Object &&
            x.EnumerateObject().Select(p=>p.Name).Order().SequenceEqual(fields.Order());
        static bool Optional(J x,string name,int max)=>x.P(name).ValueKind==JsonValueKind.Null ||
            x.I(name)>=0 && x.I(name)<=max;
        bool Quantized(decimal n)=>n>=0 && n<=(decimal)int.MaxValue/c.Scale && n*c.Scale==decimal.Truncate(n*c.Scale);
        bool Prices(PatronSide p)=>new[]{p.Low,p.Medium,p.High,p.PersonalRate,p.Accrued}.All(Quantized) &&
            p.Medium>p.Low && p.Applied>=0 && p.Applied<int.MaxValue;
        if(!Prices(c.A) || !Prices(c.B) || c.B.InfluenceSince!=(c.B.Influence==0?-1:w.T) || c.A.InfluenceSince<0 ||
            c.A.InfluenceSince>=w.T || c.A.MoneySince!=c.B.MoneySince ||
            c.A.Rate-c.B.Rate!=c.B.Commitment-c.A.Commitment || c.A.Stock!=c.B.Stock || c.A.Cash!=c.B.Cash)
            return Unread("PatronInvestmentAmounts");

        // Null means a direct fact is missing. False means an independently
        // published, comparable value contradicts the player projection.
        bool? Compare(SimulationWitness shot,PatronSide printed){
            J box=Link(shot);
            if(!Exact(box,"Viewer","Relations","PatronageReadback") || box.I("Viewer")!=w.Seat ||
                box.I("PatronageReadback")!=1 || !HasRows(box,"Relations"))return null;
            var ids=new HashSet<int>();J selected=default;
            foreach(J row in box.List("Relations")){
                int peer=row.I("Minor");
                if(!Exact(row,"Viewer","Minor","ActiveMask","PermissionMask","Patronage") ||
                    row.I("Viewer")!=w.Seat || peer<4 || !ids.Add(peer) || row.I("ActiveMask") is <0 or >511 ||
                    row.I("PermissionMask") is <0 or >511)return null;
                var z=row.P("Patronage");
                if(z.ValueKind==JsonValueKind.Null)continue;
                if(!Exact(z,"MoneyInvestmentLevel","InfluenceInvestmentLevel","MoneyInvestmentTurnBegin",
                    "InfluenceInvestmentTurnBegin","PatronageLevelApplied") ||
                    z.I("MoneyInvestmentLevel") is <0 or >3 || z.I("InfluenceInvestmentLevel") is <0 or >3 ||
                    !Optional(z,"MoneyInvestmentTurnBegin",w.T) || !Optional(z,"InfluenceInvestmentTurnBegin",w.T) ||
                    !Optional(z,"PatronageLevelApplied",int.MaxValue-1))return null;
                if(peer==c.Peer)selected=z;
            }
            if(!selected.Known() || (printed.Influence==0 ?
                selected.P("InfluenceInvestmentTurnBegin").ValueKind!=JsonValueKind.Null :
                selected.I("InfluenceInvestmentTurnBegin")<0) ||
                selected.I("PatronageLevelApplied")<0)return null;
            int moneySince=selected.I("MoneyInvestmentTurnBegin");
            if(moneySince<0 && (printed.Money!=0 || printed.MoneySince>=0))return null;
            return selected.I("MoneyInvestmentLevel")==printed.Money &&
                selected.I("InfluenceInvestmentLevel")==printed.Influence &&
                moneySince==printed.MoneySince && selected.I("InfluenceInvestmentTurnBegin")==printed.InfluenceSince &&
                selected.I("PatronageLevelApplied")==printed.Applied;
        }
        bool? left=Compare(a,c.A),right=Compare(b,c.B);
        if(left==false || right==false)return Observed(false,"PatronInvestmentTierOrTurnConflict");
        if(left==null || right==null)return prior;
        return Observed(true,c.B.Influence==0?"OwnInfluenceStoppedNoStartAndEmpireNet":"OwnInfluenceInvestmentTierEffectiveTurnAndEmpireNet");
    }
}
