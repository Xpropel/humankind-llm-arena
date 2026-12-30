using System.Collections.Generic;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Viewer-scoped external trade extraction for met Independent Peoples (Minor Factions).
        // Applies the exact same MajorEmpireMet contact gate, TradeViewMarketTab HideEmpireFlags
        // market visibility mask, and revealed-resource FoW filter used for Major trade partners.
        private static void PopulateMinorExternalTrades(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            ExternalTradeInfo[] myExternalTrades)
        {
            if (view?.Meta == null || me == null || !me.IsAlive || me.EmpireIndex < 0 || me.EmpireBits == 0 ||
                gameSnap?.MinorEmpires == null || myExternalTrades == null ||
                view.Diplomacy?.KnownMinorFactions == null || view.Diplomacy.KnownMinorFactions.Count == 0 ||
                view.Meta.EmpireIndex != me.EmpireIndex)
                return;

            int majorEmpireCount = gameSnap.MajorEmpires != null ? gameSnap.MajorEmpires.Length : view.Meta.NumberOfMajorEmpires;
            var metMinors = new Dictionary<int, AIMinorEmpire>();
            for (int i = 0; i < gameSnap.MinorEmpires.Length; i++)
            {
                var minor = gameSnap.MinorEmpires[i];
                if (minor == null || !minor.IsAlive || minor.EmpireIndex < majorEmpireCount) continue;
                if ((minor.MajorEmpireMet & me.EmpireBits) == 0) continue;
                if (minor.RelationPerMajorEmpire == null || me.EmpireIndex < 0 ||
                    me.EmpireIndex >= minor.RelationPerMajorEmpire.Length) continue;
                metMinors[minor.EmpireIndex] = minor;
            }

            if (metMinors.Count == 0) return;

            bool anyMinorTrade = false;
            for (int i = 0; i < view.Diplomacy.KnownMinorFactions.Count; i++)
            {
                var mDto = view.Diplomacy.KnownMinorFactions[i];
                if (mDto == null || !metMinors.ContainsKey(mDto.MinorEmpireIndex)) continue;
                if (!TradeBinding.TryPartner(myExternalTrades, me.EmpireIndex, mDto.MinorEmpireIndex,
                    row => row.OtherEmpireIndex, out var et) || et.ResourceInfos == null)
                    continue;
                mDto.ExternalTrade = ReadVisibleTrade(me, et, true);
                if (mDto.ExternalTrade != null) anyMinorTrade = true;
            }

            if (anyMinorTrade)
                TradeBinding.BindImportPrices(view);
        }
    }
}
