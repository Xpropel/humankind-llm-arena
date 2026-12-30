using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR277PreviewMenuChecks(Action<string,Action> run,
        Func<bool,int,EmpireCompleteHumanView> view,Func<bool,ulong,int,string,bool?,LlmToolCall> call,
        Func<EmpireCompleteHumanView,bool,bool,BattlePreviewDto> reply,
        Func<EmpireCompleteHumanView,LlmToolCall,BattlePreviewDto,ToolProcessOutcome> read,
        Func<EmpireCompleteHumanView,LlmToolCall,ToolProcessOutcome,long,string?,ToolCallAuditLine> ticket)
    {
        EmpireCompleteHumanView Live(int frame=24,int seat=2)
        {
            var v=view(false,seat);
            v.Meta.SandboxFrame=frame;
            v.Meta.SeatObservationSequence=frame+7;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            var a=v.Military.OwnArmies.Single();
            a.State="Idle";a.UnitsTotalCount=a.Units.Count;
            a.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false};
            v.Military.OwnArmies.Add(new(){ArmyGuid=77,OwnerEmpireIndex=seat,State="Idle",TileIndex=4,
                Column=4,Row=0,IsLocked=false,UnitsTotalCount=1,Units={new(){UnitGuid=771}},
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false}});
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            v.Map.ExploredHexTiles.Add(new(){TileIndex=4,Column=4,Row=0,VisibilityState="LiveVisible",VisibleArmyGuid=77});
            return v;
        }

        static DynamicToolPaletteSnapshot Menu(EmpireCompleteHumanView v)
        {
            JsonObject Tool(string name)=>JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[name].OpenAiDefinition)!.AsObject();
            var menu=new DynamicToolPaletteSnapshot{ActiveToolNames=["view_panel","battle_preview"],
                OpenAiTools=[Tool("view_panel"),Tool("battle_preview")]};
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(menu,v);
            return menu;
        }
        static JsonNode Field(DynamicToolPaletteSnapshot menu)=>((JsonObject)menu.OpenAiTools[1])
            ["function"]!["parameters"]!["properties"]!["maxTurns"]!;
        static string Text(DynamicToolPaletteSnapshot menu)=>Field(menu)["description"]!.GetValue<string>();
        static string? Hint(BattlePreviewIssues h,EmpireCompleteHumanView v,List<LlmChatMessage> rows,int round=9)
        {
            var m=Menu(v);
            var next=h.NextMenu(m,v,rows,v.Meta.EmpireIndex,v.Meta.Turn,round,80);
            if(next==null)return null;
            Assert(Text(next).StartsWith(Text(m),StringComparison.Ordinal),"Overwrote preview guidance.");
            return Text(next)[Text(m).Length..];
        }

        // Use the original typed preview fixture and commit logic. Two equal replies
        // in one batch have different call IDs, slots, origins and input selectors.
        List<LlmChatMessage> Issue(BattlePreviewIssues h,EmpireCompleteHumanView v,int round=8,long seq=52,
            int horizon=2,bool dual=false,Action<BattlePreviewDto>? alter=null,bool? option=null)
        {
            var calls=new List<LlmToolCall>();
            var rows=new List<LlmChatMessage>{new(){Role="assistant",ToolCalls=calls}};
            if(!dual)
            {
                foreach(string name in new[]{"map_hex","inspect_definition"})
                {
                    calls.Add(new(){Name=name,Id=name+seq});
                    rows.Add(new(){Role="tool",Name=name,ToolCallId=name+seq,Content="unrelated"});
                }
            }
            foreach(int id in dual ? new[]{77,33} : new[]{33})
            {
                var c=call(false,500,horizon,"p"+seq+"-"+id,option);
                var p=reply(v,false,false);
                if(id==77){
                    c.ArgumentsJson=c.ArgumentsJson.Replace("\"33\"","\"77\"",StringComparison.Ordinal);
                    p.AttackerArmyGuid=77;p.AttackerTileIndex=4;
                }
                alter?.Invoke(p);
                var r=read(v,c,p);
                Assert(!r.Succeeded && r.PreviewIssue!=null && !r.Feedback.Contains("Past preview"),
                    "Synthetic read lost its original withholding boundary.");
                calls.Add(c);
                var t=ticket(v,c,r,seq,null);t.Round=round;
                Assert(h.Record(t,v,r,r.Feedback,calls.Count),"Signed preview receipt rejected.");
                rows.Add(new(){Role="tool",Name=c.Name,ToolCallId=c.Id,Content=r.Feedback});
            }
            string clock=$"[T{v.Meta.Turn} E{v.Meta.EmpireIndex} turn response {round+1}/80] {80-round} response(s) left including this one.";
            var last=rows[^1];
            last.HostClock=(last.Content!.Length+2,clock);
            last.Content+="\n\n"+clock;
            return rows;
        }

        RunReadGroup281(run,Live,Menu,Text,call,reply,read,ticket);
        RunPreviewIdentity282(run,Live,Menu,Text,call,reply,read,ticket);
        foreach(bool cityFirst in new[]{false,true})
        run("R281 distinct army and city approaches share no menu cue, city first "+cityFirst,()=>{
            var v=Live(27);v.Meta.SeatObservationSequence=40;
            var h=new BattlePreviewIssues();var group=new BattlePreviewIssues.ReadGroup();
            var calls=new List<LlmToolCall>();
            var rows=new List<LlmChatMessage>{new(){Role="assistant",ToolCalls=calls}};
            string? pair=null;
            foreach(bool city in new[]{cityFirst,!cityFirst}){
                var c=call(city,city?9501UL:500UL,3,city?"center":"formation",null);
                var result=read(v,c,reply(v,city,false));
                var text=result.Feedback;
                Assert(!result.Succeeded && result.ErrorCode=="BattlePreviewUnavailable" &&
                    result.PreviewIssue is {Resolved:false} mark && mark.City==city && mark.Pair!=pair &&
                    result.AuditedActions.Count==0 && text.Contains("NotAdjacent") &&
                    text.Contains("The city selector targets the city center.")==city &&
                    text.Contains("Neither a path nor a blocker is established.")!=city &&
                    !text.Contains("district/city tile instead") && !text.Contains("rejects direct") &&
                    !text.Contains("targetDistrictId") && !text.Contains("9501") && !text.Contains("9701"),
                    "Mixed or inferred selector-specific reason.");
                pair=result.PreviewIssue!.Pair;
                calls.Add(c);
                var t=ticket(v,c,result,14,null);t.Round=8;
                group.Observe(t,v,result,calls.Count,true);
                Assert(h.Record(t,v,result,text,calls.Count),"Preview ticket not committed.");
                rows.Add(new(){Role="tool",Name=c.Name,ToolCallId=c.Id,Content=text});
            }
            const string clock="[T55 E2 turn response 9/80] 72 response(s) left including this one.";
            var tail=rows[^1];tail.HostClock=(tail.Content!.Length+2,clock);tail.Content+="\n\n"+clock;
            var next=Menu(v);
            string before=JsonSerializer.Serialize(rows);
            Assert(!group.Complete && h.NextMenu(next,v,rows,2,55,9,80,group)==null &&
                Hint(h,v,rows)==null && JsonSerializer.Serialize(rows)==before,
                "A single army cue escaped the two-selector batch.");
            string note=h.Opening(null,view(true,2),2,56)?.Single()??"";
            Assert(note.Contains("city center 1, army 1") && !note.Contains("9501") &&
                !note.Contains("500") && !note.Contains("33"),"Cross-target clearing or disclosure.");
        });
        run("R277 preview menu preserves bodies and separates own armies under a repeated enemy selector",()=>{
            for(int seat=0;seat<4;seat++)
            {
                var h=new BattlePreviewIssues();
                var v=Live(seat:seat);
                var first=Issue(h,v);
                string? hint=Hint(h,v,first);
                Assert(hint!=null && hint.Contains("T55 R8 F24") && hint.Contains("army IDs 33.") &&
                    !hint.Contains("same IDs") && !hint.Contains("500"),"Incorrect first read or leaked target.");
                var next=Live(50,seat);var rows=Issue(h,next,13,61,1,true);
                string before=JsonSerializer.Serialize(rows);
                var palette=Menu(next);
                string pristine=JsonSerializer.Serialize(palette);
                var changed=h.NextMenu(palette,next,rows,seat,55,14,80);
                Assert(changed!=null && !ReferenceEquals(changed,palette) &&
                    ReferenceEquals(changed.OpenAiTools[0],palette.OpenAiTools[0]) &&
                    changed.ActiveToolNames.SequenceEqual(palette.ActiveToolNames) &&
                    !ReferenceEquals(changed.OpenAiTools[1],palette.OpenAiTools[1]),"Menu isolation.");
                string note=Text(changed!)[Text(palette).Length..];
                Assert(note.Contains("T55 R13 F50") && note.Contains("army IDs 77, 33 (same IDs also unconfirmed in R8") &&
                    note.Contains("different requested horizon") && note.Contains("map_route") && note.Length<=300 &&
                    !note.Contains("500") && !note.Contains("2599") && !note.Contains("targetArmyId") &&
                    !note.Contains("battle:") && !note.Contains("attack(") && !note.Contains("blocked"),
                    "Different actor, inferred obstacle, stale war, hidden target or order suggestion.");
                Assert(JsonSerializer.Serialize(palette)==pristine && JsonSerializer.Serialize(rows)==before &&
                    h.NextMenu(changed!,next,rows,seat,55,14,80)==null &&
                    h.NextMenu(palette,next,rows,seat,55,15,80)==null &&
                    h.NextMenu(palette,next,rows,seat,55,14,14)==null,
                    "Mutation, duplicate or late cue.");
                Assert(h.Opening(null,view(true,seat),seat,56)?.Single().Contains("city center 0, army 2")==true,
                    "The original anonymous history changed.");
            }
        });

        void Guard(string name,Action<EmpireCompleteHumanView,List<LlmChatMessage>,DynamicToolPaletteSnapshot> change)
            =>run("R277 preview menu excludes "+name,()=>{
                var h=new BattlePreviewIssues();var v=Live();var rows=Issue(h,v);var menu=Menu(v);
                change(v,rows,menu);
                Assert(h.NextMenu(menu,v,rows,2,55,9,80)==null,"Unverified cue.");
            });
        Guard("different load",(v,r,m)=>v.Meta.LoadId+="y");
        Guard("different game",(v,r,m)=>v.Meta.GameId+="y");
        Guard("different viewer",(v,r,m)=>v.Meta.EmpireIndex=1);
        Guard("different turn",(v,r,m)=>v.Meta.Turn++);
        Guard("different frame",(v,r,m)=>v.Meta.SandboxFrame++);
        Guard("same frame other observation",(v,r,m)=>v.Meta.SeatObservationSequence++);
        Guard("different timestamp",(v,r,m)=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1));
        Guard("partial",(v,r,m)=>v.UnavailableSections.Add("Domain9.Military"));
        Guard("hidden",(v,r,m)=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        Guard("marker conflict",(v,r,m)=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=0);
        Guard("duplicate marker",(v,r,m)=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=500);
        Guard("stale location",(v,r,m)=>v.Military.VisibleForeignArmies[0].Column++);
        Guard("invisible",(v,r,m)=>v.Military.VisibleForeignArmies[0].IsInvisible=true);
        Guard("another owner",(v,r,m)=>v.Military.VisibleForeignArmies[0].OwnerEmpireIndex=0);
        Guard("duplicate contact",(v,r,m)=>v.Military.VisibleForeignArmies.Add(v.Military.VisibleForeignArmies[0]));
        Guard("other actor roster",(v,r,m)=>v.Military.OwnArmies[0].Units[0].UnitGuid=999);
        Guard("battle lock",(v,r,m)=>v.Military.OwnArmies[0].IsLocked=true);
        Guard("battle now",(v,r,m)=>v.Military.ActiveBattles.Add(new(){BattleGuid=999}));
        Guard("bad echo",(v,r,m)=>r[0].ToolCalls![2].ArgumentsJson+=" ");
        Guard("bad id",(v,r,m)=>r[3].ToolCallId="not the original");
        Guard("prior duplicate",(v,r,m)=>r.Insert(0,r[3]));
        Guard("permutation",(v,r,m)=>{
            var c=r[0].ToolCalls!;(c[0],c[2])=(c[2],c[0]);(r[1],r[3])=(r[3],r[1]);
        });
        Guard("changed body",(v,r,m)=>r[3].Content="X"+r[3].Content![1..]);
        Guard("false clock",(v,r,m)=>r[3].HostClock=null);
        Guard("extra material",(v,r,m)=>r[3].Content+="quoted text");
        Guard("excluded panel",(v,r,m)=>m.ExcludedToolsWithReason["view_panel"]="fixture");
        Guard("missing preview",(v,r,m)=>m.ActiveToolNames.RemoveAt(1));
        Guard("stale schema",(v,r,m)=>Field(m)["description"]="old");
        Guard("duplicate tool",(v,r,m)=>{m.ActiveToolNames.Add("battle_preview");m.OpenAiTools.Add(m.OpenAiTools[1]);});

        run("R277 prior selectors cannot substitute for a changed horizon on the same pair",()=>{
            foreach(string kind in new[]{"identical","different seat","late sample","different roster","extra option"})
            {
                var h=new BattlePreviewIssues();
                var v=Live(seat:kind=="different seat"?1:2);
                if(kind=="different roster")v.Military.OwnArmies[0].Units[0].UnitGuid=3131;
                Issue(h,v,option:kind=="extra option"?true:null);
                var newer=Live(kind=="late sample"?24:50);
                var rows=Issue(h,newer,13,61,kind=="identical"?2:1);
                string? text=Hint(h,newer,rows,14);
                Assert(text!=null && !text.Contains("same IDs"),"False historical linkage.");
            }
        });
        run("R277 altered response owners and options do not establish a menu fact",()=>{
            foreach(string kind in new[]{"wrong owner","wrong result cell","extra option","text alone"})
            {
                var h=new BattlePreviewIssues();var v=Live();
                var rows=Issue(h,v,alter:p=>{
                    if(kind=="wrong owner")p.DefenderEmpireIndex=0;
                    if(kind=="wrong result cell")p.BattleColumn++;
                },option:kind=="extra option"?false:null);
                if(kind=="text alone")h=new();
                Assert(Hint(h,v,rows)==null,"Unauthenticated preview evidence.");
            }
        });
    }
}
