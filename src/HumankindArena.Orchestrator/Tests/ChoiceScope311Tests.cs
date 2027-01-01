using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunChoiceScope311Tests(Action<string,Action> run)
    {
        const string tip="Each check covers one unit and target.";
        const string choose="battle:99:attacks:2:0";
        static EmpireCompleteHumanView Page()
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles.Single();
            b.Report.Units[0].IsRangedUnit=true;
            b.Report.Units.Add(new()
            {
                EmpireIndex=1,UnitGuid=45,BattleUnitGuid=89,TileIndex=1,Column=1,Row=0,
                BattleUnitState="Deployed",IsVisibleToViewer=true,CanMove=true,CanAttack=true,DefinitionName="peer",
                ViewerTurn=new(){IsDeployedAndIdle=true,IsTurnFinished=false}
            });
            b.BattleUnits.Add(new(){EmpireIndex=1,TileIndex=1,Column=1,Row=0,IsVisibleToViewer=true});
            return v;
        }
        static BattleCellResult Reply(BattleCellRequest q,int frame=333) => q.Unit==88
            ? new(){Selection=q,SandboxFrame=frame,ActorRestriction="OutOfSight",OutOfSight=true}
            : new(){Selection=q,SandboxFrame=frame,Action=q.Target.StartsWith("fort:",StringComparison.Ordinal)
                    ? TacticalRules.Breach:TacticalRules.Attack,Succeeded=true};

        static ToolProcessOutcome Read(EmpireCompleteHumanView v,Func<BattleCellRequest,BattleCellResult?> get,
            string key=choose,Func<IReadOnlyList<BattleCellRequest>,BattleCellResult?[]>? batch=null) =>
            LiveBattleCellPanel.ReadAsync(v,1,127,key,null,(q,_)=>Task.FromResult(get(q)),default,null,
                batch==null?null:(items,_)=>Task.FromResult<BattleCellResult?[]?>(batch(items))).GetAwaiter().GetResult();

        run("R311 attack preview distinguishes a blocked shot from a different shooter on the same contact",()=>
        {
            var v=Page();
            int inspected=0;
            var outcome=Read(v,q=>{inspected++;return Reply(q);});
            var text=outcome.Feedback;
            Assert(inspected==2 && outcome.Succeeded && outcome.AuditedActions.Count==0 &&
                text.Contains("88 → (2,0) OutOfSight") && text.Contains("89 → (2,0) attack_unit") &&
                text.Split("target=unit").Length==3 && text.Contains(tip) &&
                !text.Contains("88 → (2,0) attack_unit") && !text.Contains("target=wall"),text);
        });
        run("R311 attack preview keeps a masked sight denial local to one attacker across both transport modes",()=>
        {
            foreach (var (obstruction,mask,sight,known) in new (int?,string,bool,bool)[]
            {
                (null,"0x4",true,true),(1,"0x4",true,true),(3,"0x4",true,false),
                (1,"0x2",true,false),(1,"0x6",true,false),(1,"0x0",true,false),(1,"0x4",false,false)
            })
            {
                BattleCellResult Answer(BattleCellRequest q)
                {
                    var a=Reply(q);
                    if(q.Unit!=88)return a;
                    a.Action="";
                    a.ActionFailureMask=new() { EnumType="BattleAttackFailureFlags",MaskHex=mask,Names=["OutOfSight"] };
                    a.OutOfSight=sight;
                    a.LineOfSightObstructionTileIndex=obstruction;
                    return a;
                }
                var single=Read(Page(),Answer);
                var group=Read(Page(),_=>throw new InvalidOperationException("Unexpected fallback"),
                    batch:items=>items.Select(Answer).Cast<BattleCellResult?>().ToArray());
                string text=single.Feedback;
                Assert(single.Succeeded && group.Succeeded && text==group.Feedback &&
                    single.AuditedActions.Count==0 && group.AuditedActions.Count==0 &&
                    text.Contains("89 → (2,0) attack_unit") && !text.Contains("88 → (2,0) attack_unit") &&
                    text.Contains("88 → (2,0) OutOfSight")==known && text.Contains(tip)==known &&
                    text.Contains("Line of sight is blocked at (1,0)")==(known && obstruction==1) &&
                    text.Contains("88 → (2,0) unconfirmed")!=known && !text.Contains("(3,0)"),text);
            }
        });
        run("R311 attack preview binds unit and wall results independently on a defended tile",()=>
        {
            var v=Page();
            var b=v.Military.ActiveBattles.Single();
            var actor=b.Report.Units.Single(u=>u.BattleUnitGuid==89);
            actor.ViewerTurn.IsBreachUnit=true;
            actor.ViewerTurn.CannotAttackUnits=true;
            var cell=v.Map.ExploredHexTiles[2];
            cell.DistrictName="fortified";cell.TerritoryIndex=9;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=9,OwnerEmpireIndex=2});
            b.ViewerTurn.VisibleFortifications.Add(new(){EmpireIndex=2,TileIndex=2,HealthRatio=.5f});
            var read=Read(v,q=>Reply(q));
            var lines=read.Feedback.Split('\n');
            Assert(read.Succeeded && read.AuditedActions.Count==0 &&
                lines.Any(l=>l.StartsWith("88 → (2,0) OutOfSight") && l.Contains("target=unit")) &&
                lines.Any(l=>l.StartsWith("89 → (2,0) "+TacticalRules.Breach) && l.Contains("target=wall")) &&
                read.Feedback.Contains(tip),read.Feedback);
        });
        run("R311 attack preview rejects stale, hidden and malformed denials without exposing obstruction coordinates",()=>
        {
            for(int mode=0;mode<5;mode++)
            {
                var read=Read(Page(),q=>
                {
                    var reply=Reply(q);
                    if(q.Unit==88)
                    {
                        if(mode==0)reply.SandboxFrame=300;
                        if(mode==1)reply.LineOfSightObstructionTileIndex=3;
                        if(mode==2)reply.ActorRestriction="UntrustedFlag";
                        if(mode==3)return null;
                        if(mode==4)reply.Selection=new BattleCellRequest();
                    }
                    return reply;
                });
                var text=read.Feedback;
                Assert(read.Succeeded && text.Contains("88 → (2,0) unconfirmed") &&
                    text.Contains("89 → (2,0) attack_unit") && !text.Contains(tip) && !text.Contains("OutOfSight") &&
                    !text.Contains("UntrustedFlag") && !text.Contains("(3,0)") && read.AuditedActions.Count==0,text);
            }
        });
        run("R311 attack preview rejects a replaced view, clock or selection while requests are in flight",()=>
        {
            for(int mode=0;mode<10;mode++)
            {
                var v=Page();
                var b=v.Military.ActiveBattles.Single();
                var read=Read(v,_=>throw new InvalidOperationException("Unexpected fallback"),batch:items=>
                {
                    var results=items.Select(q=>(BattleCellResult?)Reply(q,338)).ToArray();
                    switch(mode)
                    {
                        case 0:v.Meta.SandboxFrame++;break;
                        case 1:v.Meta.SeatObservationSequence=999;break;
                        case 2:v.Meta.LoadId="new-load";break;
                        case 3:v.Meta.EmpireIndex=3;break;
                        case 4:b.CurrentRound=b.Report.RoundCount=2;break;
                        case 5:items[0].Unit=89;break;
                        case 6:items[0].To=3;break;
                        case 7:v.Meta.CapturedAtUtc=DateTimeOffset.UtcNow;break;
                        case 8:b.Report.Units[1].IsVisibleToViewer=false;break;
                        case 9:v.Meta.WorldWidth++;break;
                    }
                    return results;
                });
                Assert(!read.Succeeded && !read.Feedback.Contains(" → ") &&
                    read.Feedback.Contains("No order sent.") && read.AuditedActions.Count==0,
                    "Mutation "+mode+" "+read.Feedback);
            }
        });
        run("R311 attack preview keeps missing and reordered batch slots distinct from sight evidence",()=>
        {
            for(int mode=0;mode<3;mode++)
            {
                var read=Read(Page(),_=>throw new InvalidOperationException("Unexpected fallback"),batch:items=>
                {
                    var answers=items.Select(q=>(BattleCellResult?)Reply(q)).ToArray();
                    if(mode==0)Array.Reverse(answers);
                    if(mode==1)return [answers[0]];
                    if(mode==2)answers[0]=null;
                    return answers;
                });
                Assert(read.Succeeded==(mode==2) && !read.Feedback.Contains("OutOfSight") &&
                    !read.Feedback.Contains(tip) && read.AuditedActions.Count==0,read.Feedback);
            }
        });
        run("R311 attack preview preserves comparable text for equivalent checks and omits pair advice on single reads",()=>
        {
            var first=Read(Page(),q=>Reply(q));
            var v=Page();v.Meta.SandboxFrame=343;
            var later=Read(v,q=>Reply(q,347));
            var alone=Read(v,q=>Reply(q,347),"battle:99:unit:88:targets");
            Assert(first.Succeeded && later.Succeeded && first.Feedback==later.Feedback && alone.Succeeded &&
                alone.Feedback.Contains("OutOfSight") && !alone.Feedback.Contains(tip) &&
                !alone.Feedback.Contains("attack_unit") && !alone.Feedback.Contains("target=unit"),alone.Feedback);
        });
    }
}
