using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// Compare two displayed readings only. Neither a placement pin nor a claim is a completion.
internal sealed record WonderStability(string Game,string Load,int Seat,ulong Empire,int Turn,int Frame,
    long Observation,DateTimeOffset Stamp,string Name,int? Lines,string Status,string Flags,string Panel)
{
    private static string? One(IEnumerable<string> lines)
    {
        string? amount=null;
        foreach (string raw in lines)
        {
            if (raw==null || raw.Any(char.IsControl)) return null;
            string line=DefinitionInspectFormatter.CleanMarkup(raw);
            if (!line.Contains("Stability",StringComparison.OrdinalIgnoreCase)) continue;
            const string suffix=" Stability";
            if (amount!=null || !line.EndsWith(suffix,StringComparison.Ordinal)) return null;
            string n=line[..^suffix.Length];
            if (n.Length is <2 or >10 || n[0] is not ('+' or '-') || n.Length>2 && n[1]=='0' ||
                !n[1..].All(char.IsAsciiDigit) || n=="-0") return null;
            amount=n;
        }
        return amount;
    }

    internal static WonderStability? Capture(DefinitionInspectionRequestDto q,EmpireCompleteHumanView view,int seat,int turn)
    {
        if (q is not { DefinitionType:"constructible",ContextCityId:"",ContextArmyId:"",ContextUnitId:"",
                ContextTileIndex:-1,ChoiceName:"",DurationTurns:null,DefinitionName:{Length:>0} name } ||
            view?.Meta is not { BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireIndex:>=0,Turn:>0,
                SandboxFrame:>=0,SeatObservationSequence:>0 } m || m.EmpireIndex!=seat || m.Turn!=turn ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not { Count:0 } || view.WondersAndProjects?.ArtificialWonders is not {} all ||
            all.Any(w=>w==null) ||
            all.Where(w=>w!=null && string.Equals(w.DefinitionName,name,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [var row] || row.DefinitionName!=name || string.IsNullOrWhiteSpace(row.Status) ||
            PlayerViewBoundary.HiddenWonderCard(row) || EnginePanelInspector.IsWonderHiddenOrMasked(row) ||
            EnginePanelInspector.IsWonderCompletedOrDestroyed(row) ||
            row.ClaimerEmpireIndex!=row.ClaimedByEmpireIndex || row.IsClaimedByViewer!=(row.ClaimerEmpireIndex==seat) ||
            (row.Status=="Unclaimed" ? row.ClaimerEmpireIndex.HasValue || row.CurrentEmpireIndex.HasValue || row.IsInConstruction :
                row.Status is not ("Claimed" or "InConstruction") || !row.IsClaimedByViewer ||
                row.CurrentEmpireIndex.HasValue && row.CurrentEmpireIndex!=seat ||
                row.IsInConstruction!=(row.Status=="InConstruction")) ||
            row.EffectLines is not { Count:>0 } lines || One(lines) is not {} value ||
            !lines.Contains(value+" Stability",StringComparer.Ordinal)) return null;
        return new(m.GameId,m.LoadId,seat,m.EmpireGuid,turn,m.SandboxFrame,m.SeatObservationSequence.Value,
            m.CapturedAtUtc,name,q.MaxLines,row.Status,row.ClaimFailureFlags,value);
    }

    internal string Compare(DefinitionInspectionRequestDto q,DefinitionInspectionDto dto,
        EmpireCompleteHumanView view,int seat,int turn,string card)
    {
        if (this!=Capture(q,view,seat,turn) ||
            dto is not { Succeeded:true,FailureReason:"",Source:"Engine",Truncated:false,CacheHit:false,CacheStatus:"Bypass",
                ResolvedFromParticipationName:"",EffectiveDurationTurns:null,Groups:[{ Context:"Definition",
                    Label:"Effects (definition)",EngineSource:"GetConstructibleEffects(def, Zero)",ConditionIndex:-1,
                    ConditionHeader:"",CityGains:{Count:0},SimpleEffectLines:{ Count:>0 } simple },..] } ||
            dto.DefinitionName!=Name || !DefinitionInspectionSession.MatchesRequest(q,dto,view) ||
            One(simple) is not {} value || value==Panel ||
            card.IndexOf("Stability",StringComparison.OrdinalIgnoreCase)!=card.LastIndexOf("Stability",StringComparison.OrdinalIgnoreCase))
            return card;

        string line=Environment.NewLine+"- "+value+" Stability";
        int at=card.IndexOf(line,StringComparison.Ordinal);
        if (at<0) return card;
        int end=at+line.Length;
        if (end!=card.Length && card[end] is not ('\n' or '\r')) return card;
        string note=FormattableString.Invariant($"- Stability differs. Definition F{dto.SandboxFrame} shows {value}. The wonders panel at input F{Frame} shows {Panel}. Do not add them. The actual change at completion is unverified.");
        return card.Insert(end,Environment.NewLine+note);
    }
}
