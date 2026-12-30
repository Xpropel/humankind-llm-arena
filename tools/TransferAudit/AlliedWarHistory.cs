using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A trace across recorded snapshots, not continuous observation between them.
    // Never modifies the two independent endpoint results.
    sealed record WarTrail(int FiledRound,int FiledFrame,int BeforeWithdrawal,int Views,int Frames);
    sealed record OpenWarIdentity(int Turn,int Seat,int Phase,int Round,int Seq,int Frame,
        string Game,string Load,string Empire,string Signature,string Hash,int Since,int Peer);
    readonly List<OpenWarIdentity> openedTerms=[];

    static OpenWarIdentity? WarIdentity(ActionWitness w,J index,WarClaim term,J active){
        var m=active.P("Meta");
        if(index.I("Seq")<=0 || index.S("Sha256").Length!=64 || !index.S("Sha256").All(char.IsAsciiHexDigit) ||
           index.I("Turn")!=w.T || index.I("Seat")!=w.Seat || index.I("SandboxFrame")!=m.I("SandboxFrame") ||
           index.S("ActionId")!=w.Primary.S("ActionId") ||
           index.S("Stage")!=(term.Opening?"post_settle":"pre_action"))return null;
        return new(w.T,w.Seat,w.Phase,w.Round,index.I("Seq"),index.I("SandboxFrame"),m.S("GameId"),m.S("LoadId"),
            m.P("EmpireGuid").Value(),term.Signature,index.S("Sha256"),term.Since,term.Term.Target);
    }

    static WarTrail? TraceAlliedTerm(OpenWarIdentity first,OpenWarIdentity last,J[] rows,Func<J,J> decode)
    {
        if(first.Turn!=last.Turn || first.Seat!=last.Seat || first.Phase!=last.Phase || first.Round>=last.Round ||
           first.Frame>=last.Frame || first.Seq>=last.Seq || first.Signature!=last.Signature ||
           first.Game!=last.Game || first.Load!=last.Load || first.Empire!=last.Empire ||
           first.Peer!=last.Peer || first.Since!=last.Since || rows.Length is <2 or >64 ||
           rows[0].I("Seq")!=first.Seq || rows[^1].I("Seq")!=last.Seq ||
           !first.Hash.Same(rows[0].S("Sha256")) || !last.Hash.Same(rows[^1].S("Sha256")))return null;
        int frame=-1,obs=0,seq=-1,n=0;string previous="";DateTimeOffset stamp=default;
        foreach(var row in rows){
            string hash=row.S("Sha256");
            if(row.I("Turn")!=first.Turn || row.I("Seat")!=first.Seat || row.I("Seq")<=seq ||
               hash.Length!=64 || !hash.All(char.IsAsciiHexDigit) ||
               row.I("SandboxFrame")<first.Frame || row.I("SandboxFrame")>last.Frame)return null;
            var view=decode(row);var m=view.P("Meta");var d=view.P("Diplomacy");
            var peer=Peer(view,first.Seat,first.Peer);
            int current=m.I("SandboxFrame"),o=m.I("SeatObservationSequence");
            if(current!=row.I("SandboxFrame") || current<frame || o<obs || o<=0 ||
               Stamp(m,"CapturedAtUtc") is not {} when || when<stamp ||
               o==obs && (!previous.Same(hash) || when!=stamp || current!=frame) ||
               m.S("GameId")!=first.Game || m.S("LoadId")!=first.Load || !m.B("IsAlive") ||
               m.P("EmpireGuid").Value()!=first.Empire || m.I("EmpireIndex")!=first.Seat || m.I("Turn")!=first.Turn ||
               m.P("WorldSeed").Known() || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               d.I("GrievanceViewerEmpireIndex")!=first.Seat || !peer.B("IsFullyKnown") ||
               peer.S("DiplomaticState")!="Alliance" || peer.I("TurnWhenStateBegun")!=first.Since ||
               peer.At("Conflict.CrisisStatus").Value()!="OnGoing" || !peer.P("Conflict").B("DemandSourcesRead") ||
               d.List("Demands").ToArray() is not [var term] ||
               d.List("Grievances").Where(g=>g.I("LinkedDemandIndex")==term.I("Index")).ToArray() is not [var g] ||
               d.List("Grievances").Count(x=>x.I("Index")==g.I("Index"))!=1 ||
               Digest(g.GetRawText()+"\n"+term.GetRawText())!=first.Signature)return null;
            if(frame!=current)n++;
            frame=current;obs=o;stamp=when;seq=row.I("Seq");previous=hash;
        }
        return n>=2 && frame==last.Frame?new(first.Round,first.Frame,last.Frame,rows.Length,n):null;
    }

    TargetAssessment LinkOwnAlliedTerm(ActionWitness w,J pre,J post,TargetAssessment result)
    {
        if(result is not {State:"Match",OwnAlliedTerm:{} fact} || ReadWarClaim(w) is not {} term ||
           WarIdentity(w,term.Opening?post:pre,term,term.Opening?w.After:w.Before) is not {} current)return result;
        if(term.Opening){openedTerms.Add(current);return result;}
        if(openedTerms.Where(o=>o.Turn==w.T && o.Seat==w.Seat && o.Signature==term.Signature)
            .Take(2).ToArray() is not [var first])return result;
        var idx=views.Where(i=>i.I("Seat")==w.Seat && i.I("Turn")==w.T && i.I("Seq")>=first.Seq &&
            i.I("Seq")<=current.Seq).OrderBy(i=>i.I("Seq")).Take(65).ToArray();
        J Read(J i)=>DecodeVerifiedView(i.S("RelativePath"),w.T,w.Seat,i.I("SandboxFrame"),i.S("Sha256"),false);
        var trail=TraceAlliedTerm(first,current,idx,Read);
        return trail==null?result:result with{OwnAlliedTerm=fact with{EarlierFiling=trail}};
    }
}
