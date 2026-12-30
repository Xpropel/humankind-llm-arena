using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.UI;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AIGameSnapshot=Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static void PopulateCompetitiveDeeds(EmpireCompleteHumanView view,AIEmpire me,AIGameSnapshot game,
            GameSnapshot.Data ui,Dictionary<int,CompetitiveDeedDto> notices)
        {
            var result=view.WondersAndProjects;
            result.CompetitiveDeedsObserved=false;
            if(me==null || me.EmpireIndex!=view.Meta.EmpireIndex || game==null || game.Turn!=view.Meta.Turn)return;
            try
            {
                bool? deedsEnabled = ScenarioL1Access.AreCompetitiveDeedsEnabled();
                if (!deedsEnabled.HasValue)
                {
                    view.DiagnosticsWarnings.Add("CompetitiveDeeds.ScenarioUnknown");
                    return;
                }
                bool enabled = deedsEnabled.Value;
                result.CompetitiveDeedsEnabled=enabled;
                if(!enabled)return;
                FixedPoint? l1FameGainBonus = MetaEraL1Facts.TryReadFameGainBonus(me.EmpireIndex, out FixedPoint l1Bonus)
                    ? (FixedPoint?)l1Bonus
                    : null;
                var actor=TryGetEmpireInfo(ui,me.EmpireIndex);
                if(actor?.EmpireIndex!=me.EmpireIndex)actor=null;
                // Both snapshots carry the unfiltered simulation array. Prefer synchronous
                // AISnapshots.Game.CompetitiveDeedInfo first (ZeroRender-safe) before falling
                // back to 1Hz FameSnapshot.PresentationData. Same player projection is mandatory.
                bool useAi = game.CompetitiveDeedInfo.Data != null && game.CompetitiveDeedInfo.Length > 0;
                var panel = useAi ? null : Snapshots.FameSnapshot?.PresentationData;
                bool usePanel = !useAi && panel != null && panel.CompetitiveDeedInfo.Data != null && panel.CompetitiveDeedInfo.Length > 0;
                var data = useAi ? game.CompetitiveDeedInfo.Data : (usePanel ? panel.CompetitiveDeedInfo.Data : null);
                int count = useAi ? game.CompetitiveDeedInfo.Length : (usePanel ? panel.CompetitiveDeedInfo.Length : 0);
                if(data==null || count<=0 || count>data.Length)return;
                var groups=new Dictionary<string,List<CompetitiveDeedDto>>(StringComparer.Ordinal);
                var order=new List<string>();
                var positions=new Dictionary<CompetitiveDeedDto,int>();
                var db=Databases.GetDatabase<UIMapper>(false);
                for(int i=0;i<count;i++)
                {
                    var raw=data[i];
                    if(StaticString.IsNullOrEmpty(raw.CompetitiveDeedDefinitionName))continue;
                    string key=raw.CompetitiveDeedDefinitionName.ToString();
                    if(!groups.TryGetValue(key,out var rows))
                    {
                        rows=new List<CompetitiveDeedDto>();
                        groups.Add(key,rows);
                        order.Add(key);
                    }
                    UIMapper mapper=null;
                    db?.TryGetValue(raw.CompetitiveDeedDefinitionName,out mapper);
                    var row=ReadDeed(view,l1FameGainBonus,actor,raw,mapper,ui);
                    if(row==null){view.DiagnosticsWarnings.Add("CompetitiveDeeds.Incomplete");return;}
                    rows.Add(row);
                    positions.Add(row,i);
                }
                var shown=order.SelectMany(key=>DeedVisibility.PanelRows(groups[key])).ToList();
                if(game.Turn!=view.Meta.Turn || me.EmpireIndex!=view.Meta.EmpireIndex ||
                    (usePanel && (!ReferenceEquals(panel,Snapshots.FameSnapshot?.PresentationData) ||
                        !ReferenceEquals(panel.CompetitiveDeedInfo.Data,data) || panel.CompetitiveDeedInfo.Length!=count)) ||
                    (!usePanel && (!ReferenceEquals(game.CompetitiveDeedInfo.Data,data) || game.CompetitiveDeedInfo.Length!=count)))return;
                foreach(var row in shown)
                    if(row.IsSpecified==true && positions.TryGetValue(row,out int source))notices.Add(source,row);
                // Preserve only the verified name of an actual, specified card for this viewer.
                // Sort independent of region/deed pool order and never expose the continent index.
                var labels=shown.Where(d=>d.IsSpecified==true && d.ViewerEmpireIndex==me.EmpireIndex &&
                    d.DeedType=="PerContinent" && d.MapTargetName!=null).Select(d=>d.MapTargetName)
                    .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToList();
                if(view.Map!=null)view.Map.DeedContinentNames=labels;
                result.CompetitiveDeeds=shown;
                result.CompetitiveDeedsObserved=true;
            }
            catch(Exception e)
            {
                notices.Clear();
                view.DiagnosticsWarnings.Add("CompetitiveDeeds.Read."+e.GetType().Name);
            }
        }

        private static string DeedContinent(EmpireCompleteHumanView view, GameSnapshot.Data ui, int continent)
        {
            // CompetitiveDeedsUtils.TryFindSpecificParameter resolves only this element's name.
            // Do not let an unexplored territory or another player's world labels witness it.
            if (ui==null || continent<0 || view.Map?.ExploredTerritories==null ||
                ui.ContinentInfo.Data==null || ui.ContinentInfo.Length>ui.ContinentInfo.Data.Length ||
                continent>=ui.ContinentInfo.Length)return null;
            foreach (var area in view.Map.ExploredTerritories)
            {
                if (area==null || area.TerritoryIndex<0)continue;
                var observed=TryGetUiTerritoryInfo(ui,area.TerritoryIndex);
                if (!observed.HasValue || observed.Value.TerritoryIndex!=area.TerritoryIndex ||
                    observed.Value.ContinentIndex!=continent)continue;
                string label=ui.ContinentInfo[continent].ContinentName;
                if (!string.IsNullOrEmpty(label) && label[0]=='%')
                    label=LocalizationResolver.LocalizeKey(label,string.Empty);
                if (string.IsNullOrWhiteSpace(label) || label.TrimStart().StartsWith("%",StringComparison.Ordinal) ||
                    label.Any(char.IsControl))return null;
                return label;
            }
            return null;
        }

        private static CompetitiveDeedDto ReadDeed(EmpireCompleteHumanView view,FixedPoint? l1FameGainBonus,EmpireInfo? actor,
            CompetitiveDeedInfo raw,UIMapper mapper,GameSnapshot.Data ui)
        {
            int seat=view.Meta.EmpireIndex;
            var icons=DeedVisibility.ProjectWinners(view.Meta,seat,raw.NumberOfWinningMajorEmpires,
                raw.WinningMajorEmpireIndices);
            if(icons==null)return null;
            bool won=raw.IsWonBy(seat);
            bool available=raw.CanBeWonBy(seat);
            if(won!=icons.Contains(seat))return null;
            string type=raw.Type.ToString();
            bool mapped=mapper!=null && mapper.GetType().Name=="CompetitiveDeedUIMapper";
            object Field(string name)=>mapped?mapper.GetType().GetField(name)?.GetValue(mapper):null;
            bool? grouped=Field("GroupedUntilWon") as bool?;
            var item=new CompetitiveDeedDto{
                ViewerEmpireIndex=seat,DefinitionName=raw.CompetitiveDeedDefinitionName.ToString(),
                DeedType=type,GroupedUntilWon=grouped,IsSpecified=true,IsActive=raw.IsActive,
                CanBeWonByViewer=available,WonByViewer=won,WinningEmpireIndices=icons,
                FameReward=NativeValue.Number(raw.FameReward),FameRewardExact=NativeValue.Exact(raw.FameReward)};
            if(mapped)
            {
                string title=ResolveLocalizationDisplayText(mapper.Title);
                string description=ResolveLocalizationDisplayText(mapper.Description);
                if(!string.IsNullOrWhiteSpace(title))item.LocalizedName=title;
                if(!string.IsNullOrWhiteSpace(description))item.Description=description;
            }
            if(won && raw.WinningTurnPerWinningMajorEmpireIndex!=null &&
                raw.WinningTurnPerWinningMajorEmpireIndex.Length>=raw.NumberOfWinningMajorEmpires)
            {
                int turn=raw.FindWinningTurn(seat);
                if(turn>=0 && turn<=view.Meta.Turn)item.ViewerWinningTurn=turn;
            }
            // Prefer synchronous L1 MajorEmpire.FameGainBonus (exact IL mirror of EmpireInfo.ComputeFameRewardWithBonus:
            // reward * (1 + FameGainBonus)) before falling back to 1Hz PresentationData EmpireInfo.
            if (l1FameGainBonus.HasValue && NativeValue.Cost(raw.FameReward) && NativeValue.Present(l1FameGainBonus.Value))
                item.ViewerFameRewardExact = NativeValue.ExactPrice(raw.FameReward * ((FixedPoint)1 + l1FameGainBonus.Value));
            else if(actor.HasValue && actor.Value.EmpireIndex==seat && NativeValue.Cost(raw.FameReward) &&
                NativeValue.Present(actor.Value.FameGainBonus))
                item.ViewerFameRewardExact=NativeValue.ExactPrice(actor.Value.ComputeFameRewardWithBonus(raw.FameReward));
            // Bind(false) clears both element fields and RefreshWinners(false)
            // shows no winner icons. Do not look up hidden instances on the map.
            if(!grouped.HasValue || (grouped.Value && available) ||
                (string.IsNullOrEmpty(Field("TitleSpecified") as string) &&
                 string.IsNullOrEmpty(Field("DescriptionSpecified") as string)))return item;
            if(type=="PerContinent" && raw.ElementIndex>=0)
            {
                item.MapTargetName=DeedContinent(view,ui,raw.ElementIndex);
            }
            else if(type=="PerNaturalWonder" && raw.ElementIndex>=0 && ui!=null &&
                ui.NaturalWonderInfo.Data!=null && raw.ElementIndex<ui.NaturalWonderInfo.Length &&
                raw.ElementIndex<ui.NaturalWonderInfo.Data.Length)
            {
                var wonder=ui.NaturalWonderInfo.Data[raw.ElementIndex];
                string name=wonder.NaturalWonderDefinitionName.ToString();
                if(string.IsNullOrWhiteSpace(name))return item;
                var sites=new HashSet<int>();
                if(wonder.WorldPositions!=null)
                    foreach(var p in wonder.WorldPositions)if(p.IsWorldPositionValid())sites.Add(p.ToTileIndex());
                if(wonder.CenterTileIndex>=0)sites.Add(wonder.CenterTileIndex);
                if(view.Map.ExploredHexTiles.Any(h=>h.NaturalWonderName==name && sites.Contains(h.TileIndex) &&
                    h.VisibilityState is "LiveVisible" or "ExploredFogged" or "Detected"))
                    item.MapTargetName=name;
            }
            else if(!StaticString.IsNullOrEmpty(raw.ElementName))
            {
                string element=raw.ElementName.ToString();
                if(type is "PerNationalProject" or "PerRepeatable" or "PerSettlementImprovement" ||
                    (type=="PerTechnology" && view.Technology.AllTechnologies.Count(n=>n.DefinitionName==element)==1))
                    item.ElementName=element;
            }
            return item;
        }
    }
}
