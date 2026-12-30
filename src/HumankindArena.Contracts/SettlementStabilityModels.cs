using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class SettlementCompleteState
    {
        /// <summary>
        /// Grouped native <c>RequestPropertyBreakdownEvaluation("PublicOrderTarget")</c> tooltip lines
        /// evaluated on the Sandbox sync thread for viewer-owned cities (same DTO shape as
        /// <see cref="InfluenceBreakdown"/> / <see cref="PollutionBreakdown"/>).
        /// </summary>
        public List<PropertyBreakdownLineDto> StabilityTooltipBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
    }
}
