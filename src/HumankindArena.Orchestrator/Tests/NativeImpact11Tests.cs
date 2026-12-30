using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNativeImpact11Tests(Action<string,Action> Run)
    {
        Run("Impact11 native vision is one seat's own visible cell and detects stealth independently",()=>
        {
            foreach(int i in new[]{0,1,2,3,31})
            {
                int mine=unchecked((int)(1u<<i));int other=i==0?2:1;
                bool Has(int bit,int exp,int sight,int detection,bool stealth,bool seen=false)=>
                    BattleImpactChecks.EventSight(i,bit,seen,exp,sight,detection,stealth);
                Assert(Has(mine,mine,mine,0,false) && Has(mine,0,mine,mine,true,true) &&
                    !Has(mine,0,mine,mine,false) && !Has(mine,mine,other,mine,false) &&
                    !Has(mine|other,mine,mine,mine,false) && !Has(mine,mine,mine,other,true) &&
                    !Has(mine,mine,0,mine,false,true),"Observer, ally or exploration substituted for live sight.");
            }
            Assert(!BattleImpactChecks.EventSight(32,1,true,1,1,1,false),"Wrapped shift reused a seat.");
        });
        Run("Impact11 native primary contact, actor and full-width identities exclude counterattack and splash",()=>
        {
            const ulong contact=0x0000000100000009;
            var v=TacticalView(0);
            var q=TacticalGuard.Select(v,99,88,2,TacticalGuard.Attack)!;
            bool Proof(ulong mover=88,ulong ownUnit=44,ulong reportActor=88,ulong reportContact=contact,int owner=1,
                int tile=2,int origin=0,bool dead=false,bool undeployed=false,bool visible=true,int children=0,
                bool district=false,decimal? hp=0.7m,decimal? dmg=0.3m,int actorSeat=0,int eventSeat=0)=>
                BattleImpactChecks.NativeMatch(q,0,44,contact,1,eventSeat,mover,actorSeat,reportActor,ownUnit,origin,
                    owner,reportContact,tile,dead,undeployed,visible,children,district,hp,dmg);
            Assert(Proof() && Proof(dmg:0),"Positive native zero or full-width contact was lost.");
            Assert(!Proof(ownUnit:77) && !Proof(reportActor:10) && !Proof(mover:55) &&
                !Proof(actorSeat:1) && !Proof(eventSeat:1) && !Proof(owner:0) && !Proof(owner:2) && !Proof(origin:1),
                "A different attacker, a counterattack or a support action was credited.");
            Assert(!Proof(reportContact:9) && !Proof(reportContact:0) && !Proof(tile:1) && !Proof(children:1) &&
                !Proof(district:true) && !Proof(undeployed:true) && !Proof(visible:false) && !Proof(dead:true) &&
                !Proof(hp:0) && !Proof(hp:null) && !Proof(dmg:null) && !Proof(dmg:-1),
                "Mixed, unrelated, hidden, malformed or stale evidence was accepted.");
            q.Target="open";Assert(!Proof(),"An unobserved target became a primary contact.");
        });
        Run("Impact11 optional receipt has no native opponent identifier, remaining health or visibility map",()=>
        {
            var names=typeof(ObservedBattleImpact).GetProperties().Select(p=>p.Name).ToHashSet();
            Assert(names.SetEquals(new[]{"ActionId","OrderType","Selection","SelectionFrame","ObservedAtFrame",
                    "OwnUnitGuid","AttackOrigin","PriorAttackCount","PriorMoveAttackCount","PrimaryAttackDamage","OwnIsDead"}) &&
                typeof(ActionAuditLine).GetProperty("ObservedTargetImpact")?.PropertyType==typeof(ObservedBattleImpact),
                "Unexpected public impact data or missing order audit binding.");
        });
    }
}
