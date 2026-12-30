using System;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Optional isolated entry. No repository lookup, bridge, process, game, file or HTTP dependency.
    public static int RunOperatorSessionWindowChecks()
    {
        int n=0;
        RunOperatorSessionWindowCases((_,test)=>{ test();n++; });
        return n;
    }

    private static void RunOperatorSessionWindowCases(Action<string,Action> register)
    {
        void Check(string label,Func<bool> condition) => register("R280 window "+label,()=>
        {
            if(!condition())throw new InvalidOperationException(label);
        });

        Check("ordinary F9 remains available",()=>OperatorSessionWindow.AllowF9(false,false));
        Check("load armed before barrier",()=>!OperatorSessionWindow.AllowF9(true,false));
        Check("reservation crossed into held",()=>!OperatorSessionWindow.AllowF9(false,true));
        Check("pending and barrier both present",()=>!OperatorSessionWindow.AllowF9(true,true));
        Check("worker never evaluates a Unity host",()=>!OperatorSessionWindow.OnHost(false,
            ()=>throw new InvalidOperationException("Host touched on worker")));
        Check("missing host",()=>!OperatorSessionWindow.OnHost(true,()=>false));
        Check("missing host reader",()=>!OperatorSessionWindow.OnHost(true,null!));
        Check("main host read once",()=>
        {
            int calls=0;
            return OperatorSessionWindow.OnHost(true,()=>++calls==1) && calls==1;
        });

        const string prior="LoadingSave:ArenaControl";
        Check("named load status is compatible",()=>OperatorSessionWindow.CanClaimNamed(prior));
        Check("ordinary and repeated save preparations",()=>OperatorSessionWindow.CanClaimNamed("None") &&
            OperatorSessionWindow.CanClaimNamed("SavedGame:Other") && OperatorSessionWindow.CanClaimNamed("SaveGameFailed"));
        Check("save claim lost to leave",()=>!OperatorSessionWindow.CanClaimNamed("LeaveGameRequested"));
        Check("leaving",()=>!OperatorSessionWindow.CanClaimNamed("LeavingToOutGame"));
        Check("quitting",()=>!OperatorSessionWindow.CanClaimNamed("QuitGameRequested"));
        Check("no session action",()=>!OperatorSessionWindow.CanClaimNamed(null!));
        Check("leave won before a save",()=>OperatorSessionWindow.CanClaimLeave(prior,prior,true,false));
        Check("save claimed before discard",()=>!OperatorSessionWindow.CanClaimLeave(prior,prior,true,true));
        Check("absent ownership cannot bind a leave",()=>!OperatorSessionWindow.CanClaimLeave(null!,null!,true,false));
        Check("changed owner before leave",()=>!OperatorSessionWindow.CanClaimLeave(prior,"SaveGameRequested",true,false));
        Check("ordinary leave retains existing policy",()=>OperatorSessionWindow.CanClaimLeave(prior,prior,false,true));
        Check("healthy discard window",()=>OperatorSessionWindow.CanCommitDiscard(true,false,false));
        Check("loading after cached approval",()=>!OperatorSessionWindow.CanCommitDiscard(true,true,false));
        Check("unknown loading",()=>!OperatorSessionWindow.CanCommitDiscard(true,null,false));
        Check("FSM changed",()=>!OperatorSessionWindow.CanCommitDiscard(false,false,false));
        Check("save in flight after initial check",()=>!OperatorSessionWindow.CanCommitDiscard(true,false,true));
        Check("stale leave cannot replace save",()=>!OperatorSessionWindow.StillOwns("LeaveGameRequested","SavingNamedGame"));
        Check("late failure cannot replace a newer action",()=>!OperatorSessionWindow.StillOwns("SavingNamedGame","LoadingSave:Other"));
        Check("no action is not ownership",()=>!OperatorSessionWindow.StillOwns("",""));

        static SessionSaveGameRequest Named()=>new(){QuickSave=false,ExpectedLoadId="world",ExpectedTurn=64,Title="ArenaControl 64"};
        static SaveDescriptorDto Row(string name="ArenaControl 64",int turn=64)=>new(){Title=name,Turn=turn};
        static bool Scope(SessionSaveGameRequest r,string key="world-a",string now="world-a",
            bool matches=true,bool started=true)=>OperatorSessionWindow.SameNamedWorld(r,key,now,matches,started);
        static NamedCatalogRead Read(params SaveDescriptorDto[] rows)=>OperatorSessionWindow.Catalog(Named(),rows,true);
        static bool Dispatch(int? now=64,bool? loading=false,string stage="SaveGameRequested",
            NamedCatalogRead read=NamedCatalogRead.Vacant,bool bound=true)=>
            OperatorSessionWindow.CanSendNamed(Named(),bound,now,loading,stage,read);
        static bool Publish(bool bound=true,string stage="SavingNamedGame",NamedCatalogRead read=NamedCatalogRead.Exact)=>
            OperatorSessionWindow.CanPublishNamed(bound,stage,read);

        Check("same live world",()=>Scope(Named()));
        Check("same turn other load",()=>!Scope(Named(),matches:false));
        Check("load changed before queued callback",()=>!Scope(Named(),now:"world-b"));
        Check("closed sandbox",()=>!Scope(Named(),started:false));
        Check("blank keys",()=>!Scope(Named(),"",""));
        Check("missing expected load",()=>{var r=Named();r.ExpectedLoadId="";return !Scope(r);});
        Check("missing expected turn",()=>{var r=Named();r.ExpectedTurn=null;return !Scope(r);});
        Check("negative expected turn",()=>{var r=Named();r.ExpectedTurn=-1;return !Scope(r);});
        Check("quick-save cannot enter named proof",()=>{var r=Named();r.QuickSave=true;return !Scope(r);});
        Check("implicit choice denied",()=>{var r=Named();r.QuickSave=null;return !Scope(r);});
        Check("complete empty catalogue",()=>Read()==NamedCatalogRead.Vacant);
        Check("unrelated names",()=>Read(Row("Old",63),Row("Another"))==NamedCatalogRead.Vacant);
        Check("complete unique stamp",()=>Read(Row("Other"),Row())==NamedCatalogRead.Exact);
        Check("one duplicate",()=>Read(Row(),Row())==NamedCatalogRead.Conflict);
        Check("wrong case cannot pass",()=>Read(Row("ARENACONTROL 64"))==NamedCatalogRead.Conflict);
        Check("wrong embedded turn",()=>Read(Row(turn:63))==NamedCatalogRead.Conflict);
        Check("same name other turn beside exact",()=>Read(Row(),Row(turn:65))==NamedCatalogRead.Conflict);
        Check("same name alias before exact",()=>Read(Row("arenacontrol 64"),Row())==NamedCatalogRead.Conflict);
        Check("partial catalogue cannot establish absence",()=>
            OperatorSessionWindow.Catalog(Named(),Array.Empty<SaveDescriptorDto>(),false)==NamedCatalogRead.Unknown);
        Check("partial catalogue cannot establish success",()=>
            OperatorSessionWindow.Catalog(Named(),new[]{Row()},false)==NamedCatalogRead.Unknown);
        Check("no catalogue",()=>OperatorSessionWindow.Catalog(Named(),null!,true)==NamedCatalogRead.Unknown);
        Check("malformed catalogue",()=>Read(Row(),null!)==NamedCatalogRead.Unknown);
        Check("unsafe name",()=>{var r=Named();r.Title="quick-save";
            return OperatorSessionWindow.Catalog(r,new[]{Row()},true)==NamedCatalogRead.Unknown;});
        Check("normal non-AS checkpoint",()=>
        {
            var r=Named();r.Title="Checkpoint 甲";r.ExpectedTurn=0;
            return OperatorSessionWindow.CanSendNamed(r,Scope(r),0,false,"SaveGameRequested",
                OperatorSessionWindow.Catalog(r,Array.Empty<SaveDescriptorDto>(),true)) &&
                OperatorSessionWindow.Catalog(r,new[]{Row(r.Title,0)},true)==NamedCatalogRead.Exact;
        });

        Check("dispatch",()=>Dispatch());
        Check("no send after unforeseen advance",()=>!Dispatch(now:65));
        Check("no ambiguous AI turn",()=>!Dispatch(now:null));
        Check("loading at API invocation",()=>!Dispatch(loading:true));
        Check("no loading read",()=>!Dispatch(loading:null));
        Check("ownership changed at API invocation",()=>!Dispatch(stage:"LeaveGameRequested"));
        Check("scope invalidated at API invocation",()=>!Dispatch(bound:false));
        Check("no dispatch when occupied",()=>!Dispatch(read:Read(Row())));
        Check("no dispatch when conflicted",()=>!Dispatch(read:Read(Row(turn:66))));
        Check("no dispatch with missing evidence",()=>!Dispatch(read:NamedCatalogRead.Unknown));
        Check("confirmation",()=>Publish());
        Check("no confirmation in another world",()=>!Publish(bound:Scope(Named(),now:"world-b")));
        Check("no confirmation after switch",()=>!Publish(stage:"LoadingSave:Another"));
        Check("no confirmation at request time",()=>!Publish(stage:"SaveGameRequested"));
        Check("no confirmation on absence",()=>!Publish(read:Read()));
        Check("no confirmation on catalogue error",()=>!Publish(read:NamedCatalogRead.Unknown));
        Check("no confirmation for competing rows",()=>!Publish(read:Read(Row(),Row())));
        Check("late unique descriptor can confirm the original turn without a new dispatch",()=>
        {
            var reads=new[]{NamedCatalogRead.Unknown,Read(),Read(Row())};
            int sends=Dispatch()?1:0;
            int confirmations=0;
            foreach(var sample in reads)if(Publish(read:sample))confirmations++;
            return sends==1 && confirmations==1 && !Dispatch(now:65) && Publish(read:Read(Row(turn:64)));
        });
        Check("switch between operation and catalogue read",()=>
            Dispatch() && !Publish(read:Read()) && !Publish(bound:Scope(Named(),matches:false),read:Read(Row())));
        Check("valid discard still requires the legacy operator guard",()=>
        {
            const string id="11111111111111111111111111111111";
            var s=new SessionStatusDto{RuntimeState="RuntimeState_InGame",SandboxStarted=true,
                PreparationId=id,Turn=64,PreparationTurn=62,PreparationState="Held"};
            bool Allowed()=>MenuExitPolicy.CanDiscard(s,id,true,true) &&
                OperatorSessionWindow.CanCommitDiscard(true,false,false);
            if(!Allowed())return false;
            s.PreparationState="Released";
            return !Allowed();
        });
    }
}
