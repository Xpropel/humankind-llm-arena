#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Bind a player-visible extractor selection to the same seat, turn, tile, currency and quote.
    // No settlement-type rule or affordability test is reimplemented here.
    public static class OutpostPurchase
    {
        public static string Review(int me,int turn,ulong settlement,DepositDevelopmentOptionDto d,string currency)
        {
            if (d==null || me<0 || turn<0 || settlement==0 || d.TileIndex<0 || d.DepositIndex<0 ||
                string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) ||
                (currency!="Money" && currency!="Influence" && currency!="Population"))return "";
            string mark=FormattableString.Invariant(
                $"{me}|{turn}|{settlement}|{d.TileIndex}|{d.DepositIndex}|{d.TerritoryIndex}|{d.ResourceName}|{d.ExtractorDefinitionName}|{currency}|{d.AlreadyExtracted}|{d.CanBuyWithInfluence}|{d.CanBuyWithMoney}|{d.CanBuyWithPopulation}");
            string amounts=string.Join("|",ReviewNumber.Bits(d.InfluenceInstantCost),ReviewNumber.Bits(d.InfluenceBuyoutCost),
                ReviewNumber.Bits(d.MoneyInstantCost),ReviewNumber.Bits(d.MoneyBuyoutCost),ReviewNumber.Bits(d.PopulationCost),
                ReviewNumber.Bits(d.PopulationInstantCost),
                ReviewNumber.Bits(d.InfluenceTotalCost),ReviewNumber.Bits(d.MoneyTotalCost),
                ReviewNumber.Price(d.InfluenceTotalExact),ReviewNumber.Price(d.MoneyTotalExact));
            amounts+=FormattableString.Invariant($"|{d.CatalogMatchCount}|{d.SimulationCatalogMatchCount}|{d.IsPlacementValid}|{d.CanAffordInfluence}|{d.CanAffordMoney}|{d.CanAffordPopulation}");
            var check=d.PurchaseChecks;
            if (check!=null)
                amounts+=FormattableString.Invariant($"|ui1|{check.SettlementStatus}|{check.Captured}|{check.MoneyOrder}|{check.InfluenceOrder}|{check.PopulationOrder}|{check.MoneyChannel}|{check.InfluenceChannel}|{check.PopulationChannel}");
            using (var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(mark+"|"+amounts))).Replace("-","");
        }

        public static DepositDevelopmentOptionDto Match(EmpireCompleteHumanView v,IDictionary<string,string> p,out ulong id)
        {
            id=0;
            string Get(string key)=>p.TryGetValue(key,out var s)?s:"";
            if (v?.Meta==null || p==null || v.Settlements==null ||
                !int.TryParse(Get("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
                !ulong.TryParse(Get("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var selected) || selected==0)return null;
            var settlements=v.Settlements.FindAll(a=>a?.SettlementGuid==selected);
            if (settlements.Count!=1)return null;
            var options=settlements[0].DepositDevelopmentOptions?.FindAll(a=>a!=null && a.TileIndex==tile);
            if (options==null || options.Count!=1)return null;
            var d=options[0];
            string quote=Review(v.Meta.EmpireIndex,v.Meta.Turn,selected,d,Get("currency"));
            if (quote=="" || quote!=Get("review") || Get("constructibleName")!=d.ExtractorDefinitionName)return null;
            id=selected;
            return d;
        }
    }
}
