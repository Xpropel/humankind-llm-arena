using System.Text.Json;

namespace HumankindArena.WebDashboard;

// Project observable exchanges, excluding private clause contents and identifiers.
internal sealed record WatchExchange(string Kind,int A,int B,string State,int? Since,double? Amount,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    double? TotalIncludedWarCostExact=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    double? RemainingWarScoreExact=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? BetterPropositionPossible=null);

internal sealed partial class WatchProjection
{
    private WatchExchange[]? Exchanges(JsonElement view,int i)
    {
        if (view.Get("Meta").Int("EmpireIndex")!=i || !God && i!=seat) return null;
        var dip=view.Get("Diplomacy");
        var pending=new List<WatchExchange>();
        var contacts=dip.Rows("MajorRelations").Select(x=>Owner(x.Int("OtherEmpireIndex")))
            .Where(x=>x>=0 && x<count && x!=i).ToHashSet();
        bool Pair(int a,int b) => a==i && contacts.Contains(b) || b==i && contacts.Contains(a);
        int? Since(int? n)=>n>=0 && n<=turn?n:null;
        foreach(var row in dip.Rows("Demands"))
        {
            int a=Owner(row.Int("InitiatorEmpireIndex")),b=Owner(row.Int("TargetEmpireIndex"));
            if (!Pair(a,b) || row.Text("Status")!="Valid")continue;
            double? cash=row.Text("TargetGainType")=="Money" && (row.Value("MoneyValueExact")??row.Value("MoneyValue")) is double n && n>=0?n:null;
            pending.Add(new("Demand",a,b,"Valid",Since(row.Int("TurnCreated")),cash));
        }
        foreach(var row in dip.Rows("SurrenderPropositions"))
        {
            int a=Owner(row.Int("WinnerEmpireIndex")),b=Owner(row.Int("LoserEmpireIndex"));
            if (!Pair(a,b))continue;
            int? editor = row.Int("EmpireToFill");
            if (editor is int ed && ed != -1 && ed != a && ed != b) continue;
            string status=row.Text("Status");
            if (status is "None" or "Draft" or "Filling" or "WaitingToBeFilled")
            {
                if (editor == i)
                {
                    double? totalCost=row.Value("TotalIncludedWarCostExact") is double tc && tc>=0?tc:null;
                    double? remaining=row.Value("RemainingWarScoreExact");
                    bool? betterProp=row.Flag("BetterPropositionPossible");
                    pending.Add(new("Surrender",i,i==a?b:a,"Draft",null,null,totalCost,remaining,betterProp));
                }
            }
            else if (status is "Proposed" or "Countered" or "WaitingForValidation")
                pending.Add(new(row.Flag("IsForced")==true?"Forced":"Surrender",a,b,status,Since(row.Int("ProposedAtTurn")),null));
        }
        foreach(var rel in dip.Rows("MajorRelations"))
        {
            int other=Owner(rel.Int("OtherEmpireIndex"));
            if (!contacts.Contains(other))continue;
            void Add(JsonElement p,string key,string kind)
            {
                string state=p.Text(key);
                int author=Owner(p.Int("InitiatorEmpireIndex")),receiver=Owner(p.Int("SignerEmpireIndex"));
                if (state is not ("Proposed" or "Countered") || (author!=i && author!=other) ||
                    (receiver!=i && receiver!=other))return;
                // During a counteroffer the signer can be the original initiator.
                pending.Add(new(kind,receiver==i?other:i,receiver,state,null,null));
            }
            Add(rel.Get("PendingAgreementProposition"),"Status","Agreement");
            foreach(var p in rel.Rows("PendingTreatyPropositions"))Add(p,"PropositionStatus","Treaty");
        }
        return pending.Count==0?null:pending.ToArray();
    }

    private int? Liege(JsonElement d,int i,int other)
    {
        bool vassal=d.Int("LiegeEmpireIndex")==other;
        bool liege=d.Rows("VassalEmpireIndices").Any(x=>x.ValueKind==JsonValueKind.Number && x.TryGetInt32(out int k) && k==other);
        return vassal==liege ? null : vassal ? other : i;
    }
}
