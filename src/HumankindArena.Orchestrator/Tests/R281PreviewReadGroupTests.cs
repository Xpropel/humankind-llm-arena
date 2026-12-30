using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunReadGroup281(Action<string,Action> run,Func<int,int,EmpireCompleteHumanView> live,
        Func<EmpireCompleteHumanView,DynamicToolPaletteSnapshot> menu,Func<DynamicToolPaletteSnapshot,string> description,
        Func<bool,ulong,int,string,bool?,LlmToolCall> call,Func<EmpireCompleteHumanView,bool,bool,BattlePreviewDto> reply,
        Func<EmpireCompleteHumanView,LlmToolCall,BattlePreviewDto,ToolProcessOutcome> read,
        Func<EmpireCompleteHumanView,LlmToolCall,ToolProcessOutcome,long,string?,ToolCallAuditLine> ticket)
    {
        void Exercise(string mode,int seat=2)
        {
            var v=live(33,seat);v.Meta.Turn=62;v.Meta.SeatObservationSequence=39;
            // A different unit can stand adjacent and have a different weapon range.
            var other=v.Military.OwnArmies.Single(x=>x.ArmyGuid==77);
            other.TileIndex=other.Column=1;v.Map.ExploredHexTiles[4].VisibleArmyGuid=0;
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=77;
            v.Military.VisibleForeignArmies[0].IsAdjacentToViewerArmy=true;
            v.Military.OwnArmies[0].AttackRange=6;
            var h=new BattlePreviewIssues();
            var g=new BattlePreviewIssues.ReadGroup();
            var calls=new List<LlmToolCall>{
                new(){Name="map_route",Id="a",ArgumentsJson="{\"armyId\":\"77\",\"x\":2,\"y\":0,\"maxTurns\":1}"},
                new(){Name="map_route",Id="b",ArgumentsJson="{\"armyId\":\"33\",\"x\":2,\"y\":0,\"maxTurns\":4}"},
                call(false,500,4,"c",null),
                new(){Name="view_panel",Id="d",ArgumentsJson="{\"tab\":\"military\"}"},
                new(){Name="view_panel",Id="e",ArgumentsJson="{\"tab\":\"empire\"}"}};
            if(mode=="mutating")calls[3].Name="move_army";
            if(mode=="second-preview")calls[3].Name="battle_preview";
            var history=new List<LlmChatMessage>{new(){Role="assistant",
                ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(calls)}};
            for(int i=0;i<calls.Count;i++)
            {
                var c=calls[i];
                var result=i==2?read(v,c,reply(v,false,false)):
                    new ToolProcessOutcome(true,"Synthetic observation "+i,new(),v);
                var t=ticket(v,c,result,23,null);t.Round=8;
                if(i==2)Assert(h.Record(t,v,result,result.Feedback,i+1),"Missing original refused preview");
                if(i==1 && mode=="before-sha")t.Delivery=t.Delivery! with{BodySha256=new string('0',64)};
                if(i==3)switch(mode)
                {
                    case "action":t.OrderRows=1;break;
                    case "receipt":t.ReceiptId="r";break;
                    case "pending":t.PendingVerification=true;break;
                    case "seat":t.EmpireIndex=1;break;
                    case "sequence":t.ProviderCallSequence=24;break;
                    case "round":t.Round=7;break;
                    case "declined":t.Succeeded=false;break;
                    case "unclocked":t.Delivery=null;break;
                    case "timestamp":t.TimestampUtc=v.Meta.CapturedAtUtc.AddTicks(-1);break;
                    case "other-observation":t.Delivery=t.Delivery! with{ReturnedObservation=40};break;
                    case "other-frame":t.Delivery=t.Delivery! with{InputFrame=32};break;
                    case "other-capture":t.Delivery=t.Delivery! with{InputCapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1)};break;
                }
                if(mode!="gap" || i!=1)g.Observe(t,v,result,i+1,mode!="wake");
                history.Add(new(){Role="tool",Name=c.Name,ToolCallId=c.Id,Content=result.Feedback});
            }
            string clock=$"[T62 E{seat} turn response 9/80] 72 response(s) left including this one.";
            var last=history[^1];last.HostClock=(last.Content!.Length+2,clock);last.Content+="\n\n"+clock;
            switch(mode)
            {
                case "rewritten-route":history[2].Content+="X";break;
                case "rewritten-preview":history[3].Content="X"+history[3].Content![1..];break;
                case "rewritten-panel":history[4].Content+="X";break;
                case "rewritten-tail":last.Content="X"+last.Content![1..];break;
                case "wrong-option":history[0].ToolCalls![1].ArgumentsJson+=" ";break;
                case "wrong-preview":history[0].ToolCalls![2].ArgumentsJson=call(false,500,1,"c",null).ArgumentsJson;break;
                case "duplicate":history.Insert(0,history[1]);break;
                case "clock-copy":last.HostClock=null;break;
                case "advisory":last.Content+=" Notice";break;
                case "limit":last.HostLimit="closing";break;
                case "before-clock":history[4].HostClock=last.HostClock;break;
                case "reordered":(history[1],history[2])=(history[2],history[1]);break;
                case "new-view":v.Meta.SeatObservationSequence++;break;
                case "new-origin":
                    v.Military.OwnArmies[0].TileIndex=v.Military.OwnArmies[0].Column=4;
                    v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;v.Map.ExploredHexTiles[4].VisibleArmyGuid=33;
                    break;
                case "hidden":v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";break;
                case "new-roster":v.Military.OwnArmies[0].Units[0].UnitGuid=987;break;
                case "stale-contact":v.Military.VisibleForeignArmies[0].ArmyGuid=888;break;
            }
            var palette=menu(v);
            string wire=JsonSerializer.Serialize(history),before=JsonSerializer.Serialize(palette);
            Assert(h.NextMenu(palette,v,history,seat,62,9,80)==null,"Message text supplied its own proof");
            var next=h.NextMenu(palette,v,history,seat,62,9,80,g);
            Assert(before==JsonSerializer.Serialize(palette) && wire==JsonSerializer.Serialize(history),"Input mutation");
            if(mode!="valid"){Assert(next==null,"Mixed read group incorrectly accepted "+mode);return;}
            Assert(next!=null && description(next).StartsWith(description(palette),StringComparison.Ordinal),"Missing menu");
            string hint=description(next!)[description(palette).Length..];
            Assert(hint.Length<=300 && hint.Contains("T62 R8 F33") && hint.Contains("own army 33 (NotAdjacent)") &&
                hint.Contains("range:33:1") && hint.Contains("AttackRange") && hint.Contains("Bombardment") &&
                !new[]{"500","77","move_army","attack(","battle:","acceptHostileAtDestination"}.Any(s=>hint.Contains(s)),
                "Legality, movement, weapon, or pair confusion.");
            Assert(h.NextMenu(next!,v,history,seat,62,9,80,g)==null &&
                h.NextMenu(palette,v,history,seat,62,10,80,g)==null,"Repeated or stale cue");
            // A confirmed matchup for another army must not clear the unresolved pair,
            // even when the foreign selector is identical.
            var later=live(44,seat);later.Meta.Turn=62;
            var fresh=call(false,500,1,"different",null);
            fresh.ArgumentsJson=fresh.ArgumentsJson.Replace("\"33\"","\"77\"",StringComparison.Ordinal);
            var success=reply(later,false,true);success.AttackerArmyGuid=77;success.AttackerTileIndex=4;
            var r=read(later,fresh,success);
            var tag=ticket(later,fresh,r,28,null);tag.Round=10;
            var opening=live(61,seat);opening.Meta.Turn=63;
            Assert(r.Succeeded && h.Record(tag,later,r,r.Feedback,1) &&
                h.Opening(null,opening,seat,63)?.Single().Contains("city center 0, army 1")==true,
                "Other army resolved the original pair.");
        }
        run("R281 preview between routes and panels keeps each seat, selected army and signed messages separate",()=>{
            for(int i=0;i<4;i++)Exercise("valid",i);
        });
        foreach(string mode in new[]{"mutating","second-preview","before-sha","action","receipt","pending","seat",
            "sequence","round","declined","unclocked","timestamp","other-observation","other-frame","other-capture",
            "gap","wake","rewritten-route","rewritten-preview","rewritten-panel","rewritten-tail","wrong-option",
            "wrong-preview","duplicate","clock-copy","advisory","limit","before-clock","reordered","new-view",
            "hidden","new-roster","stale-contact","new-origin"})
            run("R281 refuses mixed preview history "+mode,()=>Exercise(mode));
    }
}
