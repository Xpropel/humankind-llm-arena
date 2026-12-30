#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Client-only derived buyout evaluation over raw native Bridge inputs
    /// (<see cref="AvailableConstructionDto.BuyoutInputs"/>, raw buildability flags, and native affordability).
    /// Strictly separates:
    /// 1. Buildability (<c>IsAvailable</c> / <c>FailureFlags</c> / <c>FullFailureFlags</c>),
    /// 2. Currency channel capability (<see cref="EvaluateChannelEligible"/>),
    /// 3. Affordability (<c>CanAfford*Buyout</c> / <c>CanAffordOrderPopulationBuyout</c>),
    /// 4. Derived buyout failure flags (<see cref="ComputeDerivedBuyoutFailureFlags"/> mirroring
    ///    native <c>AvailableConstructionInfo.ComputeBuyoutFailureFlags</c>), and
    /// 5. Derived clickability (<see cref="IsDerivedBuyoutClickableNow"/>).
    /// Never compiled into Bridge; preserves fallback to legacy archived <c>CanBeBoughtOutWith*</c>
    /// fields only when <c>BuyoutInputs == null</c>.
    /// </summary>
    public static class CatalogBuyoutRules
    {
        private static readonly char[] FlagSeparators = new[] { ',', '|', ' ' };

        /// <summary>
        /// Derives currency-channel capability only (independent of buildability and affordability).
        /// Uses raw native <see cref="CatalogBuyoutInputs"/> when present; falls back to legacy archived
        /// <c>CanBeBoughtOutWith*</c> fields only when <c>BuyoutInputs == null</c>.
        /// </summary>
        public static bool? EvaluateChannelEligible(AvailableConstructionDto row, string currency)
        {
            if (row == null || (currency != "Money" && currency != "Influence" && currency != "Population"))
                return null;
            if (row.BuyoutInputs != null)
                return CatalogBuyoutInputs.EvaluateCurrency(row, currency);
            if (CatalogBuyoutInputs.IsCurrencyDenied(row, currency))
                return false;
            if (CatalogBuyoutInputs.IsSharedParticipation(row))
                return null;
            return currency switch
            {
                "Money" => row.CanBeBoughtOutWithMoney,
                "Influence" => row.CanBeBoughtOutWithInfluence,
                "Population" => row.CanBeBoughtOutWithPopulation,
                _ => null
            };
        }

        /// <summary>
        /// Mirrors native <c>AvailableConstructionInfo.ComputeBuyoutFailureFlags(ActionType)</c>:
        /// starts from the row's raw buildability flags (<c>FullFailureFlags</c> / <c>FailureFlags</c>,
        /// excluding production-only <c>CanOnlyBeBoughtOut</c>), then overlays channel denial
        /// (<c>CanNeverBeBoughtOut</c> / <c>CannotBeBoughtOutWith*</c>) and affordability
        /// (<c>NotEnoughMoney</c> / <c>NotEnoughInfluence</c> / <c>NotEnoughPopulation</c>).
        /// </summary>
        public static IReadOnlyList<string> ComputeDerivedBuyoutFailureFlags(AvailableConstructionDto row, string currency)
        {
            var flags = new List<string>();
            if (row == null || (currency != "Money" && currency != "Influence" && currency != "Population"))
                return flags;

            void AddUnique(string flag)
            {
                if (string.IsNullOrWhiteSpace(flag)) return;
                if (flag.Equals("None", StringComparison.OrdinalIgnoreCase) || flag == "0") return;
                for (int i = 0; i < flags.Count; i++)
                    if (flags[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                        return;
                flags.Add(flag);
            }

            void AddRawFlags(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return;
                string[] parts = raw.Split(FlagSeparators, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    if (part.Equals("CanOnlyBeBoughtOut", StringComparison.OrdinalIgnoreCase))
                        continue;
                    AddUnique(part);
                }
            }

            AddRawFlags(row.FullFailureFlags);
            AddRawFlags(row.FailureFlags);

            bool? canMoney = EvaluateChannelEligible(row, "Money");
            bool? canInfluence = EvaluateChannelEligible(row, "Influence");
            bool? canPopulation = EvaluateChannelEligible(row, "Population");

            if (canMoney == false && canInfluence == false && canPopulation == false)
            {
                AddUnique("CanNeverBeBoughtOut");
                return flags;
            }

            bool? channel = currency == "Money" ? canMoney : currency == "Influence" ? canInfluence : canPopulation;
            if (channel == false)
            {
                AddUnique("CannotBeBoughtOutWith" + currency);
                return flags;
            }

            if (channel == true)
            {
                if (currency == "Money" && row.CanAffordMoneyBuyout == false)
                    AddUnique("NotEnoughMoney");
                else if (currency == "Influence" && row.CanAffordInfluenceBuyout == false)
                    AddUnique("NotEnoughInfluence");
                else if (currency == "Population" &&
                         (row.CanAffordPopulationBuyout == false || row.CanAffordOrderPopulationBuyout == false))
                    AddUnique("NotEnoughPopulation");
            }

            return flags;
        }

        /// <summary>
        /// Returns true only when buildability permits buyout, the requested currency channel is
        /// confirmed eligible, affordability is confirmed true, and derived buyout failure flags are empty.
        /// </summary>
        public static bool IsDerivedBuyoutClickableNow(AvailableConstructionDto row, string currency)
        {
            if (row == null || EvaluateChannelEligible(row, currency) != true)
                return false;

            bool buildableForBuyout = row.IsAvailable || CatalogBuyoutInputs.HasFailureFlag(row, "CanOnlyBeBoughtOut");
            if (!buildableForBuyout)
                return false;

            bool affordable = currency switch
            {
                "Money" => row.CanAffordMoneyBuyout == true,
                "Influence" => row.CanAffordInfluenceBuyout == true,
                "Population" => row.CanAffordPopulationBuyout == true && row.CanAffordOrderPopulationBuyout != false,
                _ => false
            };
            if (!affordable)
                return false;

            return ComputeDerivedBuyoutFailureFlags(row, currency).Count == 0;
        }
    }
}
