using System;
using System.Linq;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots=Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // A squadron, a ruined district or an exploitation alone is not a
        // primary world target. Check only the already known army or district
        // inside the request's main-thread callback. Do not search for anything
        // else that could be hiding on the player's visible terrain.
        private static bool CurrentStrikeCenter(PlayerObservation observation,StrikeSelection q)
        {
            var view=observation.View;
            if (StrikePreviewRules.ObservedArena(view,q.Tile))return true;
            var hex=FieldIdentity.Visible(view,q.Tile);
            if (hex==null)return false;
            var army=FieldIdentity.VisibleForeignArmy(view,q.Tile) ??
                view.Military.OwnArmies.Find(a=>a.TileIndex==q.Tile && a.OwnerEmpireIndex==q.Viewer);
            if (army!=null && army.ArmyGuid!=0)
            {
                var world=AISnapshots.World;
                if (world?.Tiles==null || q.Tile>=world.Tiles.Length)return false;
                var current=world.Tiles[q.Tile].Army;
                if (current==null || current.SimulationEntityGUID!=army.ArmyGuid || current.TileIndex!=q.Tile ||
                    current.EmpireIndex!=army.OwnerEmpireIndex || (army.OwnerEmpireIndex!=q.Viewer &&
                        CompleteHumanStateExtractor.IsArmyInvisibleToViewer(current,q.Viewer)))return false;
                if (current.BattleIndex<0)return true;
            }
            if (VisibleStrikeSites.Current(observation,StrikePreviewRules.ObservedSite(view,q.Tile)))return true;
            if (string.IsNullOrEmpty(hex.DistrictName))return false;
            DistrictInfo district;
            int slot;
            if (MilitaryL1Pools.TryGetDistrictInfoAtTile(q.Tile, out district, out slot, out bool hasL1Dist))
            {
                // Synchronous L1 World.DistrictInfoMap + World.DistrictInfo lookup succeeded.
            }
            else if (hasL1Dist)
            {
                return false;
            }
            else
            {
                var frame=UISnapshots.GameSnapshot?.PresentationData;
                if (frame?.DistrictInfoIndexMap==null || q.Tile>=frame.DistrictInfoIndexMap.Length ||
                    frame.DistrictInfo.Data==null || frame.DistrictInfo.Length>frame.DistrictInfo.Data.Length)return false;
                slot=frame.DistrictInfoIndexMap[q.Tile];
                if (slot<0 || slot>=frame.DistrictInfo.Length || frame.GetDistrictIndexAt(q.Tile)!=slot)return false;
                district=frame.DistrictInfo[slot];
            }
            return district.PoolAllocationIndex==slot && district.SimulationEntityGUID!=0 && district.TileIndex==q.Tile &&
                district.DistrictType==DistrictTypes.Extension && district.DistrictStatus!=DistrictStatus.Damaged &&
                district.DistrictDefinitionName.ToString()==hex.DistrictName &&
                StrikePreviewRules.MatchesTarget(view,q,new BombardResultDto{TargetEntityType="District",
                    EmpireIndex=district.EmpireIndex,TileIndex=q.Tile,ConstructibleDefinitionName=hex.DistrictName});
        }

        // RequestBombardPreview names the BattleEntity GUID for a tactical unit.
        // Compare against the two server-local observations, never a client-supplied
        // enemy ID, even when templates and positions match in both frames.
        private static bool SameStrikeUnit(PlayerObservation observed, StrikeSelection q, BombardResultDto row, ulong id)
        {
            if (id==0 || observed==null)return false;
            var seen=StrikePreviewRules.ObservedUnit(observed.View,q,row);
            if (seen==null)return false;
            return seen.EmpireIndex==q.Viewer ? seen.BattleUnitGuid==id :
                observed.TryRead(seen,out var current) && current==id;
        }

        internal static StrikeAnswer PreviewStrike(int seat, StrikeSelection input)
        {
            var none=new StrikeAnswer();
            if (input==null || input.Viewer!=seat || input.GameId!=SandboxAccess.GameId ||
                !SnapshotSyncHook.MatchesLoad(input.LoadId))return none;
            var before=SnapshotSyncHook.Player(seat,true,true);
            var view=before?.View;
            if (!StrikePreviewRules.Current(view,input) ||
                !Enum.TryParse(StrikePreviewRules.DamageType(input.Operation),out DamageActionType type))return none;
            var p=StrikePreviewRules.Parameters(input.Operation,input.Parent,input.Units,input.Tile);
            var request=new RequestBombardPreview
            {
                AttackerCollectionGUID=new SimulationEntityGUID(input.Parent),
                AttackerInvolvedUnitGUIDs=input.Units.Select(u=>new SimulationEntityGUID(u)).ToArray(),
                CenterTileIndex=input.Tile,DamageActionType=type
            };
            if (!PlayerRequest.Read(request,input.Turn,input.LoadId,()=>HasCurrentFieldSelection(view,input.Operation,p) &&
                CurrentStrikeCenter(before,input)) ||
                request.CenterTileIndex!=input.Tile || request.DamageActionType!=type ||
                request.AttackerCollectionGUID!=input.Parent || request.AttackerInvolvedUnitGUIDs==null ||
                !request.AttackerInvolvedUnitGUIDs.Select(u=>(ulong)u).SequenceEqual(input.Units))return none;
            var after=SnapshotSyncHook.Player(seat,true,true);
            var fresh=after?.View;
            if (!StrikePreviewRules.Current(fresh,input) || fresh.Meta.SandboxFrame<view.Meta.SandboxFrame ||
                request.TargetingABattle && (!StrikePreviewRules.ObservedArena(view,input.Tile) ||
                    !StrikePreviewRules.ObservedArena(fresh,input.Tile)))return none;

            // Some validation exits precede the engine's output initialization. Never use those empty slots.
            var masks=PlayerFlags(request.FailureFlags);
            if (masks==null)return none;
            bool valid=request.FailureFlags.Equals(ArmyActionFailureFlags.None);
            var report=new BombardPreviewDto
            {
                Available=true,IsValid=valid,DamageActionType=request.DamageActionType.ToString(),
                CenterTileIndex=request.CenterTileIndex,FailureMasks=masks,
                FailureFlags=valid ? "None" : string.Join("|",masks.SelectMany(part=>part.Names))
            };
            var reply=new StrikeAnswer{Selection=input,Preview=report,SandboxFrame=fresh.Meta.SandboxFrame};
            if (!valid)return StrikePreviewRules.Safe(view,input,reply) && StrikePreviewRules.Safe(fresh,input,reply)?reply:none;
            if (request.AttackerEmpireIndex!=seat || request.ResultsCount<0 ||
                request.ResultsCount>(request.Results?.Length??0) ||
                request.AttackerInvolvedUnitInfosCount<0 || request.AttackerInvolvedUnitInfosCount>input.Units.Length ||
                request.AttackerInvolvedUnitInfos==null || request.AttackerInvolvedUnitInfos.Length<input.Units.Length)return none;
            // InitializeBombardPreview synchronizes every selected unit in
            // selection order. The count records only those contributing to
            // strength, not a prefix of the per-unit buffer.
            for (int i=0;i<input.Units.Length;i++)
            {
                var info=request.AttackerInvolvedUnitInfos[i];
                if (info.EmpireIndex!=seat || (ulong)info.SimulationEntityGUID!=input.Units[i])return none;
            }
            report.AttackerInvolvedUnitCount=request.AttackerInvolvedUnitInfosCount;
            report.AttackerEmpireIndex=request.AttackerEmpireIndex;
            report.AttackerCombatStrength=NativeValue.Exact(request.AttackerCombatStrength);
            report.AttackerMinimumAttackRange=NativeValue.Exact(request.AttackerMinimumAttackRange);
            if (request.TargetingABattle)report.TargetingABattle=true;
            // The engine sums district, army, battle and patrol strength into
            // the same tile row. Even conditional release of that sum (or its
            // source count) could disclose an otherwise invisible interceptor.
            for (int i=0;i<request.ResultsCount;i++)
            {
                var raw=request.Results[i];
                string kind=raw.BombardTargetEntityType.ToString();
                var row=new BombardResultDto
                {
                    EntityGuid=kind=="Army" || kind=="Squadron" ? (ulong?)raw.EntityGUID : null,
                    TargetEntityType=kind,TileIndex=raw.TileIndex,EmpireIndex=raw.EmpireIndex,
                    ConstructibleDefinitionName=kind=="District" || kind=="Unit" ? raw.ConstructibleDefinitionName.ToString() : null
                };
                if (!StrikePreviewRules.MatchesTarget(view,input,row) || !StrikePreviewRules.MatchesTarget(fresh,input,row))continue;
                if (kind=="Unit" && (!SameStrikeUnit(before,input,row,raw.EntityGUID) ||
                    !SameStrikeUnit(after,input,row,raw.EntityGUID)))continue;
                if (kind=="Roundhouse" || kind=="None")
                {
                    var site=StrikePreviewRules.ObservedSite(view,row.TileIndex);
                    var now=StrikePreviewRules.ObservedSite(fresh,row.TileIndex);
                    if (raw.EntityGUID==0 || !before.TryRead(site,out var original) || !after.TryRead(now,out var current) ||
                        original!=raw.EntityGUID || current!=raw.EntityGUID)continue;
                }
                string label=StrikePreviewRules.ObservedName(view,input,row);
                if (!string.IsNullOrEmpty(label) && label==StrikePreviewRules.ObservedName(fresh,input,row))
                    row.EntityName=label;
                row.HealthDamageMinimum=NativeValue.Exact(raw.HealthDamage.MinimumDamage);
                row.HealthDamageMaximum=NativeValue.Exact(raw.HealthDamage.MaximumDamage);
                row.HasFortification=raw.HasFortification;
                if (raw.HasFortification)
                {
                    row.FortificationDamageMinimum=NativeValue.Exact(raw.FortificationDamage.MinimumDamage);
                    row.FortificationDamageMaximum=NativeValue.Exact(raw.FortificationDamage.MaximumDamage);
                }
                if (raw.EmpireIndex==seat)
                {
                    row.CombatStrength=NativeValue.Exact(raw.CombatStrength);
                    row.HealthRatio=NativeValue.Exact(raw.HealthRatio);
                    row.HealthHitpoints=NativeValue.Exact(raw.HealthHitpoints);
                    if (raw.HasFortification)
                    {
                        row.FortificationRatio=NativeValue.Exact(raw.FortificationRatio);
                        row.FortificationHitpoints=NativeValue.Exact(raw.FortificationHitpoints);
                    }
                    row.TotalHitPoints=NativeValue.Exact(raw.TotalHitPoints);
                }
                if (request.DefenderEmpireIndex==row.EmpireIndex && row.TileIndex==input.Tile)
                    report.DefenderEmpireIndex=request.DefenderEmpireIndex;
                report.Results.Add(row);
            }
            return StrikePreviewRules.Safe(view,input,reply) && StrikePreviewRules.Safe(fresh,input,reply)?reply:none;
        }
    }
}
