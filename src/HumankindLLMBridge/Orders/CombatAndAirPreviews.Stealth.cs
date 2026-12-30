using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots=Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Same pin and formatter as the normal player's territory detection tooltip.
        // Bind the explicit viewer. The desktop's cursor snapshot is seat-specific.
        private static class TerritoryDetectionUi
        {
            private static readonly Type Stat=AccessTools.TypeByName("Amplitude.Mercury.UI.UIMilitarySingleStats");

            internal static bool Enabled(int viewer)
            {
                // Synchronous L1 mirror of GameUtils.Stealth.ShowStealthFeatureFor(viewer):
                // IsMajorEmpire(viewer) && !IsEmpireInFirstEra(viewer), avoiding 1Hz PresentationData lag.
                if (Stat == null || PinFormat == null || PinAmount == null || PinRounding == null)
                    return false;
                if (viewer < 0 || viewer >= SandboxAccess.NumberOfMajorEmpires)
                    return false;
                var majors = AISnapshots.Game?.MajorEmpires;
                if (majors == null || viewer >= majors.Length || majors[viewer] == null ||
                    majors[viewer].EmpireIndex != viewer)
                    return false;
                return majors[viewer].EraDefinitionIndex > 0;
            }

            // Called on the main thread only. The popup uses two independent
            // display functions, including independent rounding and localization.
            internal static TerritoryStealthPreviewDto Read(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
                StealthTerritoryDetectionDetailsRequest request)
            {
                int viewer=request.MajorEmpireIndex;
                var others=request.DetectionPerMajorEmpireIndex;
                if(others==null || viewer<0 || viewer>=others.Length ||
                    others.Length!=before.Meta.NumberOfMajorEmpires || others[viewer]!=request.EmpireDetection)return null;
                int hostile=request.HostileDetectionEmpireIndex;
                if(request.HostileDetection>FixedPoint.Zero &&
                    (hostile<0 || hostile==viewer || hostile>=others.Length || others[hostile]!=request.HostileDetection))
                    return null;
                var military=AccessTools.Method(PinFormat.FieldType,"FormatMilitaryStat",
                    new[]{Stat,typeof(FixedPoint),typeof(bool)});
                if(military==null)return null;
                var format=PinFormat.GetValue(null);
                if(format==null)return null;
                var stat=Enum.Parse(Stat,"StealthDetection");
                string Label(FixedPoint value)=>military.Invoke(format,new object[]{stat,value,false}) as string;
                var result=new TerritoryStealthPreviewDto{
                    TerritoryIndex=request.TerritoryIndex,
                    EmpireDetectionDisplay=Label(request.EmpireDetection),
                    HostileDetectionDisplay=Label(request.HostileDetection),
                    DetectionDisplaySource="FormatUtils.FormatMilitaryStat",
                    KnownEmpireDetections=new List<EmpireStealthDetectionDto>()
                };
                if(string.IsNullOrWhiteSpace(result.HostileDetectionDisplay) ||
                    string.IsNullOrWhiteSpace(result.EmpireDetectionDisplay))return null;

                // BindRequestedData IL_00e9..012c omits self and zero entries.
                // The bridge also withholds all unidentified map participants.
                for(int i=0;i<others.Length;i++)
                {
                    if(i==viewer || others[i]==FixedPoint.Zero ||
                        !CombatPreviewChecks.KnowsEmpire(before,i) || !CombatPreviewChecks.KnowsEmpire(after,i))continue;
                    var amount=PinAmount.Invoke(format,new object[]{
                        others[i],false,Enum.Parse(PinRounding,"Floor"),false,0,false}) as string;
                    if(string.IsNullOrWhiteSpace(amount))return null;
                    result.KnownEmpireDetections.Add(new EmpireStealthDetectionDto{
                        EmpireIndex=i,DetectionDisplay=amount,DetectionDisplaySource="FormatUtils.FormatAmount"});
                    if(i==request.HostileDetectionEmpireIndex && request.HostileDetection>FixedPoint.Zero)
                        result.HostileDetectionKnownEmpireIndex=i;
                }
                return result;
            }
        }

        // Recheck the same public pin before dispatch and after the query.
        // A missing center must never silently select a hidden center or another territory.
        private static bool LiveStealthPin(EmpireCompleteHumanView v,TerritoryCompleteState input)
        {
            var game=AISnapshots.Game;
            var world=AISnapshots.World;
            int viewer=v.Meta.EmpireIndex,index=input.TerritoryIndex,n=v.Meta.NumberOfMajorEmpires;
            if(game?.MajorEmpires==null || viewer<0 || viewer>=n || game.MajorEmpires.Length<n ||
                game.MajorEmpires[viewer]?.EmpireIndex!=viewer || game.Turn!=v.Meta.Turn ||
                game.MajorEmpires[viewer].EraDefinitionIndex!=v.EraAndCulture.CurrentEraIndex ||
                SandboxAccess.NumberOfMajorEmpires!=n || index<0 || game.ExplorationMap==null ||
                !CombatPreviewTerritoryExplored(game,world,index,viewer))return false;

            Amplitude.Mercury.Interop.GameSnapshot.Data ui=null;
            bool l1EmpireOk=MilitaryL1Pools.TryVerifyLiveMajorEmpireEra(
                viewer,v.Meta.Turn,n,v.Meta.EmpireGuid,v.EraAndCulture.CurrentEraIndex,
                v.EraAndCulture.CurrentEraName,out bool hasL1Empire);
            if(hasL1Empire)
            {
                if(!l1EmpireOk)return false;
            }
            else
            {
                ui=UISnapshots.GameSnapshot?.PresentationData;
                if(ui?.EmpireInfo==null || ui.CurrentTurn!=v.Meta.Turn || ui.NumberOfMajorEmpires!=n ||
                    viewer>=ui.EmpireInfo.Length)return false;
                var me=ui.EmpireInfo[viewer];
                if(me.EmpireIndex!=viewer || !me.IsAlive || (ulong)me.SimulationEntityGuid!=v.Meta.EmpireGuid ||
                    me.EraIndex!=v.EraAndCulture.CurrentEraIndex ||
                    me.EraDefinitionName.ToString()!=v.EraAndCulture.CurrentEraName)return false;
            }

            TerritoryInfo pin;
            bool l1TerrOk=MilitaryL1Pools.TryGetTerritoryInfo(index,out pin,out bool hasL1Terr);
            if(hasL1Terr)
            {
                if(!l1TerrOk)return false;
            }
            else
            {
                if(ui==null) ui=UISnapshots.GameSnapshot?.PresentationData;
                if(ui==null || ui.TerritoryInfo.Data==null || index>=ui.TerritoryInfo.Length ||
                    index>=ui.TerritoryInfo.Data.Length)return false;
                pin=ui.TerritoryInfo[index];
            }
            if(pin.TerritoryIndex!=index || pin.IsEdgeOfTheWorld || pin.Claimed!=input.Claimed)return false;
            if(!pin.Claimed)return pin.AdministrativeDistrictGUID==0 && input.AdminCenterTileIndex<0;
            int tile=input.AdminCenterTileIndex;
            if(tile<0 || tile>=game.ExplorationMap.Length || world.TileInfo==null || tile>=world.TileInfo.Length ||
                world.TileInfo[tile].TerritoryIndex!=index || pin.AdministrativeDistrictGUID==0 ||
                pin.AdministrativeDistrictTileIndex!=tile || pin.EmpireIndex!=input.OwnerEmpireIndex ||
                input.SettlementGuid!=0 && pin.SettlementGUID!=input.SettlementGuid ||
                !game.IsPositionExploredFor(tile,viewer))return false;
            if(pin.EmpireIndex==viewer)return true;
            if(game.VisibilityMap==null || tile>=game.VisibilityMap.Length || !game.IsPositionVisibleFor(tile,viewer))
                return false;
            return v.Map.ExploredHexTiles.Exists(h=>h!=null && h.TileIndex==tile &&
                h.VisibleDistrictGuid==pin.AdministrativeDistrictGUID);
        }
    }
}
