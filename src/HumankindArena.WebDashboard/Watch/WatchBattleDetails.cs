using System.Text.Json;

namespace HumankindArena.WebDashboard;

internal sealed record WatchStake(int At,int Holder);
// Private per-side fields originate only from an exact ViewerTurn of a current participant.
internal sealed record WatchSide(int Seat,bool? Deployment,bool? Acknowledged,bool? Withdraw,
    long? Reserves,int? OpenEntries,WatchSiege? Siege,string? Role,
    bool? Retreat,bool? Surrender,bool? ContinueSiege,bool? AbandonSiege);
internal sealed record WatchSiege(int Besieger,int Defender,string Stage,bool FromFallback,
    double? Fortification,double? BesiegerPower,double? DefenderPower,int? Militia,double? Maximum,int? Engines,
    double? Fatigue,double? FatigueMax,double? FatigueRate,double? Works,double? WorksMax,double? WorksRate,
    bool? Assault,bool? Sortie,bool? First,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? IsCityBreached=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? MilitiaFatigueMaxSpeedScaled=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? TurnsUntilMilitiaLoss=null);

internal sealed partial class WatchProjection
{
    private WatchSide SideProgress(int i, JsonElement own, JsonElement city, int a, int d, string state)
    {
        bool reservePhase=state is "Deployment" or "ContenderRound";
        long? reserves=null;
        int? open=null;
        if (reservePhase)
        {
            // Process either the live viewer rows or the operator recorder's count-only
            // projection. No reserve handles, future reinforcements or movement plans.
            var queues=own.Rows("OwnReserves").ToArray();
            // An absent/empty list can also mean extraction failed. A *recorded*
            // queue with zero units, by contrast, is an observed count of zero.
            var counts=queues.Select(q=>q.Count("Units")??q.Int("ObservedUnits")).ToArray();
            if(counts.Length>0 && counts.All(n=>n>=0))
            {
                reserves=counts.Sum(n=>(long)n!.Value);
                if (queues.All(q=>q.Flag("EntryAvailable")!=null))
                    open=queues.Count(q=>q.Flag("EntryAvailable")==true);
            }
        }
        var report=SiegeProgress(i,city,a,d,state);
        bool pending=report is {FromFallback:false,Stage:"WaitTurn"} &&
            state=="Siege" && report.Besieger==a && report.Defender==d;
        // The native validator alone can stay positive after closing
        // the battle panel would no longer submit this player's choice.
        string leader=i==a?"Attacker":"Defender";
        bool window=pending && report?.First==true && own.Flag("OwnContenderVerified")==true &&
            own.Text("ViewerRole")==leader && own.Text("OwnGroupRole")==leader &&
            own.Flag("WantsToContinueSiege")==false;
        return new(i,state=="Deployment"?own.Flag("DeploymentReady"):null,
            state.Contains("Acknowledge",StringComparison.Ordinal)?own.Flag("HasAcknowledgedPhase"):null,
            own.Flag("OwnRetreatInProgress"),reserves,open,report,
            Group(own.Text("OwnGroupRole")),own.Flag("CanRetreatNow"),
            pending && i==d ? own.Flag("CanSurrenderNow"):null,
            window ? own.Flag("CanContinueSiegeNow"):null,
            pending && i==a ? own.Flag("CanAbandonSiegeNow"):null);
    }

    private WatchSiege? SiegeProgress(int i,JsonElement city,int a,int d,string state)
    {
        int x=Owner(city.Int("BesiegerEmpireIndex")),y=Owner(city.Int("DefenderEmpireIndex"));
        bool isParticipant=i==x && city.Text("ViewerRole")=="Besieger" || i==y && city.Text("ViewerRole")=="Defender";
        if (x<0 || y<0 || x==y || !((x==a && y==d)||(x==d && y==a)) ||
            city.Flag("IsVisibleToViewer")!=true || !Here(city,Index(city)) ||
            !isParticipant ||
            city.Text("SiegeDataSource") is not ("UI" or "L1" or "Merged"))return null;
        string stage=city.Text("SiegeState");
        if (stage is not ("WaitTurn" or "Assault" or "Sortie"))return null;
        bool fallback=city.Flag("SiegeDataStale")!=false;
        bool pending=!fallback && stage=="WaitTurn" && state=="Siege" && x==a && y==d;
        double? Amount(string name)=>(city.Value(name+"Exact")??city.Value(name)) is double z && z>=0?z:null;
        // Older captures used -1 as an unknown rate. Since nullable readings were
        // introduced it represents a real loss of one point per turn.
        double? Rate(string name)=>city.Value(name) is double z && (z!=-1 || NullableReadings(i))?z:null;
        int? Number(string field)=>WatchJson.NonNegative(city.Int(field));
        int? militia=Number("CurrentMilitiaCount");
        double? fatigue=Amount("MilitiaFatigueStock");
        double? fatigueMax=Amount("MilitiaFatigueMax");
        double? fatigueRate=Rate("MilitiaFatigueNet");
        // Strictly participant or God view; third parties never receive breach or fatigue-ETA fields.
        bool expose=isParticipant && (God || i==seat);
        bool? isCityBreached=expose?city.Flag("IsCityBreached"):null;
        bool? speedScaled=expose?city.Flag("MilitiaFatigueMaxSpeedScaled"):null;
        int? turnsUntilLoss=null;
        if (expose)
        {
            var rawTurns=city.Get("TurnsUntilMilitiaLoss");
            if (rawTurns.ValueKind==JsonValueKind.Number)
                turnsUntilLoss=WatchJson.NonNegative(city.Int("TurnsUntilMilitiaLoss"));
            else if (rawTurns.ValueKind==JsonValueKind.Undefined &&
                     militia is > 0 && fatigue is double f && f>=0 && f<=1e9 &&
                     fatigueRate is double r && r>=1e-6 && r<=1e9 &&
                     speedScaled!=false && f/r<=int.MaxValue)
            {
                decimal steps=Math.Ceiling((decimal)f/(decimal)r);
                turnsUntilLoss=steps<=1m?1:steps<=int.MaxValue?(int?)steps:null;
            }
        }
        return new(x,y,stage,fallback,Amount("SettlementFortification"),Amount("BesiegersCombatStrength"),
            Amount("DefendersCombatStrength"),militia,Amount("MilitiaMaximumSize"),
            Number("SiegeEnginesCount"),fatigue,fatigueMax,
            fatigueRate,Amount("SiegeWorksStock"),Amount("SiegeWorksMax"),Rate("SiegeWorksNet"),
            pending && i==x ? city.Flag("CanLaunchAssault"):null,
            pending && i==y ? city.Flag("CanLaunchSortie"):null,
            pending?city.Flag("WaitingForBesiegerFirstAction"):null,
            isCityBreached,speedScaled,turnsUntilLoss);
    }
}
