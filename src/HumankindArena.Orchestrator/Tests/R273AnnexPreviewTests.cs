using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Synthetic read only. One in-memory HttpMessageHandler, no underlying transport or network.
// Compile the same file on each side. No reference to newly added methods is needed.
public static class R273AnnexPreviewTests
{
    private sealed class Fake(BattlePreviewDto response, Action? during) : HttpMessageHandler
    {
        internal int Count;
        internal bool Unexpected;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Count++;
            if(Count!=1 || request.Method!=HttpMethod.Post ||
                request.RequestUri?.AbsolutePath!="/api/v1/empires/2/battle-preview")
            {
                Unexpected=true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
            }
            during?.Invoke();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {Content=new StringContent(JsonSerializer.Serialize(response))});
        }
    }

    private static EmpireCompleteHumanView Sample() => new()
    {
        Meta=new(){BridgeVersion="0.6.20",EmpireGuid=501,EmpireIndex=2,Turn=48,SandboxFrame=73,IsAlive=true,
            IsReady=false,GameId="fixture",LoadId="isolated",SeatObservationSequence=54,NumberOfMajorEmpires=4,
            WorldWidth=10,WorldHeight=8,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(3),
            KnownFameStandings=[new(){EmpireIndex=2,IsSelf=true,IsAlive=true},new(){EmpireIndex=0,IsAlive=true}]},
        Diplomacy=new(){GrievanceViewerEmpireIndex=2},
        EraAndCulture=new(){AffinityOrientation="Expansionist",AffinityTargets=new()
            {ViewerEmpireIndex=2,Turn=48,SandboxFrame=73,Ability="expansionist_annex",
             Targets=[new(){TargetId=4701,Annexing=true,FailureFlags="None"}]}},
        Military=new()
        {
            OwnArmies=[new(){ArmyGuid=4701,OwnerEmpireIndex=2,TileIndex=31,Column=1,Row=3,TerritoryIndex=4,
                IsAutoExplore=false,IsLocked=false,State="StealingTerritory",UnitsTotalCount=1,Units=[new(){UnitGuid=6501}],
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false,
                    Annexation=new(){TurnAtStart=48,ObservedTurn=48,TotalTurns=5}}}],
            VisibleForeignArmies=[new(){ArmyGuid=6408,OwnerEmpireIndex=0,TileIndex=34,Column=4,Row=3,TerritoryIndex=4}]
        },
        Map=new()
        {
            HexTilesIncluded=true,TotalWorldTiles=80,VisibleTileCount=2,ExploredTileCount=2,
            ExploredTerritories=[new(){TerritoryIndex=4,Claimed=true,OwnerEmpireIndex=0,AdminCenterTileIndex=31}],
            ExploredHexTiles=[
                new(){TileIndex=31,Column=1,Row=3,TerritoryIndex=4,VisibilityState="LiveVisible",VisibleArmyGuid=4701,
                    DistrictName="Extension_Base_AdministrativeCenter",VisibleDistrictGuid=90909},
                new(){TileIndex=34,Column=4,Row=3,TerritoryIndex=4,VisibilityState="LiveVisible",VisibleArmyGuid=6408}]
        }
    };

    private static BattlePreviewDto Refusal()=>new()
    {
        ViewerEmpireIndex=2,GameId="fixture",LoadId="isolated",Turn=48,AttackerArmyGuid=4701,AttackerEmpireIndex=2,
        AttackerTileIndex=31,AttackerIsAdjacent=false,DefenderGuid=6408,DefenderEmpireIndex=0,DefenderKind="Army",
        TargetSelector="targetArmyId",BattleTileIndex=34,BattleColumn=4,BattleRow=3,
        Message="Cannot confirm this route in the current player view.",UnavailableReason="ApproachUnavailable",
        ApproachFailureReason="ApproachUnavailable",ApproachPreviewStatus="Unavailable",
        ApproachStatus=FieldApproachStatus.Unknown,DirectPreviewStatus="NotAdjacent",
        DirectPreviewMessage="Attacker is not adjacent to the target tile for a direct preview without movement. No order sent."
    };

    private static Dictionary<string,string> Args()=>new(){{"armyId","4701"},{"targetArmyId","6408"},{"maxTurns","2"}};

    private static string Read(EmpireCompleteHumanView v,BattlePreviewDto p,
        Dictionary<string,string>? args=null,Action? during=null)
    {
        var fake=new Fake(p,during);
        using var bridge=new BridgeApiClient(new HttpClient(fake){BaseAddress=new Uri("http://fixture.invalid/")});
        var ctx=new ToolSessionContext(48,2,new(),bridge,null!,null!){CurrentRoundIndex=7};
        var r=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,
            new(){Name="battle_preview",Id="simulated"},TurnToolCatalog.AllSpecs["battle_preview"],args??Args(),v,default)
            .GetAwaiter().GetResult();
        if(fake.Unexpected || fake.Count!=1 || r.AuditedActions.Count!=0 || r.Succeeded || r.ErrorCode!="BattlePreviewUnavailable" ||
            !ReferenceEquals(v,r.UpdatedView))throw new InvalidOperationException("R273/dispatch");
        return r.Feedback;
    }

    public static int Run(bool patched=true)
    {
        int count=0;
        void Check(bool ok,string key)
        {
            if(!ok)throw new InvalidOperationException("R273/"+key);
            count++;
        }
        var v=Sample();
        var p=Refusal();
        PlayerViewBoundary.Check(v,2,"fixture",48);
        Check(AffinityChoices.Scoped(v) && ArmyActionTime.OwnAnnexation(v,v.Military.OwnArmies[0]) is {Left:5},"scope");
        var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(Args(),v,4701).Request!;
        string old=BattleApproachFeedback.Unconfirmed(q,p);
        string head=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(p,false).Text;
        string tail=InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(q,p);
        const string note="\nInput T48 E2 F73 SeatObsSeq=54. Your armyId=4701 was annexing. Repeating expansionist_annex requests a stop."+
            " The reason for this unavailable preview is unknown. No path, blocker or applied settings confirmed."+
            " A direct preview requires adjacency. Recheck position and visibility after a change.";
        string body=Read(v,p);
        Check(body==head+(patched?note:old)+tail,"exact-format");
        Check(old.Length==335 && note.Length==294 && body.Length<=(head+old+tail).Length,"budget");
        Check(body.Contains("NotAdjacent") && body.Contains("No combat verdict") && body.Contains("No order sent") &&
            body.Contains("DirectOrderValid=unknown") && body.Contains("PublicReason=ApproachUnavailable"),"status");
        Check(!body.Contains("6408") && !body.Contains("90909") && !body.Contains("(4,3)") && !body.Contains("6501") &&
            !body.Contains("PathResultStatus=") && !body.Contains("maxTurns=") && !body.Contains("map_route"),"no-hidden-path");
        Check(!body.Contains("completed annexation") && !body.Contains("blocked by") && !body.Contains("caused by"),"no-attribution");
        foreach(var option in new[]{"true","false"})
        {
            var a=Args();a["acceptHostileAtDestination"]=option;a["maxTurns"]="3";
            Check(Read(Sample(),Refusal(),a)==body,"route-options");
        }
        var unavailable=Refusal();unavailable.RequestStatus="Unavailable";
        Check(Read(Sample(),unavailable)==body,"opaque-status");

        // Only public player input changes. Both revisions must return the exact unmodified fallback.
        foreach(var mutate in new Action<EmpireCompleteHumanView>[]
        {
            x=>x.Meta.BridgeVersion="0.6.19", x=>x.Meta.SeatObservationSequence=null,
            x=>x.Meta.CapturedAtUtc=default, x=>x.Meta.EmpireGuid=0, x=>x.Meta.WorldSeed=9,
            x=>x.UnavailableSections.Add("Military"), x=>x.Meta.IsReady=true,
            x=>x.Military.OwnArmies[0].State="Idle", x=>x.Military.OwnArmies[0].IsLocked=true,
            x=>x.Military.OwnArmies[0].OwnCondition.IsLockedByBattle=true,
            x=>x.Military.OwnArmies[0].IsRetreating=true,x=>x.Military.OwnArmies[0].ViewerBattleSlot=0,
            x=>x.Military.OwnArmies[0].OwnCondition.HasGoToAction=true,
            x=>x.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=null,
            x=>x.Military.OwnArmies[0].UnitsTotalCount=2,x=>x.Military.OwnArmies[0].Units[0].UnitGuid=null,
            x=>x.Military.OwnArmies[0].OwnCondition.Annexation=null,
            x=>x.Military.OwnArmies[0].OwnCondition.Annexation.ObservedTurn=47,
            x=>x.Military.OwnArmies[0].OwnCondition.Annexation.TurnAtStart=43,
            x=>x.Military.OwnArmies[0].OwnCondition.Annexation.TotalTurns=-1,
            x=>x.EraAndCulture.AffinityTargets.Targets[0].Annexing=false,
            x=>x.EraAndCulture.AffinityTargets.Targets[0].TargetId=4702,
            x=>x.EraAndCulture.AffinityTargets.Targets.Add(x.EraAndCulture.AffinityTargets.Targets[0]),
            x=>x.EraAndCulture.AffinityTargets.ViewerEmpireIndex=1,x=>x.EraAndCulture.AffinityTargets.SandboxFrame=72,
            x=>x.Map.ExploredHexTiles[0].VisibleArmyGuid=0,x=>x.Map.ExploredHexTiles[1].VisibleArmyGuid=0,
            x=>x.Map.ExploredHexTiles[0].VisibilityState="Detected",x=>x.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",
            x=>x.Map.ExploredHexTiles.Add(x.Map.ExploredHexTiles[0]),
            x=>x.Military.OwnArmies.Add(x.Military.OwnArmies[0]),
            x=>x.Military.VisibleForeignArmies.Add(x.Military.VisibleForeignArmies[0])
        })
        {
            var changed=Sample();mutate(changed);
            Check(Read(changed,Refusal())==head+old+tail,"input-"+count);
        }

        foreach(var change in new Action<EmpireCompleteHumanView>[]
        {
            x=>x.Meta.SeatObservationSequence++,x=>x.Meta.CapturedAtUtc=x.Meta.CapturedAtUtc.AddTicks(1),
            x=>x.Meta.GameId="elsewhere",x=>x.Meta.LoadId="reloaded",x=>x.Meta.EmpireGuid++,
            x=>x.Meta.SandboxFrame++,x=>x.Meta.Turn++,x=>x.Meta.EmpireIndex++,
            x=>x.Military.OwnArmies[0].Units[0].UnitGuid=6502,
            x=>x.Military.OwnArmies[0].OwnCondition.Annexation.TotalTurns=6,
            x=>x.Map.ExploredHexTiles[1].VisibilityState="Detected"
        })
        {
            var changed=Sample();
            Check(Read(changed,Refusal(),during:()=>change(changed))==head+old+tail,"in-flight-"+count);
        }
        foreach(var change in new Action<BattlePreviewDto>[]
        {
            x=>x.ResultFrame=73,x=>x.ResultFrame=74,x=>x.AttackerArmyGuid=4702,x=>x.AttackerTileIndex=32,
            x=>x.DefenderGuid=6409,x=>x.DefenderEmpireIndex=1,x=>x.BattleTileIndex=33,x=>x.BattleRow=2,
            x=>x.ApproachFailureReason="other", x=>x.AttackerIsAdjacent=true,x=>x.DirectPreviewStatus="Unknown",
            x=>x.DirectEngineValid=false,x=>x.PathResultStatus="Fail",x=>x.TargetSelector="targetDistrictId"
        })
        {
            var stale=Refusal();change(stale);
            Check(!Read(Sample(),stale).Contains("was annexing"),"response-"+count);
        }
        var direct=Args();direct.Remove("maxTurns");
        Check(!Read(Sample(),Refusal(),direct).Contains("was annexing"),"direct");
        return count;
    }
}
