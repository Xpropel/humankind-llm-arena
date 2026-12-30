using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void ModeControls(Action<bool,string> verify)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        var flags=new{Industry=true,Science=false};
        var target=new{IsToggledOn=true,RemainingCooldownDuration=0,CooldownDuration=8,ActiveDurationMinimum=1,
            ActiveDurationMaximum=3,RemainingActiveDuration=3,RemainingMinimumActiveDuration=1,Failures="ActionNotReady"};
        var rec=new{Id=757,Column=3,Row=1,Status="City",Modes=new{Flags=flags,Industry=10050,Science=0}};
        var displayed=new{rec.Id,rec.Column,rec.Row,rec.Status,TileIndex=13,Modes=new{Flags=flags,Builder=target}};
        var sim=new{Seat=3,Frame=378,ModeReadback=1,Settlements=new[]{rec}};
        var ai=new{Seat=3,ModeReadback=1,OwnSites=new[]{displayed},Simulation=sim};
        var schema=new{StarReadback=1,EconomicReadback=1,DetailSchema=3,ModeReadback=1,Seats=new[]{ai}};
        verify(ModeSchema(Data(schema))==1 && ModeSchema(Data(new{DetailSchema=3}))==0,"22.modes.new-and-legacy");
        verify(ModeSchema(Data(schema with{ModeReadback=0}))<0 &&
            ModeSchema(Data(new{DetailSchema=3,schema.Seats}))<0 &&
            ModeSchema(Data(schema with{Seats=new[]{ai with{Simulation=sim with{ModeReadback=2}}}}))<0 &&
            ModeSchema(Data(schema with{Seats=new[]{ai with{OwnSites=new[]{displayed with{Status="Camp"}}}}}))<0,"22.modes.partial-or-mixed");
        var q=new{TargetId=757,ToggledOn=true,CooldownTurns=0,CooldownDuration=8,ActiveDurationMinimum=1,
            ActiveDurationMaximum=3,ActiveTurnsRemaining=3,MinActiveLockTurns=1,FailureFlags="ActionNotReady"};
        var menu=new{Turn=3,ViewerEmpireIndex=3,SandboxFrame=377,Ability=BuilderMode,Targets=new[]{q}};
        var live=new{ProductionNetAfterAffinityBonusesExact=10.05m,ScienceNetAfterAffinityBonusesExact=0};
        var city=new{SettlementGuid=757,Column=3,Row=1,Status="City",TileIndex=13,IndustryModeActive=true,
            ScienceModeActive=false,LiveMeasures=live};
        Check[] Read(object owner,bool direct=true,object? town=null,object? options=null,bool first=true,int scale=1000){
            checks.Clear();
            var view=new{Meta=new{EmpireIndex=3,Turn=3,SandboxFrame=377,WorldWidth=10,WorldHeight=12},
                EraAndCulture=new{AffinityOrientation="Builder",AffinityTargets=options??menu},Settlements=new[]{town??city}};
            CompareModeReadings(Data(view),Data(owner),3,3,377,scale,first,direct);
            return checks.ToArray();
        }
        bool Bad(Check[] rows,string label)=>rows.Any(c=>c.Key.EndsWith(label) && c.Status=="Mismatch");
        var current=Read(sim);var projection=Read(ai,false);
        verify(current.Length==4 && current.All(c=>c.Status=="Match") &&
            current.Any(c=>c.Key.EndsWith("ScienceAdjusted") && c.Seen=="0"),"22.modes.city-fixed-exact-zero");
        verify(projection.Length==10 && projection.All(c=>c.Status=="Match") &&
            Read(ai,false,first:false).All(c=>c.Stage=="NativeModesRepeat"),"22.modes.active-target");
        verify(Bad(Read(sim,town:city with{IndustryModeActive=false}),".Industry") &&
            Bad(Read(sim,town:city with{ScienceModeActive=true}),".Science"),"22.modes.flags");
        verify(Bad(Read(sim,town:city with{LiveMeasures=live with{ProductionNetAfterAffinityBonusesExact=10m}}),"ProductionAdjusted"),
            "22.modes.adjusted-fraction");
        verify(Bad(Read(ai,false,options:menu with{Targets=new[]{q with{ToggledOn=false}}}),"Switch") &&
            Bad(Read(ai,false,options:menu with{Targets=new[]{q with{MinActiveLockTurns=0}}}),"MinActiveLockTurns") &&
            Bad(Read(ai,false,options:menu with{Targets=new[]{q with{FailureFlags="None"}}}),"Failures"),"22.modes.toggle-lock-or-flags");
        verify(Bad(Read(sim with{Seat=2}),"Scope") && Bad(Read(sim,town:city with{TileIndex=14}),"Site") &&
            Bad(Read(sim with{Settlements=new[]{rec,rec}}),"Roster"),"22.modes.unbound");
        verify(Read(sim with{Frame=377}).Single().Status=="OffClock" && Read(sim,scale:0).Single().Status=="Unavailable",
            "22.modes.clock-and-scale");
        verify(Bad(Read(ai,false,options:menu with{Targets=new[]{q,q}}),"Targets") &&
            Bad(Read(ai,false,options:menu with{ViewerEmpireIndex=1}),"Targets") &&
            Bad(Read(ai,false,options:menu with{SandboxFrame=376}),"Targets") &&
            Bad(Read(ai,false,options:menu with{Ability=ScientistMode}),"Targets"),"22.modes.no-cross-menu");
        var invalid=sim with{Settlements=new[]{rec with{Modes=rec.Modes with{Industry=int.MaxValue}}}};
        verify(Read(invalid).Single(c=>c.Key.EndsWith("ProductionAdjusted")).Status=="Unavailable","22.modes.no-sentinel-as-rate");
        checks.Clear();
    }
}
