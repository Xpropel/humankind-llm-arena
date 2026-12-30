using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNegotiationAlert286Tests(Action<string,Action> run)
    {
        static SurrenderPropositionDto Draft(int peer=2)=>new(){
            WinnerEmpireIndex=1,LoserEmpireIndex=peer,EmpireToFill=1,Status="None",
            EditorSlot="ForcedOtherToSurrenderProposition",ReceivesEdits=true,WinnerWarScore=15};
        static MajorDiplomaticRelationDto Major(int peer=2)=>new(){
            OtherEmpireIndex=peer,OtherIsAlive=true,IsAtWar=true,DiplomaticState="War",
            WarStartingTurn=120,WarInitiatorEmpireIndex=1,
            Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=peer,EffectiveState="War",
                RelationState="War",SurrenderSlotsRead=true,DemandSourcesRead=true,CrisisStatus="None"}};
        static (EmpireCompleteHumanView v, NegotiationUpdates state, List<string> log) Create(bool pair=false)
        {
            var v=NegotiationView();
            v.Meta.BridgeVersion="0.6.20";
            v.Diplomacy.MajorRelations=[Major()];
            v.Diplomacy.SurrenderPropositions=[Draft()];
            if(pair)
            {
                v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
                v.Diplomacy.MajorRelations.Add(Major(3));
                v.Diplomacy.SurrenderPropositions.Add(Draft(3));
            }
            var state=new NegotiationUpdates();state.Seed(v);
            v.Meta.SandboxFrame++;
            return (v,state,new());
        }
        static bool Closed(string line)=>line.Contains("no longer open") || line.Contains("task has ended")
            || line.Contains("Ignore its earlier");
        static bool Unclear(string line)=>line.Contains("not fully verified") && line.Contains("Do not retry")
            && line.Contains("diplomacy") && !Closed(line);
        foreach(string kind in new[]{"partial","unknown","unscoped","wrong-viewer","wrong-peer","duplicated","absent",
            "contradiction","unclear-war","missing-terms","blocker","missing-slot"})
        {
            run("R286 an unavailable surrender read cannot end a task "+kind,()=>
            {
                var (v,state,log)=Create();
                var peers=v.Diplomacy.MajorRelations;
                var r=peers[0];var c=r.Conflict!;
                v.Diplomacy.SurrenderPropositions.Clear();
                switch(kind)
                {
                    case "partial":c.SurrenderSlotsRead=false;break;
                    case "unknown":c.SurrenderSlotsRead=null;break;
                    case "unscoped":r.Conflict=null;break;
                    case "wrong-viewer":c.ViewerEmpireIndex=2;break;
                    case "wrong-peer":c.PartnerEmpireIndex=3;break;
                    case "duplicated":peers.Add(Major());break;
                    case "absent":peers.Clear();break;
                    case "contradiction":c.RelationState="Peace";break;
                    case "unclear-war":r.IsAtWar=null;break;
                    case "missing-terms":v.Diplomacy.SurrenderPropositions=null!;break;
                    case "blocker":v.Meta.MandatoryTurnBlockers.Add(new(){Category="SurrenderTerms",ReferenceId="2"});break;
                    case "missing-slot":var row=Draft();row.EditorSlot=null;v.Diplomacy.SurrenderPropositions.Add(row);break;
                }
                state.Update(v,log);state.Update(v,log);
                Assert(log.Count==1 && Unclear(log[0]) && log[0].Contains("E2"),"An uncertain negotiation was closed or silently forgotten.");
                v.Meta.SandboxFrame++;v.Meta.MandatoryTurnBlockers.Clear();
                v.Diplomacy.MajorRelations=[Major()];v.Diplomacy.SurrenderPropositions=[];
                state.Update(v,log);state.Update(v,log);
                Assert(log.Count==2 && Closed(log[1]),"Complete read did not resolve the original task once.");
            });
        }
        run("R286 partial peer read does not block a different closed draft or expose a rival editor",()=>
        {
            var (v,state,log)=Create(true);
            var peer=v.Diplomacy.MajorRelations[0];peer.Conflict!.SurrenderSlotsRead=false;
            v.Diplomacy.SurrenderPropositions.Clear();var hidden=Draft();hidden.EmpireToFill=2;
            v.Diplomacy.SurrenderPropositions.Add(hidden);
            state.Update(v,log);
            Assert(log.Count==2 && log.Count(s=>s.Contains("E3") && Closed(s))==1 &&
                log.Count(s=>s.Contains("E2") && Unclear(s) && !s.Contains("force") && !s.Contains("15"))==1,
                "A private editor leaked or the independent peer alert disappeared.");
            v.Meta.SandboxFrame++;v.Diplomacy.SurrenderPropositions=[Draft()];
            peer.Conflict!.SurrenderSlotsRead=true;state.Update(v,log);state.Update(v,log);
            Assert(log.Count==3 && log.Last().Contains("force draft is open") && !Closed(log.Last()),
                "A recovered task was never confirmed.");
        });
        run("R286 valid complete peace may close a draft but cannot prove settlement by disappearance",()=>
        {
            var (v,state,log)=Create();
            var peer=v.Diplomacy.MajorRelations[0];var c=peer.Conflict!;
            peer.DiplomaticState=c.EffectiveState=c.RelationState="Peace";
            peer.IsAtWar=false;c.SurrenderSlotsRead=null;
            v.Diplomacy.SurrenderPropositions.Clear();
            state.Update(v,log);state.Update(v,log);
            Assert(log.Count==1 && Closed(log[0]) && !log[0].Contains("accepted"),"Postwar recovery was suppressed.");
        });
        run("R286 preserve visible terms across two snapshots of partial negotiation data",()=>
        {
            var (v,state,log)=Create();var c=v.Diplomacy.MajorRelations[0].Conflict!;
            c.SurrenderSlotsRead=false;
            v.Diplomacy.SurrenderPropositions[0].WinnerWarScore=18;
            state.Update(v,log);v.Diplomacy.SurrenderPropositions.Clear();state.Update(v,log);
            Assert(log.Count==1 && Unclear(log[0]),"Partial rows replaced the last readable baseline.");
            v.Diplomacy.SurrenderPropositions=[Draft()];c.SurrenderSlotsRead=true;
            state.Update(v,log);
            Assert(log.Count==2 && log.Last().Contains("draft is open"),"Valid same-key recovery was hidden.");
        });
        run("R286 duplicate surrender slots isolate ambiguity to one peer",()=>
        {
            var (v,state,log)=Create(true);
            v.Diplomacy.SurrenderPropositions=[Draft(),Draft()];
            state.Update(v,log);
            Assert(log.Count==2 && log.Any(s=>Unclear(s) && s.Contains("E2")) &&
                log.Any(s=>Closed(s) && s.Contains("E3")),"A duplicate suppressed all diplomatic feedback.");
        });
        run("R286 a stale or wrong-scope observation does not consume the current draft",()=>
        {
            var (v,state,log)=Create();v.Diplomacy.SurrenderPropositions.Clear();
            v.Meta.SandboxFrame-=2;state.Update(v,log);
            v.Meta.SandboxFrame+=3;v.Meta.BridgeVersion="0.6.19";state.Update(v,log);
            v.Meta.BridgeVersion="0.6.20";v.Meta.Turn++;state.Update(v,log);
            Assert(log.Count==0,"A stale or different negotiation retired a task.");
            v.Meta.Turn--;state.Update(v,log);Assert(log.Count==1 && Closed(log[0]),"The current draft was discarded.");
        });

        run("R286 ending the voluntary slot never dismisses the mandatory forced editor",()=>
        {
            var (v,state,log)=Create();
            var forced=v.Diplomacy.SurrenderPropositions[0];forced.ReceivesEdits=false;
            var voluntary=Draft();voluntary.WinnerEmpireIndex=2;voluntary.LoserEmpireIndex=1;
            voluntary.EditorSlot="CurrentSurrenderToOtherProposition";
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="SurrenderTerms",ReferenceId="2"});
            v.Diplomacy.SurrenderPropositions.Add(voluntary);state.Seed(v);
            v.Meta.SandboxFrame++;v.Diplomacy.SurrenderPropositions.Remove(voluntary);forced.ReceivesEdits=true;
            state.Update(v,log);
            Assert(log.Any(s=>s.Contains("voluntary") && s.Contains("no longer open")) &&
                log.All(s=>!s.Contains("Ignore") && !s.Contains("task has ended")) &&
                log.Any(s=>s.Contains("force draft is open")),"A surviving forced draft lost its mandatory prompt.");
        });
        run("R286 a peer with an inactive forced slot receives no editing instruction for that slot",()=>
        {
            var (v,state,log)=Create();
            var forced=v.Diplomacy.SurrenderPropositions[0];forced.ReceivesEdits=false;
            var voluntary=Draft();voluntary.WinnerEmpireIndex=2;voluntary.LoserEmpireIndex=1;
            voluntary.EditorSlot="CurrentSurrenderToOtherProposition";
            v.Diplomacy.SurrenderPropositions.Add(voluntary);
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="SurrenderTerms",ReferenceId="2"});
            state.Update(v,log);
            Assert(log.Count(s=>s.Contains("read-only") && s.Contains("force") && !s.Contains("before editing"))==1,
                "A blocked editor was advertised as writable.");
        });
        run("R286 recovery from a partial first view announces the visible task once",()=>
        {
            foreach(bool delayed in new[]{false,true})
            {
                var (v,state,log)=Create();
                var c=v.Diplomacy.MajorRelations[0].Conflict!;
                c.SurrenderSlotsRead=false;state.Seed(v);
                if(delayed){v.Meta.SandboxFrame++;state.Update(v,log);state.Update(v,log);}
                v.Meta.SandboxFrame++;c.SurrenderSlotsRead=true;
                state.Update(v,log);state.Update(v,log);
                Assert(log.Count==(delayed?2:1) && log.Last().Contains("draft is open") &&
                    (!delayed || Unclear(log[0])),"An initially partial draft was never resolved.");
            }
        });
        run("R286 same slot replacement after a gap does not cancel the new forced decision",()=>
        {
            var (v,state,log)=Create();var c=v.Diplomacy.MajorRelations[0].Conflict!;
            v.Diplomacy.SurrenderPropositions[0].OfferReference=new string('1',64);
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="SurrenderTerms",ReferenceId="2"});
            state.Seed(v);c.SurrenderSlotsRead=false;v.Diplomacy.SurrenderPropositions.Clear();
            v.Meta.SandboxFrame++;state.Update(v,log);
            var replacement=Draft();replacement.OfferReference=new string('2',64);
            v.Diplomacy.SurrenderPropositions.Add(replacement);c.SurrenderSlotsRead=true;
            v.Meta.SandboxFrame++;state.Update(v,log);state.Update(v,log);
            Assert(log.Count==2 && Unclear(log[0]) && log[1].Contains("force draft is open") &&
                log.All(s=>!Closed(s) && !s.Contains(replacement.OfferReference)),"A replacement was mistaken for a closed task.");
        });

        run("R286 a missing or incomplete territory row cannot consume the prior negotiation",()=>
        {
            foreach(string kind in new[]{"missing","hole","duplicate","missing-included","contradictory"})
            {
                var (v,state,log)=Create();var row=v.Diplomacy.SurrenderPropositions[0];
                switch(kind)
                {
                    case "missing":row.TerritoryTerms=null!;break;
                    case "hole":row.TerritoryTerms=[null!];break;
                    case "duplicate":row.TerritoryTerms=[new(){TerritoryIndex=4},new(){TerritoryIndex=4}];break;
                    case "missing-included":row.IncludedTerritoryIndices=null!;break;
                    case "contradictory":row.IncludedTerritoryIndices=[4];break;
                }
                state.Update(v,log);state.Update(v,log);
                Assert(log.Count==1 && Unclear(log[0]),"A malformed territorial proposal was trusted.");
                v.Diplomacy.SurrenderPropositions=[Draft()];v.Meta.SandboxFrame++;
                state.Update(v,log);
                Assert(log.Count==2 && log.Last().Contains("draft is open"),"Did not recover the visible draft.");
            }
        });
    }
}
