using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunReadAlertTests(Action<string,Action> run)
    {
        run("SR37 a trusted pre-read update retains the exact standalone page, body and player cells",()=>{
            const string notice="- **Updated this turn** Fame=2150";
            const string body="[Map E1 T2 frame 95 page 1/3 | next page=2]\n- **(0,0)** [Terr#1]\r\n- **(1,0)** [Terr#2]";
            EmpireCompleteHumanView Snapshot(){
                var v=FieldView(1);var m=v.Meta;m.Turn=2;m.SandboxFrame=95;
                m.GameId="g";m.LoadId="l";m.WorldSeed=null;m.SeatObservationSequence=115;
                m.CapturedAtUtc=DateTimeOffset.UnixEpoch;v.UnavailableSections=[];
                v.Map.HexTilesIncluded=true;
                return v;
            }
            for(int i=0;i<28;i++){
                var x=Snapshot();int seat=1,turn=2;
                string alert=notice,map=body,op="map_hex";
                switch(i){
                    case 1:alert+="\n- **Updated this turn** Influence=8";op="map_pins";break;
                    case 2:op="map_atlas";break;
                    case 3:alert+=", 城市 2";break;
                    case 4:map=body.Replace("E1","E2");break;
                    case 5:map=body.Replace("T2","T3");break;
                    case 6:map=body.Replace("95","96");break;
                    case 7:map=body+"\n"+body;break;
                    case 8:alert+="\n"+body;break;
                    case 9:alert+="\n- **(1,1)**";break;
                    case 10:map="extra\n"+body;break;
                    case 11:x.Meta.SeatObservationSequence=null;break;
                    case 12:x.Meta.CapturedAtUtc=default;break;
                    case 13:x.Meta.WorldSeed=3;break;
                    case 14:x.UnavailableSections.Add("Map");break;
                    case 15:x.Meta.GameId="";break;
                    case 16:x.Map.HexTilesIncluded=false;break;
                    case 17:alert="arbitrary";break;
                    case 18:op="other";break;
                }
                var outcome=new ToolProcessOutcome(true,map,[],x).PrependReadAlert(alert);
                string text=outcome.Feedback;
                Assert(text==alert+"\n\n"+map,"alert changed");
                var proof=ToolDeliveryProof.Capture(text,seat,turn,x,x,op)!;
                string delivered=text;
                switch(i){
                    case 19:outcome=outcome with{UpdatedView=Snapshot()};break;
                    case 20:outcome=outcome with{Succeeded=false};break;
                    case 21:seat=2;break;
                    case 22:turn=3;break;
                    case 23:delivered=text.Replace("2150","2151");break;
                    case 24:proof=proof with{ReturnedObservation=116};break;
                    case 25:outcome=outcome with{Feedback="changed"};break;
                    case 26:proof=proof with{InputCapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(1)};break;
                    case 27:outcome=new(true,text,[],x);break;
                }
                var after=proof.WithAlertPage(op,outcome,x,seat,turn,delivered);
                Assert(after.HasFullBody(text) && after.BodySha256==proof.BodySha256 && after.BodyChars==text.Length,"body "+i);
                if(i<4){
                    var piece=after.MapPage;
                    Assert(piece is {Viewer:1,Turn:2,Frame:95,Requested:2,Ambiguous:0,Alert:not null} &&
                        piece.Alert==ReadAlertBoundary.From(alert+"\n\n") &&
                        piece.Cells.Select(c=>c.Index).SequenceEqual([0,1]),"page "+i);
                }else Assert(after.MapPage==null,"ambiguous "+i);
            }
        });
    }
}
