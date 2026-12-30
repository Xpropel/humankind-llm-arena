#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    public static class ProductionTimerDisplay
    {
        public static string TimerState(this ArtificialWonderDto row) => row.IsFrozen==true ? "Frozen" : Read(row.RawProductionTimer,row.ProductionTimeState);
        public static string TimerState(this EmpireWideConstructionDto row) => row.Status=="Freezed" || row.IsFrozen==true
            ? "Frozen" : Read(row.RawProductionTimer,row.ProductionTimeState);

        // The UI reports a fixed-point ratio. An old rounded integer cannot
        // replace a missing or contradictory live ratio, or certify completion.
        public static string ProgressLabel(this ArtificialWonderDto row) =>
            row==null || !row.IsClaimedByViewer || EnginePanelInspector.IsWonderCompletedOrDestroyed(row)
                ? null : Progress(row.ProductionInvestedRatio,row.ProgressPercent,null);
        public static string ProgressLabel(this EmpireWideConstructionDto row) =>
            row==null || row.VisibleSiteOnly==true || row.Status is "BoughtOut" or "Finished" or "Cancelled"
                ? null : Progress(row.ProductionInvestedRatio,row.ProgressPercent,row.InvestedPercent);

        private static string Progress(decimal? ratio,int? recorded,float? fallback)
        {
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            if (ratio is decimal fraction)
                return fraction is >=0 and <=1
                    ? "Progress=`"+(fraction*100m).ToString("G29",culture)+"%` (client display of native ratio)"
                    : null;
            if (recorded is >=0 and <=100)return "Progress=`"+recorded.Value.ToString(culture)+"%`";
            if (fallback is not (>=0f and <=1f))return null;
            decimal legacy=BalanceReading.Value(fallback.Value);
            return "Progress=`"+(legacy*100m).ToString("0.0###########################",culture)+"%`";
        }
        private static string Read(int? timer,string recorded) => timer switch
        {
            null=>recorded,
            int.MaxValue=>"NoFiniteEstimate",
            >=0=>"Finite",
            _=>null
        };
    }

    public static class EraDisplay
    {

        public static string StarProgress(int earned,int required) =>
            earned<0?"unknown":required>0?$"{earned}/{required}":$"{earned} earned (no threshold listed)";
    }

    public static class NextFactionChoiceDtoExtensions
    {

        /// <summary>True when a chosen-but-unconfirmed choice is waiting for confirm/cancel.</summary>
        public static bool HasPendingConfirmation(this NextFactionChoiceDto source)
        {
            return source.IsChosen && source.IsConfirmed == false;
        }

        public static bool HasReservation(this EraAndCultureState era) => era != null &&
            (era.HasChosenNextFaction || era.NextFactionChoice?.IsChosen == true ||
             !string.IsNullOrEmpty(era.NextFactionChoice?.NextFactionName) || !string.IsNullOrEmpty(era.NextFactionName));

        public static bool? Confirmation(this EraAndCultureState era)
        {
            var direct=era?.NextFactionChoice?.IsConfirmed;
            var other=era?.IsNextFactionConfirmed;
            if (direct.HasValue && other.HasValue && direct!=other) return null;
            return direct ?? other;
        }

        public static bool MissingChoiceDetails(this EraAndCultureState era) =>
            era.HasReservation() && (!era.Confirmation().HasValue ||
                (string.IsNullOrWhiteSpace(era.NextFactionChoice?.NextFactionName) && string.IsNullOrWhiteSpace(era.NextFactionName)) ||
                (!string.IsNullOrWhiteSpace(era.NextFactionChoice?.NextFactionName) && !string.IsNullOrWhiteSpace(era.NextFactionName) &&
                    era.NextFactionChoice.NextFactionName!=era.NextFactionName));
    }

    public static class CivicChoiceDtoExtensions
    {
        /// <summary>Shallow copy for a single player inspection. The frame shared by parallel readers stays unchanged.</summary>
        public static CivicChoiceDto WithInspectedEffects(this CivicChoiceDto source, List<string> effects, List<string> modifiers)
        {
            var row = source.ShallowCopy();
            row.EffectLines = effects;
            row.CostModifierLines = modifiers;
            return row;
        }
    }

    public static class TenetDtoExtensions
    {
        /// <summary>Shallow copy for a single player inspection. The frame shared by parallel readers stays unchanged.</summary>
        public static TenetDto WithInspectedEffects(this TenetDto source, List<string> effects)
        {
            var row = source.ShallowCopy();
            row.EffectLines = effects;
            return row;
        }
    }

    public static class ArtificialWonderDtoExtensions
    {
        /// <summary>Shallow copy for a single player inspection. The frame shared by parallel readers stays unchanged.</summary>
        public static ArtificialWonderDto WithInspectedEffects(this ArtificialWonderDto source, List<string> effects)
        {
            var row = source.ShallowCopy();
            row.EffectLines = effects;
            return row;
        }
    }
}
