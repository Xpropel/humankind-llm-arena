using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// The short name on the proposal is a category. Resolve a level only from
// the viewer's own pending offer and the engine's preview of signing it.
public sealed record PendingAgreementLevel(int Viewer,int Peer,int Turn,int Frame,string Category,
    string Current,string Offered,string Status,int Proposed,string OfferId)
{
    static readonly string[] Tracks=["Military","Economical","Cultural","Information"];
    public static bool IsCategory(string? name)=>name!=null && Tracks.Contains(name,StringComparer.Ordinal);

    static bool Valid(string? value)=>value is {Length:>0 and <=70} && value is not ("Unknown" or "Count" or "None")
        && char.IsAsciiLetter(value[0]) && value.All(x=>char.IsAsciiLetterOrDigit(x) || x=='_');

    // Only check known adjacent transitions. The engine preview still has to
    // agree on all four levels. New or modded tracks require an explicit choice.
    static string[] Levels(string state,string track)=>(state,track) switch{
            ("Peace","Military")=>["Skirmish","NonAggression"],
            ("Peace","Economical")=>["ForbidNewTrade","LuxuryTrade","AllResourceTrade"],
            ("Peace","Information")=>["ShareCapitalPosition","ShareMaps"],
            ("Peace","Cultural")=>["ClosedBorder","OpenBorder"],
            ("Alliance","Military")=>["JoinBattle","AllowHealingAndUpgrade","ShareStealthOperation"],
            ("Alliance","Economical")=>["CheapTrade","FreeTrade"],
            ("Alliance","Information")=>["ShareVision","ScientificAgreement"],
            ("Alliance","Cultural")=>["EnterCity","CulturalAgreement"],
            _=>[]};
    static bool Adjacent(string state,string track,string current,string next,string max)
    {
        var levels=Levels(state,track);
        int i=Array.IndexOf(levels,current);
        return i>=0 && i+1<levels.Length && levels[i+1]==next && Array.IndexOf(levels,max)>i;
    }

    // A legacy response can lack the upgrade preview. Only the direction of
    // a known track is checked here. This cannot prove who signed a proposal.
    public static bool LegacyUpgrade(MajorDiplomaticRelationDto from,MajorDiplomaticRelationDto to,string track)
    {
        if(from.DiplomaticState!=to.DiplomaticState || from.CurrentLevels==null || to.CurrentLevels==null)return false;
        string prior=from.CurrentLevels.Level(track),now=to.CurrentLevels.Level(track);
        if(from.MaximumLevels is {} cap)return Adjacent(from.DiplomaticState,track,prior,now,cap.Level(track));
        var levels=Levels(from.DiplomaticState,track);
        int i=Array.IndexOf(levels,prior);
        return i>=0 && i+1<levels.Length && levels[i+1]==now;
    }

    static bool SameSet(string? text,IReadOnlyList<string> items)
    {
        if(string.IsNullOrEmpty(text) || text.Length>640 || text.Any(char.IsControl))return false;
        if(text[0]=='\'' && text.Length>=2 && text[^1]=='\'')text=text[1..^1];
        var values=text.Split(',',StringSplitOptions.TrimEntries);
        return values.Length==items.Count && values.Distinct(StringComparer.Ordinal).Count()==values.Length &&
            items.All(Valid) && new HashSet<string>(items,StringComparer.Ordinal).SetEquals(values);
    }

    public static PendingAgreementLevel? Read(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r)
    {
        if(v?.Meta is not {EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,17) || v.UnavailableSections is not {Count:0} ||
            v.Diplomacy?.MajorRelations is not {Count:>0} rows || r==null ||
            m.NumberOfMajorEmpires<=m.EmpireIndex || r.OtherEmpireIndex==m.EmpireIndex || DiplomaticViewerRules.PartialContact(r) || r.IsFullyKnown!=true || r.OtherIsAlive!=true ||
            !DiplomaticViewerRules.KnowsMajor(m,r.OtherEmpireIndex) || m.KnownFameStandings.Count(
                x=>x!=null && x.EmpireIndex==r.OtherEmpireIndex)!=1 ||
            rows.Any(x=>x==null) || rows.Count(x=>x.OtherEmpireIndex==r.OtherEmpireIndex)!=1 || !rows.Contains(r) ||
            r.PendingAgreementProposition is not {Status:"Proposed" or "Countered"} p || !IsCategory(p.Category) ||
            p.SignerEmpireIndex!=m.EmpireIndex || p.Status=="Proposed" && p.InitiatorEmpireIndex!=r.OtherEmpireIndex ||
            p.Status=="Countered" && !EmbassyBinding.SigningTransfer(m,r,"SignAgreement").HasValue ||
            p.TurnProposed<1 || p.TurnProposed>m.Turn || p.TurnRefused is >=0 ||
            r.CurrentLevels==null || r.NextLevels==null || r.MaximumLevels==null ||
            r.AvailableActions==null || r.AvailableActions.Any(x=>x==null) ||
            r.AvailableActions.Where(x=>x.Action=="SignAgreement").Take(2).ToArray() is not [var sign] ||
            !sign.IsAvailable || !sign.CanAfford || sign.FailureFlags is not ("None" or "") ||
            string.IsNullOrWhiteSpace(r.DiplomaticState) || sign.DestinationState!=r.DiplomaticState)return null;
        if(r.Conflict is {} native && (!DiplomaticViewerRules.ConflictVisible(m,r) ||
            native.EffectiveState!=r.DiplomaticState || native.Agreement is not {} alt ||
            alt.Category!=p.Category || alt.Status!=p.Status || alt.TurnProposed!=p.TurnProposed ||
            alt.InitiatorEmpireIndex!=p.InitiatorEmpireIndex || alt.SignerEmpireIndex!=p.SignerEmpireIndex ||
            alt.BribeExact!=p.BribeExact || alt.Bribe!=p.Bribe || alt.TurnRefused!=p.TurnRefused))return null;
        string current=r.CurrentLevels.Level(p.Category);
        string next=r.NextLevels.Level(p.Category);
        string offer=EmbassyBinding.Offer(m.EmpireIndex,r.OtherEmpireIndex,p.Category,p.Status,
            p.InitiatorEmpireIndex,p.SignerEmpireIndex,p.TurnProposed,p.Bribe,p.BribeExact);
        if(offer.Length==0 || !Adjacent(r.DiplomaticState,p.Category,current,next,r.MaximumLevels.Level(p.Category)) ||
            !SameSet(r.ActiveAgreements,Tracks.Select(k=>r.CurrentLevels.Level(k)).ToArray()) ||
            !SameSet(sign.DestinationAgreements,Tracks.Select(k=>k==p.Category?next:r.CurrentLevels.Level(k)).ToArray()))return null;
        return new(m.EmpireIndex,r.OtherEmpireIndex,m.Turn,m.SandboxFrame,p.Category,current,next,p.Status,p.TurnProposed,offer);
    }

    public bool Observed(MajorDiplomaticRelationDto before,MajorDiplomaticRelationDto after)
    {
        if(before.OtherEmpireIndex!=Peer || after.OtherEmpireIndex!=Peer || before.CurrentLevels==null ||
            after.CurrentLevels==null || before.CurrentLevels.Level(Category)!=Current ||
            after.CurrentLevels.Level(Category)!=Offered || !Adjacent(before.DiplomaticState,Category,Current,Offered,
                before.MaximumLevels?.Level(Category)??""))return false;
        return Tracks.All(k=>after.CurrentLevels.Level(k)==(k==Category?Offered:before.CurrentLevels.Level(k))) &&
            SameSet(after.ActiveAgreements,Tracks.Select(k=>after.CurrentLevels.Level(k)).ToArray());
    }

    // A proposer sees a preview for sending an agreement. It is distinct
    // from the signer's decision. Require unchanged active levels and the
    // same one-track alternative at the two observations.
    public static string SentTerms(EmpireCompleteHumanView before,EmpireCompleteHumanView after,int peer,string action)
    {
        if(before?.Meta is not {Turn:>0,SandboxFrame:>=0,EmpireIndex:>=0,IsAlive:true} m ||
            after?.Meta is not {IsAlive:true} f || m.Turn!=f.Turn || m.EmpireIndex!=f.EmpireIndex ||
            f.SandboxFrame<=m.SandboxFrame || m.GameId!=f.GameId || m.LoadId!=f.LoadId ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.NumberOfMajorEmpires!=f.NumberOfMajorEmpires || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.BridgeVersion!=f.BridgeVersion || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,17) ||
            m.EmpireIndex==peer || peer<0 || peer>=m.NumberOfMajorEmpires || string.IsNullOrEmpty(action))return "";
        MajorDiplomaticRelationDto? Row(EmpireCompleteHumanView v)
        {
            if(v.UnavailableSections is not {Count:0} || !DiplomaticViewerRules.KnowsMajor(v.Meta,peer) ||
                v.Meta.KnownFameStandings.Count(t=>t!=null && t.EmpireIndex==peer)!=1 ||
                v.Diplomacy?.MajorRelations is not {} rows || rows.Any(t=>t==null) ||
                rows.Where(t=>t.OtherEmpireIndex==peer).Take(2).ToArray() is not [var r] ||
                r.IsFullyKnown!=true || r.OtherIsAlive!=true || DiplomaticViewerRules.PartialContact(r) ||
                r.CurrentLevels==null || r.NextLevels==null || r.MaximumLevels==null || r.AvailableActions==null ||
                r.AvailableActions.Any(x=>x==null) || r.Conflict==null || r.Conflict.EffectiveState!=r.DiplomaticState ||
                !DiplomaticViewerRules.ConflictVisible(v.Meta,r))return null;
            return r;
        }
        var a=Row(before);var b=Row(after);
        if(a==null || b==null || a.PendingAgreementProposition!=null || a.Conflict.Agreement is {Status:"Proposed" or "Countered"} ||
            a.DiplomaticState!=b.DiplomaticState || b.PendingAgreementProposition is not {Status:"Proposed"} p ||
            b.Conflict.Agreement is not {Status:"Proposed"} live || p.TurnProposed!=m.Turn || p.TurnRefused is >=0 ||
            p.InitiatorEmpireIndex!=m.EmpireIndex || p.SignerEmpireIndex!=peer || !IsCategory(p.Category) ||
            action!="Propose"+p.Category+"Agreement" || live.Category!=p.Category || live.InitiatorEmpireIndex!=m.EmpireIndex ||
            live.TurnProposed!=m.Turn || live.SignerEmpireIndex!=peer || live.BribeExact!=p.BribeExact ||
            live.Bribe!=p.Bribe || live.TurnRefused!=p.TurnRefused ||
            !DiplomaticViewerRules.IsBilateralProposal(m.EmpireIndex,peer,p.InitiatorEmpireIndex,p.SignerEmpireIndex) ||
            p.Bribe is float money && (!float.IsFinite(money) || money<0) || p.BribeExact<0 ||
            a.AvailableActions.Where(t=>t.Action==action).Take(2).ToArray() is not [var send] ||
            !send.IsAvailable || !send.CanAfford || send.FailureFlags is not ("None" or "") ||
            send.DestinationState!=a.DiplomaticState)return "";
        string track=p.Category,old=a.CurrentLevels.Level(track),next=a.NextLevels.Level(track);
        string max=a.MaximumLevels.Level(track);
        var list=Tracks.Select(k=>a.CurrentLevels.Level(k)).ToArray();
        if(!Adjacent(a.DiplomaticState,track,old,next,max) || b.NextLevels.Level(track)!=next ||
            b.MaximumLevels.Level(track)!=max || Tracks.Any(k=>a.CurrentLevels.Level(k)!=b.CurrentLevels.Level(k)) ||
            !SameSet(a.ActiveAgreements,list) || !SameSet(b.ActiveAgreements,list) ||
            !SameSet(send.DestinationAgreements,Tracks.Select(k=>k==track?next:a.CurrentLevels.Level(k)).ToArray()))return "";
        return $" Active {track} level {old}. Proposed level {next} awaits acceptance.";
    }

    // A definition name is addressable even if there is no higher offer.
    // Validate every track against the active set, not the next or highest set.
    public static string ActiveReferences(EmpireCompleteHumanView view,MajorDiplomaticRelationDto r)
    {
        if(view?.Meta is not {Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,IsAlive:true} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) || view.UnavailableSections is not {Count:0} ||
            r==null || m.EmpireIndex>=m.NumberOfMajorEmpires || r.OtherEmpireIndex==m.EmpireIndex ||
            r.OtherIsAlive!=true || r.IsFullyKnown!=true || DiplomaticViewerRules.PartialContact(r) ||
            !DiplomaticViewerRules.KnowsMajor(m,r.OtherEmpireIndex) ||
            m.KnownFameStandings.Count(x=>x!=null && x.EmpireIndex==r.OtherEmpireIndex)!=1 ||
            view.Diplomacy?.MajorRelations is not {} rows || rows.Any(x=>x==null) ||
            rows.Count(x=>x.OtherEmpireIndex==r.OtherEmpireIndex)!=1 || !rows.Contains(r) ||
            r.Conflict!=null && (!DiplomaticViewerRules.ConflictVisible(m,r) || r.Conflict.EffectiveState!=r.DiplomaticState) ||
            r.CurrentLevels==null || r.MaximumLevels==null ||
            !SameSet(r.ActiveAgreements,Tracks.Select(k=>r.CurrentLevels.Level(k)).ToArray()))return "";
        var entries=new List<string>();
        foreach(string track in Tracks)
        {
            var available=Levels(r.DiplomaticState,track);
            var current=r.CurrentLevels.Level(track);
            int now=Array.IndexOf(available,current),max=Array.IndexOf(available,r.MaximumLevels.Level(track));
            if(now<0 || now>max)return "";
            entries.Add(track+":"+current);
        }
        return "- Active agreement lookups. Use inspect_definition with definitionType=\"agreement\" and one exact definitionName "+
            string.Join(" · ",entries.Select(n=>"`"+n+"`"))+".";
    }

    // A failed definition lookup may refer to the name of a relationship.
    // Cite only the selected embassy's visible levels and native proposal preview.
    public static string AllianceContext(EmpireCompleteHumanView v)
    {
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} m ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            v.Diplomacy?.MajorRelations is not {Count:>0} rows || rows.Any(x=>x==null) ||
            v.UnavailableSections?.Count!=0)return "";
        var facts=new List<string>();
        foreach(var r in rows.OrderBy(x=>x.OtherEmpireIndex)){
            if(r.IsAtWar!=false || r.Conflict==null || r.TurnWhenStateBegun is not >=0 ||
                r.TurnWhenStateBegun>m.Turn || string.IsNullOrEmpty(ActiveReferences(v,r)))continue;
            int peer=r.OtherEmpireIndex;
            string active=string.Join(", ",Tracks.Select(k=>r.CurrentLevels.Level(k)));
            string panel=$"view_panel(tab=\"diplomacy\", targetId=\"{peer}\")";
            if(r.DiplomaticState=="Alliance"){
                facts.Add($"E{peer} Alliance active. Current agreements [{active}]. {panel}");
                continue;
            }
            if(r.DiplomaticState!="Peace" || r.AvailableActions is not {} actions || actions.Any(x=>x==null) ||
                actions.Where(x=>x.Action=="ProposeAllianceTreaty").Take(2).ToArray() is not [var offer] ||
                !offer.IsAvailable || !offer.CanAfford || offer.FailureFlags is not ("None" or "") ||
                offer.DestinationState!="Alliance" || offer.DestinationAgreements is not {Length:>0 and <=480} terms)continue;
            string[] entries=terms.Trim('\'').Split(',',StringSplitOptions.TrimEntries);
            if(!SameSet(terms,entries) || entries.Length!=Tracks.Length ||
                Tracks.Any(track=>entries.Count(level=>Levels("Alliance",track).Contains(level,StringComparer.Ordinal))!=1))continue;
            string preview=string.Join(", ",Tracks.Select(track=>entries.Single(level=>
                Levels("Alliance",track).Contains(level,StringComparer.Ordinal))));
            facts.Add($"E{peer} Peace active. Current agreements [{active}]. "+
                $"ProposeAllianceTreaty is a proposal. Only if signed, Alliance [{preview}]. {panel}");
        }
        if(facts.Count==0)return "";
        return $"\nAlliance is shown here as a diplomatic state. Separate player observations at T{m.Turn} F{m.SandboxFrame}."+
            "\n"+string.Join("\n",facts.Take(4))+(facts.Count>4?"\nFor other partners open the diplomacy panel.":"");
    }

    public static string Hint(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r)=>
        Read(v,r) is {} match?" "+match.Instructions():"";

    public string Instructions()=>$"Current {Category}:{Current}. If signed {Category}:{Offered}. "+
        $"Inspect the proposed level with inspect_definition(definitionType=\"agreement\",definitionName=\"{Category}\",choiceName=\"{Offered}\").";
}
