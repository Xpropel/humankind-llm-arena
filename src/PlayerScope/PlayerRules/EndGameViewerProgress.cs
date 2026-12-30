#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Derive public progress from the same standings and personal diplomatic ties available to the
    /// player. Reading the entire world's LiegeIndex array would reveal events even before contact.
    /// </summary>
    public static class EndGameViewerProgress
    {
        // Used only when upgrading older host-side records. Normal readers call
        // Counter and Standing without changing any part of the native observation.
        public static void UpdateVisibleCounters(EmpireCompleteHumanView view)
        {
            var end=view?.Meta?.EndGame;
            if (end?.Conditions==null)return;
            foreach (var rule in end.Conditions)
                if (rule!=null)rule.ProgressText=Counter(view,rule);
        }

        public static string Counter(EmpireCompleteHumanView view,EndGameConditionDto rule)
        {
            var end=view?.Meta?.EndGame;
            if (end==null || rule==null || rule.IsHidden || rule.IsEnabled!=true ||
                view.UnavailableSections?.Contains("Domain1.Meta")==true) return "";
            switch(rule.TypeName)
            {
                case "TurnLimit":
                    if (end.TurnLimit>0 && end.IsEndless!=true)
                        return FormattableString.Invariant($"Turn={view.Meta.Turn}/{end.TurnLimit}");
                    break;
                case "EraLimit":
                    if (rule.EraLimit>=0 && view.EraAndCulture!=null &&
                        !view.UnavailableSections.Contains("Domain2.EraAndCulture"))
                        return FormattableString.Invariant($"OwnEra={view.EraAndCulture.CurrentEraIndex}, OwnStars={view.EraAndCulture.EraStarsEarned}");
                    break;
                case "Pollution":
                    var e=view.Economy;
                    if (e?.PollutionEnabled==true && view.UnavailableSections?.Contains("Domain3.Economy")!=true)
                    {
                        var stock=Reading(e.GlobalPollutionStockExact,e.GlobalPollutionStock);
                        var threshold=Reading(e.GlobalEndGamePollutionThresholdExact,e.GlobalEndGamePollutionThreshold);
                        if (stock>=0m && threshold>=0m)
                            return FormattableString.Invariant($"GlobalPollution={stock:G29}/{threshold:G29}");
                    }
                    break;
                case "ValueThreshold":
                case "ValueTreshold":
                    if (rule.ThresholdType=="Fame" && Reading(view.Meta.OwnFameExact,view.Meta.OwnFame) is decimal fame)
                        return FormattableString.Invariant($"OwnFame={fame:G29}");
                    break;
                case "EmpireEliminated":
                    var lost=FromView(view).EliminatedEmpireIndices;
                    if (lost.Count>0) return "Known eliminations from standings=["+string.Join(",",lost.ConvertAll(i=>"E"+i))+"]";
                    break;
            }
            return "";
        }

        public static LastHumanStandingProgressDto Standing(EmpireCompleteHumanView view)
        {
            var end=view?.Meta?.EndGame;
            if (end?.Conditions==null || view.UnavailableSections?.Contains("Domain1.Meta")==true) return null;
            var name=string.IsNullOrWhiteSpace(end.ActiveDefinitionName) ? end.DefinitionName : end.ActiveDefinitionName;
            if (name!="EndGameDefinition_LastHumanStanding") return null;
            bool Enabled(string type)=>end.Conditions.Exists(c=>c!=null && !c.IsHidden && c.IsEnabled==true && c.TypeName==type);
            bool vassals=Enabled("AllEmpireVassalized") || Enabled("AllPlayerVassalized"), elimination=Enabled("EmpireEliminated");
            if (!vassals && !elimination && !Enabled("Pollution")) return null;
            var result=FromView(view);
            if (!vassals) result.VassalizedEmpireIndices.Clear();
            if (!elimination) result.EliminatedEmpireIndices.Clear();
            var e=view.Economy;
            var pollution=end.Conditions.Find(c=>c!=null && !c.IsHidden && c.IsEnabled==true && c.TypeName=="Pollution");
            if (pollution!=null && e?.PollutionEnabled==true && view.UnavailableSections?.Contains("Domain3.Economy")!=true)
            {
                result.PollutionTriggerEnabled=true;
                result.GlobalPollutionStock=e.GlobalPollutionStock;
                result.GlobalPollutionStockExact=e.GlobalPollutionStockExact;
                result.GlobalPollutionThreshold=e.GlobalEndGamePollutionThreshold;
                result.GlobalPollutionThresholdExact=e.GlobalEndGamePollutionThresholdExact;
                // A reading above a threshold does not prove that the game triggered.
                if (pollution.IsTriggered==true && end.TriggeredConditionType=="Pollution" &&
                    (end.EndGameStatus=="LastTurn" || end.EndGameStatus=="EndGame"))
                    result.GlobalPollutionReached=true;
            }
            return result;
        }

        private static decimal? Reading(decimal? exact, float? legacy)
        {
            if (exact.HasValue) return exact;
            if (!(legacy is float number) || float.IsNaN(number) || float.IsInfinity(number)) return null;
            return decimal.TryParse(number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal value)
                ? (decimal?)value : null;
        }

        public sealed class ViewerPublicProximity
        {
            public bool StandingsValid { get; set; }
            public int TotalMajorEmpireCount { get; set; }
            public int KnownMajorEmpireCount { get; set; }
            public int KnownLivingMajorCount { get; set; }
            public int KnownEliminatedMajorCount { get; set; }
            public bool SelfAlive { get; set; }
            public bool DiplomacyAvailable { get; set; }
            public int? VerifiedLiegeEmpireIndex { get; set; }
            public List<int> DirectVassalEmpireIndices { get; set; } = new List<int>();
            public List<int> EliminatedEmpireIndices { get; set; } = new List<int>();
        }

        public static ViewerPublicProximity ReadProximity(EmpireCompleteHumanView view)
        {
            var proximity = new ViewerPublicProximity();
            var meta = view?.Meta;
            if (meta == null || meta.NumberOfMajorEmpires <= 0 || meta.EmpireIndex < 0 ||
                meta.EmpireIndex >= meta.NumberOfMajorEmpires || meta.KnownFameStandings == null)
                return proximity;

            if (view.UnavailableSections?.Contains("Domain1.Meta")==true) return proximity;
            var alive=new Dictionary<int,bool>();
            foreach (var row in meta.KnownFameStandings)
            {
                if (row==null || row.EmpireIndex<0 || row.EmpireIndex>=meta.NumberOfMajorEmpires ||
                    row.IsSelf!=(row.EmpireIndex==meta.EmpireIndex) || !alive.TryAdd(row.EmpireIndex,row.IsAlive))
                    return proximity;
            }
            if (!alive.TryGetValue(meta.EmpireIndex,out bool selfAlive) || selfAlive!=meta.IsAlive) return proximity;

            proximity.StandingsValid = true;
            proximity.TotalMajorEmpireCount = meta.NumberOfMajorEmpires;
            proximity.KnownMajorEmpireCount = alive.Count;
            proximity.SelfAlive = selfAlive;
            foreach (var row in meta.KnownFameStandings)
            {
                if (row.IsAlive) proximity.KnownLivingMajorCount++;
                else
                {
                    proximity.KnownEliminatedMajorCount++;
                    proximity.EliminatedEmpireIndices.Add(row.EmpireIndex);
                }
            }

            var dip=view.Diplomacy;
            if (!selfAlive || dip==null || view.UnavailableSections?.Contains("Domain10.Diplomacy")==true ||
                dip.GrievanceViewerEmpireIndex>=0 && dip.GrievanceViewerEmpireIndex!=meta.EmpireIndex) return proximity;

            proximity.DiplomacyAvailable = true;
            // Native public rows contain personal links, never a world sovereign count.
            int liege=dip.LiegeEmpireIndex;
            if (liege>=0 && liege!=meta.EmpireIndex && alive.TryGetValue(liege,out bool knownAlive) && knownAlive &&
                dip.VassalEmpireIndices?.Contains(liege)!=true)
            {
                proximity.VerifiedLiegeEmpireIndex = liege;
                return proximity;
            }

            foreach (var row in meta.KnownFameStandings)
                if (row.IsAlive && !row.IsSelf && row.EmpireIndex!=liege &&
                    dip.VassalEmpireIndices?.Contains(row.EmpireIndex)==true)
                    proximity.DirectVassalEmpireIndices.Add(row.EmpireIndex);
            return proximity;
        }

        public static LastHumanStandingProgressDto FromView(EmpireCompleteHumanView view)
        {
            var result = new LastHumanStandingProgressDto();
            var proximity = ReadProximity(view);
            if (!proximity.StandingsValid)
                return result;

            result.TotalMajorEmpireCount = proximity.TotalMajorEmpireCount;
            result.EliminatedEmpireIndices.AddRange(proximity.EliminatedEmpireIndices);
            // Never list the viewer's own index as if it were an external direct vassal,
            // and never compute a world sovereign count from personal diplomatic ties.
            result.VassalizedEmpireIndices.AddRange(proximity.DirectVassalEmpireIndices);
            return result;
        }
    }
}
