using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void UnitActionControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        var meta=new{Turn=147,EmpireIndex=3,GameId="demo",LoadId="test",SeatObservationSequence=154,WorldWidth=76,WorldHeight=43,
            SandboxFrame=540,IsAlive=true};
        J Player(bool done){
            var report=new{EmpireIndex=3,BattleUnitGuid=7867,BattleUnitState="Deployed",Column=10,Row=5,TileIndex=390,
                IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,ViewerTurn=new{OwnRoundActions=new{EnumType="BattleUnitAction",
                Names=done?new[]{"HasMoved","HasEndedRound"}:Array.Empty<string>(),MaskHex=done?"0x10001":"0x0"}}};
            var full=new{EmpireIndex=3,OwnBattleUnitGuid=7867,State="Deployed",Column=10,Row=5,TileIndex=390,IsVisibleToViewer=true,
                IsDead=false,OwnActionDoneInBattleFlags="HasMoved|HasEndedRound"};
            var panel=new{BattleGuid=7861,BattleState="ContenderRound",CurrentRound=2,BattleUnits=new[]{full},
                ViewerTurn=new{EmpireIndex=3,OwnGroupRole="Attacker",OwnContenderVerified=true},
                Report=new{SimulationBattleState="ContenderRound",Available=true,RoundCount=2,Units=new[]{report}}};
            return Data(new{Meta=meta,UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{panel}}});
        }
        J Direct(bool done){
            var leaf=new{Viewer=3,Battle=7861,Unit=7867,Round=2,RoundMask=done?65537:0,BattleMask=65537};
            var ship=new{Id=7867,Column=10,Row=5,State="Deployed",Actions=leaf};
            var battle=new{Id=7861,Role="Attacker",State="ContenderRound",Round=2,Units=new[]{ship}};
            return Data(new{Seat=3,Frame=541,EconomicReadback=1,ScienceOfferReadback=1,LawReadback=1,CivicOfferReadback=1,
                MinorTreatyReadback=1,MinorTreaties=new{Viewer=3,Relations=Array.Empty<object>()},BattleActionReadback=1,Battles=new[]{battle}});
        }
        var v=Player(false);var s=Direct(false);
        var sample=Data(new{DetailSchema=3,EconomicReadback=1,ScienceOfferReadback=1,CivicOfferReadback=1,
            MinorTreatyReadback=1,BattleActionReadback=1,Seats=new[]{new{Seat=3,Simulation=s}}});
        ActionPair? Read(J z,J raw){
            var b=raw.List("Battles").First();return BattleActionPair(z,raw,b,b.List("Units").First(),147,3,540);
        }
        check(Read(v,s) is {R:0,SeenR:0,B:65537,SeenB:65537} &&
            Read(Player(true),Direct(true)) is {R:65537,SeenR:65537,B:65537,SeenB:65537},"105.round-and-cumulative");
        check(Read(v,Direct(true)) is {R:65537,SeenR:0},"105.changed-only-on-one-side");
        check(BattleActionSchema(sample)==1 && BattleActionSchema(Data(new{}))==0 &&
            BattleActionSchema(edit(sample,x=>x.AsObject().Remove("BattleActionReadback")))<0 &&
            BattleActionSchema(edit(sample,x=>x["Seats"]![0]!["Simulation"]!["BattleActionReadback"]=4))<0,"105.schema");
        check(OwnBattleMask("HasNotPlayed")==0 && OwnBattleMask("HasMoved|HasAttacked")==3 &&
            OwnBattleMask("HasKilled|CannotRetaliate")==48 && OwnBattleMask("HasMovedTwice|HasAttackedTwice")==12 &&
            OwnBattleMask("HasNotPlayed|HasMoved")==-1 && OwnBattleMask("")==-1,"105.literals");
        JsonNode Live(JsonNode x)=>x["Military"]!["ActiveBattles"]![0]!;
        JsonNode Info(JsonNode x)=>Live(x)["Report"]!["Units"]![0]!;
        JsonNode Unit(JsonNode x)=>Live(x)["BattleUnits"]![0]!;
        JsonNode Battle(JsonNode x)=>x["Battles"]![0]!;
        JsonNode Member(JsonNode x)=>Battle(x)["Units"]![0]!;
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("clock",n=>n["Meta"]!["SandboxFrame"]=541),("load",n=>n["Meta"]!["LoadId"]=""),
            ("seat",n=>n["Meta"]!["EmpireIndex"]=0),("turn",n=>n["Meta"]!["Turn"]=148),
            ("missing",n=>n["UnavailableSections"]!.AsArray().Add("Military")),("seed",n=>n["Meta"]!["WorldSeed"]=1),
            ("observation",n=>n["Meta"]!["SeatObservationSequence"]=0),("battle",n=>Live(n)["BattleGuid"]=55),
            ("role",n=>Live(n)["ViewerTurn"]!["OwnGroupRole"]="Defender"),("verified",n=>Live(n)["ViewerTurn"]!["OwnContenderVerified"]=false),
            ("round",n=>Live(n)["Report"]!["RoundCount"]=1),("phase",n=>Live(n)["BattleState"]="Deployment"),
            ("duplicate",n=>Live(n)["Report"]!["Units"]!.AsArray().Add(Info(n).DeepClone())),
            ("multiple",n=>Live(n)["BattleUnits"]!.AsArray().Add(Unit(n).DeepClone())),
            ("dead",n=>Info(n)["IsDead"]=true),("unknown",n=>Unit(n)["IsVisibleToViewer"]=false),
            ("private",n=>Info(n)["EmpireIndex"]=2),("foreign",n=>Unit(n)["EmpireIndex"]=2),("cell",n=>Unit(n)["TileIndex"]=391),
            ("drift",n=>Info(n)["Column"]=11),("identifier",n=>Unit(n)["OwnBattleUnitGuid"]=7868)})
            check(Read(edit(v,change),s)==null,"105.view-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("seat",n=>n["Seat"]=1),("clock",n=>n["Frame"]=540),("schema",n=>n["BattleActionReadback"]=0),
            ("battle",n=>Battle(n)["Id"]=7867),("phase",n=>Battle(n)["State"]="Result"),("role",n=>Battle(n)["Role"]="Defender"),
            ("unknown",n=>Member(n)["Actions"]=null),("seat-mask",n=>Member(n)["Actions"]!["Viewer"]=2),
            ("actor",n=>Member(n)["Actions"]!["Unit"]=55),("wrong-id",n=>Member(n)["Actions"]!["Battle"]=56),
            ("round",n=>Member(n)["Actions"]!["Round"]=0),("outside",n=>Member(n)["Actions"]!["RoundMask"]=64),
            ("sentinel",n=>Member(n)["Actions"]!["BattleMask"]=-1),("row",n=>Member(n)["Row"]=9),
            ("duplicate",n=>Battle(n)["Units"]!.AsArray().Add(Member(n).DeepClone()))})
            check(Read(v,edit(s,change))==null,"105.direct-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("hex",n=>n["MaskHex"]="0x1"),("enum",n=>n["EnumType"]="Other"),("names",n=>n["Names"]=null),
            ("foreign",n=>n["Names"]!.AsArray().Add("Unknown")),("repeat",n=>{n["MaskHex"]="0x1";n["Names"]=new JsonArray("HasMoved","HasMoved");})})
            check(Read(edit(v,x=>change(Info(x)["ViewerTurn"]!["OwnRoundActions"]!)),s) is {SeenR:-1,SeenB:65537},"105.round-"+label);
        check(Read(edit(v,n=>Unit(n)["OwnActionDoneInBattleFlags"]="HasMoved|HasMoved"),s) is {SeenB:-1,SeenR:0},"105.history");
        check(BattleActionSchema(edit(sample,n=>Member(n["Seats"]![0]!["Simulation"]!)["Actions"]!["Viewer"]=2))<0 &&
            BattleActionSchema(edit(sample,n=>Member(n["Seats"]![0]!["Simulation"]!)["Actions"]=null))==1,"105.reject-foreign");
    }
}