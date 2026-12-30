using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunContinuationFlags283(Action<string,Action> run)
    {
        const string yes=" [CanFurtherGoToAction=True]", no=" [CanFurtherGoToAction=False]";
        const string field="CanFurtherGoToAction=";
        const string guide="CanFurtherGoToAction marks the current continuation group.";
        static EmpireCompleteHumanView View()
        {
            var v=Batch2BaseView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.GameId="fixture";m.LoadId="one";m.EmpireGuid=33;m.WorldSeed=null;
            m.WorldWidth=76;m.WorldHeight=43;m.Turn=15;m.SandboxFrame=41;m.SeatObservationSequence=29;
            m.IsAlive=true;m.IsReady=false;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(71);
            v.UnavailableSections=[];v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];
            var mil=v.Military;
            mil.OwnArmies=[];mil.OwnArmiesTotalCount=mil.OwnArmyCount=2;
            mil.VisibleForeignArmies=[];mil.OwnSquadrons=[];mil.ActiveBattles=[];
            for(int i=0;i<2;i++){
                int col=11+i;
                var a=new ArmyCompleteState{OwnerEmpireIndex=0,ArmyGuid=(ulong)(101+i),Column=col,Row=4,
                    TileIndex=304+col,TerritoryIndex=3,State="Idle",IsLocked=false,IsRetreating=false,IsAutoExplore=true,
                    GoToDestinationTileIndex=304+col+4,GoToDestinationTurn=i,
                    MovementSpeed=4,UnitsTotalCount=1,HealthRatio=1,CombatStrength=10,
                    OwnCondition=new(){AwakeState="Awake",IsLockedByBattle=false,OwnRosterVerified=true,
                        HasGoToAction=true,CanFurtherGoToAction=i==0},
                    Units=[new(){UnitGuid=(ulong)(201+i),DefinitionName="Unit_Era1_Scout",
                        HealthRatio=1,MovementRatio=1,MovementRatioExact=1,CombatStrength=10}]};
                mil.OwnArmies.Add(a);
                v.Map.ExploredHexTiles.Add(new(){TileIndex=a.TileIndex,Column=col,Row=4,TerritoryIndex=3,
                    VisibilityState="LiveVisible",VisibleArmyGuid=a.ArmyGuid,TerrainType="TerrainType_StoneField"});
            }
            return v;
        }
        var manuals=Batch2Manuals();
        string Hud(EmpireCompleteHumanView v,bool opening=true)=>TurnPromptAssembler.AssembleWithReport(
            v,manuals,PromptBudgetPolicy.HighCapacity1M70,null,null,0,null,null,null,opening).PromptMarkdown;
        static string Row(string hud,ulong id)=>hud.Split('\n').Single(s=>
            s.StartsWith($"- **Own Army `armyId=\"{id}\"`** ",StringComparison.Ordinal)).TrimEnd('\r');
        static string Footer(int turn,int frame,int observation)=>
            $"\n- T{turn} E0 F{frame} O{observation} | CanFurtherGoToAction marks the current continuation group. Route flags alone do not confirm movement or arrival.";

        run("R283 distinguish current route controls on two automatic explorers without changing another section",()=>{
            var v=View();
            var original=Hud(v,false);var text=Hud(v);
            Assert(Row(text,101)==Row(original,101)+yes && Row(text,102)==Row(original,102)+no &&
                Row(text,101).Contains("[DestinationTurn=0]") && !original.Contains(field) &&
                text.Replace(yes,"").Replace(no,"").Replace(Footer(15,41,29),"")==original,
                "Lost the roster, diplomatic text or an independent order on the HUD.");
            Assert(!text.Contains(" active GoTo (army") && !Batch2Prompt(v).Contains(field) &&
                ArmyReadinessOptions.Continuing(v) is [{ArmyGuid:101}],"Changed continuation scope.");
            string spec=JsonSerializer.Serialize(EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),true,false).OpenAiTools);
            var list=JsonDocument.Parse(spec).RootElement.EnumerateArray().Select(x=>x.GetProperty("function"))
                .Single(x=>x.GetProperty("name").GetString()=="army_upkeep")
                .GetProperty("parameters").GetProperty("properties").GetProperty("armyIds").GetProperty("examples");
            Assert(list.GetArrayLength()==1 && list[0].GetString()=="101","HUD and menu disagree.");
            v.Meta.Turn++;v.Meta.SeatObservationSequence++;v.Meta.SandboxFrame++;
            v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddMinutes(1);
            v.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction=false;
            v.Military.OwnArmies[1].OwnCondition.CanFurtherGoToAction=true;
            v.Military.OwnArmies[1].IsAutoExplore=false;
            var held=Hud(v);
            Assert(Row(held,101).Contains(no) && Row(held,102).Contains(yes) && held.Contains(Footer(16,42,30)) &&
                !held.Contains(Footer(15,41,29)),"A previous flag or movement claim leaked across observations.");
        });
        run("R283 route facts require all active rows and one coherent selection",()=>{
            Action<EmpireCompleteHumanView,ArmyCompleteState>[] changes=[
                (v,a)=>v.Meta.SeatObservationSequence=0,(v,a)=>v.Meta.WorldWidth=0,
                (v,a)=>v.Meta.EmpireGuid=0,(v,a)=>a.OwnCondition.CanFurtherGoToAction=null,
                (v,a)=>a.OwnCondition.HasGoToAction=null,(v,a)=>a.OwnCondition.HasGoToAction=false,
                (v,a)=>a.OwnCondition.OwnRosterVerified=false,(v,a)=>a.OwnCondition.IsLockedByBattle=true,
                (v,a)=>a.OwnerEmpireIndex=1,(v,a)=>a.ArmyGuid=101,(v,a)=>a.IsLocked=true,
                (v,a)=>a.GoToDestinationTileIndex=a.TileIndex,(v,a)=>a.GoToDestinationTurn=null,
                (v,a)=>a.GoToDestinationTileIndex=-1,(v,a)=>a.IsRetreating=true,
                (v,a)=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=0,
                (v,a)=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",
                (v,a)=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]),
                (v,a)=>a.Units[0].UnitGuid=201,(v,a)=>a.UnitsTotalCount++,
                (v,a)=>v.Military.OwnArmiesTotalCount++,(v,a)=>v.UnavailableSections.Add("Domain9.Military")
            ];
            string plain=Hud(View(),false);
            var rows=new List<(ArmyCompleteState Army,string Row)>();
            var method=typeof(TurnPromptAssembler).GetMethod("WithContinuationFlags",BindingFlags.Static|BindingFlags.NonPublic)!;
            int seq=0;
            foreach(var edit in changes){
                var v=View();rows.Clear();
                foreach(var a in v.Military.OwnArmies)rows.Add((a,Row(plain,a.ArmyGuid)));
                edit(v,v.Military.OwnArmies[1]);
                string applied=(string)method.Invoke(null,new object[]{v,plain,plain.Length+500,rows,new List<(string,string)>()})!;
                Assert(applied==plain,"Partial or ambiguous group rendered "+(++seq));
            }
        });
        run("R283 route flags spend only free characters after the original layout",()=>{
            var v=View();string plain=Hud(v,false);
            string first=Row(plain,101),second=Row(plain,102);
            var rows=v.Military.OwnArmies.Select(a=>(a,Row(plain,a.ArmyGuid))).ToList();
            var method=typeof(TurnPromptAssembler).GetMethod("WithContinuationFlags",BindingFlags.Static|BindingFlags.NonPublic)!;
            string Apply(string text,int budget)=>(string)method.Invoke(null,new object[]{
                v,text,budget,rows,new List<(string,string)>()})!;
            int extra=yes.Length+no.Length+Footer(15,41,29).Length;
            foreach(string suffix in new[]{""," | Units=1"}){
                string current=first+suffix+"\r\n"+second+suffix;
                string desired=first+yes+suffix+"\r\n"+second+no+suffix+Footer(15,41,29);
                Assert(Apply(current,current.Length+extra)==desired && Apply(current,current.Length+extra-1)==current &&
                    Apply(desired,desired.Length+500)==desired,"Military cap, duplicate flag or compact roster changed.");
            }
            foreach(var partial in new[]{plain.Replace(first,""),plain.Replace(second,second[..^2]),plain+"\n"+second,
                     plain.Replace(first,"bad "+first),plain.Replace(second,second+" ???")})
                Assert(Apply(partial,partial.Length+500)==partial,"Unexpected duplicate or cut row.");
            var type=typeof(TurnPromptAssembler).GetNestedType("HudDetailPlan",BindingFlags.NonPublic)!;
            var plan=Activator.CreateInstance(type,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{true},null)!;
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            ((List<(ArmyCompleteState,string)>)type.GetProperty("RouteRows",flags)!.GetValue(plan)!).AddRange(rows);
            string block=first+"\n"+second,layer="queue\n"+block+"\ndiplomacy";
            type.GetMethod("Consider",flags)!.Invoke(plan,new object[]{v,block,block.Length+extra,new List<(string,string)>()});
            string Finish(string text,long spare)=>(string)type.GetMethod("Finish",flags)!.Invoke(plan,new object[]{text,spare})!;
            var fitted=Finish(layer,extra);
            Assert(fitted.Length==layer.Length+extra && fitted.Contains(guide) && fitted.StartsWith("queue\n") &&
                fitted.EndsWith("\ndiplomacy") && Finish(layer,extra-1)==layer && Finish(layer,-1)==layer &&
                Finish(layer+"\n"+block,extra)==layer+"\n"+block && Finish(fitted,500)==fitted,
                "Existing diplomacy, queue or notebook budget was spent on route flags.");
        });
        run("R283 a prepared notebook expansion has priority over the optional complete route group",()=>{
            var v=View();
            string plain=Hud(v,false),first=Row(plain,101),second=Row(plain,102);
            var rows=v.Military.OwnArmies.Select(actor=>(actor,Row(plain,actor.ArmyGuid))).ToList();
            var type=typeof(TurnPromptAssembler).GetNestedType("HudDetailPlan",BindingFlags.NonPublic)!;
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var plan=Activator.CreateInstance(type,flags|BindingFlags.Public,null,new object[]{true},null)!;
            ((List<(ArmyCompleteState,string)>)type.GetProperty("RouteRows",flags)!.GetValue(plan)!).AddRange(rows);
            string block=first+"\n"+second,layer="## [L2.4] queue\n## [L2.9] military\n"+block+"\ndiplomacy";
            type.GetMethod("Consider",flags)!.Invoke(plan,new object[]{v,block,block.Length+480,new List<(string,string)>()});
            string Render(ThreeFragmentOpening? notes,long spare)=>
                (string)type.GetMethod("FinishAfterNotes",flags)!.Invoke(plan,[layer,spare,notes])!;
            string marked=Render(null,480);
            int extra=marked.Length-layer.Length;
            Assert(extra==yes.Length+no.Length+Footer(15,41,29).Length && extra is >0 and <286 &&
                marked.Contains(first+yes) && marked.Contains(second+no),"Route control did not bind both rows.");

            var policy=PromptBudgetPolicy.HighCapacity1M70;
            int cap=Math.Min(policy.SoftBudgetChars,policy.TargetUserPromptChars);
            string a=new('a',273),b=new('b',337),last=new('s',296),nl=Environment.NewLine;
            var book=new EmpireStrategicNotebookDto{EmpireIndex=0,GameId="fixture",LoadId="one",LastUpdatedTurn=14,
                CityAndEconomyPlan="Build",DiplomacyAndMilitaryLedger="Current",PinnedMilestones=["[T14] milestone"]};
            foreach(string s in new[]{a,b})EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(book,14,s,false);
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(book,14,last,true);
            v.MemoryScratchpad=new(){EmpireIndex=0,UpdatedTurn=14,StrategicGoals="[CITIES] Build",
                GrudgeAndPromiseLedger="Current",RecentTurnNotes=["[T14] "+a,"[T14] "+b]};
            var memory=StrategicNotebookPromptRenderer.RenderForPrompt(book,PromptVerbosity.Full,policy);
            string Pin(string s)=>ThreeFragmentOpening.FragmentPin(14,s)!;
            var offer=new ThreeFragmentOpening(Pin(a),Pin(b),Pin(last));
            string entry=book.TurnChronicle.Single();
            int delta=entry.Length-policy.ResolveL4ChronicleLimits(0).MaxChars;
            Assert(entry.Length==926 && delta==286 && !memory.Contains(entry),"Expected a shortened display only.");
            void Prepare(long outside,int level=0)=>typeof(ThreeFragmentOpening).GetMethod("Prepare",flags)!
                .Invoke(offer,[book,v,policy,true,level,memory,outside]);
            var profile=(LlmEndpointProfile)typeof(R280TwoNoteTests)
                .GetMethod("Profile",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,null)!;
            var budget=new EmpireTurnToolSession.SessionBudgetResolution(policy,393216,570784,"EqualBudgetResearch");
            foreach(var suffix in new[]{"",nl+"Existing footer"}){
                // With a suffix, even subtracting the notebook delta from the spare chars would be insufficient.
                int spare=delta+(suffix.Length==0?0:extra);
                string mail=nl+"## [L3.1] mail"+nl;
                mail+=new string('m',cap-spare-layer.Length-mail.Length-memory.Length-2*nl.Length)+nl;
                long outside=layer.Length+mail.Length+nl.Length;
                Prepare(outside);
                bool Accepted(string candidate){
                    string assembled=candidate+mail+memory+nl,user=assembled+suffix,original=user;
                    int offset=user.Length;
                    var tokens=new PromptTokenBreakdownDto{Turn=15,EmpireIndex=0,TotalChars=assembled.Length};
                    var report=PromptBudget.Measure(assembled);
                    report.SoftBudgetCharsOverride=policy.SoftBudgetChars;
                    report.TargetUserPromptCharsOverride=policy.TargetUserPromptChars;
                    List<LlmChatMessage> messages=[new(){Role="system",Content="S"},new(){Role="user",Content=user}];
                    bool ok=EmpireTurnToolSession.AcceptNotes(offer,v,profile,budget,1000000,
                        [new{type="function",function=new{name="view_panel"}}],messages,ref assembled,ref user,ref offset,tokens,ref report);
                    Assert(messages[1].Content==user && offset==user.Length && (ok?
                        user==original[..^(640+nl.Length+suffix.Length)]+entry+nl+suffix &&
                        user.Length<=cap && user.StartsWith(candidate+mail,StringComparison.Ordinal):
                        user==original),"Partial replacement or displaced mailbox.");
                    return ok;
                }
                string fitted=Render(offer,spare);
                Assert(fitted==layer && !Accepted(marked) && Accepted(fitted),
                    "Optional route labels displaced a fully validated note.");
                Prepare(outside,1);
                Assert(Render(offer,spare)==marked,"Discarded note plans suppressed a later rendering.");
                Prepare(outside+spare);
                Assert(Render(offer,spare)==marked,"A rejected note plan reserved space.");
            }
        });
    }
}
