using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The published simulation field is a signed FixedPoint fraction.
    // Neither a missing amount nor a presentation fallback is a native zero.
    static int FameSampleVersion(J row)
    {
        var flag=row.P("FameModifierReadback");
        if(flag.ValueKind==JsonValueKind.Undefined)
            return row.List("Seats").Any(x=>x.P("Simulation").P("FameModifierReadback").ValueKind!=JsonValueKind.Undefined ||
                x.P("Simulation").P("FameGainBonusRaw").ValueKind!=JsonValueKind.Undefined)?-1:0;
        if(row.I("FameModifierReadback")!=1 || EconomyVersion(row)!=1)return -1;
        foreach(var seat in row.List("Seats")){
            var sim=seat.P("Simulation");
            if(!sim.Known())continue;
            var amount=sim.P("FameGainBonusRaw");
            if(sim.I("FameModifierReadback")!=1 ||
                amount.ValueKind!=JsonValueKind.Null && (amount.ValueKind!=JsonValueKind.Number || !amount.TryGetInt32(out _)))return -1;
        }
        return 1;
    }

    static string FameMeter(J sim,J meta,int t,int e,int frame,int one,string clock)
    {
        if(clock!="AsOf")return "OffClock";
        if(t<=0 || e<0 || frame<0 || one<=0 || meta.I("SandboxFrame")!=frame || meta.I("Turn")!=t || meta.I("EmpireIndex")!=e ||
            meta.S("GameId")=="" || meta.S("LoadId")=="" || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
            meta.P("SeatObservationSequence").D() is not >0 || !PublishedAt(sim.I("Frame"),frame) ||
            sim.I("Seat")!=e || sim.I("FameModifierReadback")!=1 || sim.I("EconomicReadback")!=1)return "Unbound";
        var raw=sim.P("FameGainBonusRaw");var field=meta.P("FameGainBonus");
        if(NativeDecimal(raw,one) is not decimal expected)return "Unavailable";
        if(field.ValueKind!=JsonValueKind.Number || !field.TryGetSingle(out var number) || !float.IsFinite(number) ||
            number is float.MinValue or float.MaxValue)return "Missing";
        // If conversion through Single and conversion from decimal disagree,
        // the bridge convention would need a separate precision witness.
        int units=raw.GetInt32();
        if((float)expected!=(float)units/one)return "Ambiguous";
        return number==(float)expected?"Match":"Mismatch";
    }

    void CompareFameModifier(J sim,J view,int t,int e,int f,int scale,string basis,bool first)
    {
        var meta=view.P("Meta");
        string result=FameMeter(sim,meta,t,e,f,scale,basis);
        string observed=meta.P("FameGainBonus").Value();
        var expected=NativeDecimal(sim.P("FameGainBonusRaw"),scale);
        CheckValue(first?"SimulationFameModifier":"SimulationFameModifierRepeat",t,e,0,f,"OwnFameGainBonus",
            expected.HasValue?Number(expected.Value):"",observed,result);
    }
}
