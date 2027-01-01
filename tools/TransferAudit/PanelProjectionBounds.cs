using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A Trial captures the completed tool ledger prefix before it reads any
    // player page. These keys only bound retention. They never bind a receipt.
    sealed class PanelProjectionBounds
    {
        internal readonly HashSet<(int Turn,int Seat,int Frame,int Observation)> Maps=[];
        internal readonly HashSet<(int Turn,int Seat,int Frame)> Rosters=[];
        internal readonly HashSet<(int Turn,int Seat,int Frame,string Hash)> DiscardedRosters=[];

        internal PanelProjectionBounds(J[] ledger)
        {
            foreach(var tool in ledger){
                if(!tool.B("Succeeded"))continue;
                var name=tool.P("ToolName");
                var d=tool.P("Delivery");
                int f=d.I("InputFrame");
                if(name.ValueKind!=JsonValueKind.String || f<0)continue;
                int t=tool.I("Turn"),e=tool.I("EmpireIndex");
                if(name.ValueEquals("view_panel")){
                    // An older military panel need not have an observation,
                    // a return frame or a timestamp. Do not parse arguments
                    // early or discard a conflicting candidate at its frame.
                    if(!d.P("ArmyPanel").Known())Rosters.Add((t,e,f));
                    continue;
                }
                if(d.P("MapPage").Known() || d.I("ReturnedFrame")!=f ||
                   !(name.ValueEquals("map_hex") || name.ValueEquals("map_atlas") || name.ValueEquals("map_pins")))continue;
                int n=d.I("InputObservation");
                if(n>0 && n==d.I("ReturnedObservation"))Maps.Add((t,e,f,n));
            }
        }
    }

    PanelProjectionBounds? panelBounds;
    PanelProjectionBounds PanelBounds=>panelBounds??=new(tools);
}
