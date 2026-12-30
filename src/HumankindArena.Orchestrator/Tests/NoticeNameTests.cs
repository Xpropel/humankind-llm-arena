using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNoticeNameTests(Action<string,Action> Run)
    {
        static TurnNotificationDto Notice(int seat, string category) => new()
        {
            NotificationId=0, ViewerEmpireIndex=seat, ObservedAtTurn=17, FirstSeenTurn=17, IsNewThisTurn=true,
            Status="None", Flags="None", PayloadComplete=true, DataType=category+"NotificationData", Category=category
        };
        static EmpireCompleteHumanView Seat(int seat)
        {
            var v=FieldView(seat);
            v.Meta.Turn=17;
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Settlements=[new(){SettlementGuid=413,Name="FirstCity",Column=2,Row=3,TileIndex=38}];
            v.Religion.KnownReligions=[new(){ReligionIndex=0,Name="CurrentFaith",LeaderEmpireIndex=seat}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=0}];
            return v;
        }

        Run("Received population names require this seat's exact settlement position and matching historical label",()=>
        {
            for(int seat=0;seat<4;seat++)
            foreach(string type in new[]{"PopulationGain","PopulationLossMigration","PopulationLossStarvation"})
            {
                var v=Seat(seat);var n=Notice(seat,type);
                n.Fields["SettlementPosition"]="(2,3#38)";
                n.Payload["SettlementPosition"]=new{Column=2,Row=3,TileIndex=38};
                bool Visible(string name)=>NoticeNameScope.Visible(v,n,"EntityName",name);
                Assert(Visible("FirstCity") && !Visible("Renamed") && !Visible("") && !Visible("FirstCity\n"),
                    "A missing or changed label was synthesized.");
                n.Payload["EntityName"]=n.Fields["EntityName"]="FirstCity";
                var wire=JsonSerializer.Deserialize<TurnNotificationDto>(JsonSerializer.Serialize(n))!;
                v.EventsAndNotifications.RecentNotifications=[wire];
                string Panel()=>EnginePanelInspector.InspectPanel(v,"notifications",null);
                Assert(NoticeNameScope.Valid(v,wire) && Panel().Contains("EntityName=FirstCity") && wire.Turn==null,
                    "A legitimate received label did not survive JSON or created an event date.");
                wire.Payload["EntityName"]="other";
                Assert(!NoticeNameScope.Valid(v,wire) && !Panel().Contains("FirstCity"),"Different raw label went through.");
                wire.Payload["EntityName"]="FirstCity";
                wire.Fields["SettlementPosition"]="(2,3#39)";
                Assert(!NoticeNameScope.Valid(v,wire) && !Panel().Contains("FirstCity"),"Wrong city tile exposed a name.");
                n.ViewerEmpireIndex=(seat+1)%4;
                Assert(!Visible("FirstCity"),"A matching label from another seat was accepted.");
                n.ViewerEmpireIndex=seat;
                v.Settlements.Add(new(){SettlementGuid=414,Name="FirstCity",Column=2,Row=3,TileIndex=38});
                Assert(!Visible("FirstCity"),"An ambiguous settlement was accepted.");
                v.Settlements.Clear();
                Assert(!Visible("FirstCity"),"A former foreign settlement still supplied its name.");
            }
        });

        Run("Population notices never borrow today's city or growth rules for a historical site", () =>
        {
            foreach(string kind in new[]{"PopulationGain","PopulationLossStarvation","PopulationLossMigration"})
            {
                var v=BuildBaseEra1View();
                v.Meta.EmpireIndex=0; v.Meta.Turn=17; v.Meta.BridgeVersion=ArenaRelease.Current;
                var city=v.Settlements[0];
                city.Name="LaterOccupant";
                var n=Notice(0,kind);
                n.Fields[kind=="PopulationGain"?"PopulationGain":"PopulationLoss"]="1";
                n.Fields["SettlementPosition"]=$"({city.Column},{city.Row}#{city.TileIndex})";
                n.PayloadComplete=false;
                v.EventsAndNotifications.RecentNotifications=[n];
                string Line()=>Batch2LineContaining(V065Prompt(v),"[T17 | "+kind+"]");
                var missing=Line();
                Assert(missing.Contains("SettlementPosition=") && !missing.Contains("LaterOccupant") &&
                    !missing.Contains("cityId=") && !missing.Contains("GrowthLimit") && !missing.Contains("StockDelta"),
                    "The current city, price or formula was used to fill a past notification.");
                n.PayloadComplete=true;
                n.Payload["EntityName"]=n.Fields["EntityName"]=city.Name;
                var verified=Line();
                Assert(verified.Contains("EntityName=LaterOccupant") && !verified.Contains("cityId="),
                    "A verified historical label did not survive the player summary.");
            }
        });

        Run("Received religion labels are tied to a known religion and the same visible event context",()=>
        {
            for(int seat=0;seat<4;seat++)
            foreach(string type in new[]{"ReligionChanged","TenetChosen","ReligiousConversionStarted","ReligiousConversionEnded"})
            {
                var v=Seat(seat);var n=Notice(seat,type);
                bool conversion=type.StartsWith("ReligiousConversion",StringComparison.Ordinal);
                string key=conversion?"TerritoryIndex":"LeaderIndex";
                n.Fields[key]=conversion?"0":seat.ToString();
                bool Visible()=>NoticeNameScope.Visible(v,n,"ReligionName","CurrentFaith");
                Assert(Visible() && !NoticeNameScope.Visible(v,n,"ReligionName","HiddenFaith") &&
                    !NoticeNameScope.Visible(v,n,"EntityName","CurrentFaith"),
                    "Unknown or unrelated religion became an event label.");
                n.Fields[key]="7";
                Assert(!Visible(),"Unknown leader or unexplored region was accepted.");
                n.Fields[key]=conversion?"0":seat.ToString();
                n.Flags="Obsolete";Assert(!Visible(),"An obsolete notification received a name.");
                n.Flags="None";n.Status="Dismissed";Assert(!Visible(),"A dismissed notification received a name.");
                n.Status="Read";Assert(Visible(),"An active read notice lost its matching label.");
                n.PayloadComplete=false;Assert(!Visible(),"An unverified event acquired additional context.");
                n.PayloadComplete=true;
                v.Religion.KnownReligions.Add(new(){ReligionIndex=8,Name="CurrentFaith",LeaderEmpireIndex=seat});
                Assert(!Visible(),"Ambiguous faith names were collapsed.");
                v.Religion.KnownReligions.Clear();Assert(!Visible(),"A missing religion was recovered from another seat.");
            }
        });
    }
}
