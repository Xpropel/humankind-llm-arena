#nullable disable
using System;
using System.Linq;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class SettlementSiteScope
    {
        public static bool Visible(EmpireCompleteHumanView v,int tile)
        {
            return v?.Map?.ExploredHexTiles!=null && FieldIdentity.Visible(v,tile)!=null &&
                v.Map.ExploredHexTiles.Count(h=>h!=null && h.TileIndex==tile)==1;
        }

        public static bool Deposit(EmpireCompleteHumanView v,int tile)
        {
            if (!Visible(v,tile) || v.Economy?.Resources==null)return false;
            var key=FieldIdentity.Visible(v,tile).ResourceDepositName;
            if (string.IsNullOrWhiteSpace(key))return false;
            var group=v.Economy.Resources.Where(r=>r!=null && (r.MapResourceName==key || r.Name==key)).Take(2).ToArray();
            return group.Length==1 && group[0].MapResourceName==key && group[0].HasAppeared && group[0].IsDiscovered &&
                !string.IsNullOrWhiteSpace(group[0].Name) &&
                v.Economy.Resources.Count(r=>r!=null && (r.Name==group[0].Name || r.MapResourceName==group[0].Name))==1;
        }

        public static bool Disclosable(List<EngineFlags> parts,bool knownDeposit)
        {
            return parts!=null && parts.Count==2 && FormationButtonChecks.SafeFlags(parts) &&
                parts[0].EnumType=="ArmyActionFailureFlags_Part1" && parts[1].EnumType=="ArmyActionFailureFlags_Part2" &&
                parts.All(p=>p.Names.All(name=>name!="TileIsOccupied" && (name!="NoPOIAllowed" || knownDeposit)));
        }

        private static bool Identified(CampPlacementPriceDto price)=>
            price!=null && !string.IsNullOrWhiteSpace(price.GameId) && !string.IsNullOrWhiteSpace(price.LoadId) &&
            price.Viewer>=0 && price.Turn>=0 && price.Frame>=0 && price.ArmyGuid>0 && price.Tile>=0;

        // CampCreationClient.Refresh shows a full placement result on success.
        // On failure it supplies a matching FormatCost parameter for a named
        // money, influence or unit shortfall only. Suppress ambiguous failures.
        private static string CampChannel(List<EngineFlags> masks)
        {
            if (!Disclosable(masks,true) || masks[1].Names.Length!=0 || masks[0].Names.Length>1)return null;
            return masks[0].Names.Length==0 ? "" : masks[0].Names[0];
        }

        private static bool ChannelsMatch(CampPlacementPriceDto price,List<EngineFlags> masks)
        {
            if (!Identified(price))return false;
            var money=price.InstantMoneyCostExact;
            var influence=price.InstantInfluenceCostExact;
            var units=price.InstantUnitCostExact;
            switch(CampChannel(masks))
            {
                case "":return money>=0 && influence>=0 && units>=0;
                case "NotEnoughMoney":return money>0 && !influence.HasValue && !units.HasValue;
                case "NotEnoughInfluence":return !money.HasValue && influence>0 && !units.HasValue;
                case "NotEnoughUnits":return !money.HasValue && !influence.HasValue && units>0;
                default:return false;
            }
        }

        public static bool ObservedCampChannels(CampPlacementPriceDto price,List<EngineFlags> masks)
        {
            if (price==null)return false;
            switch(CampChannel(masks))
            {
                case "":break;
                case "NotEnoughMoney":price.InstantInfluenceCostExact=price.InstantUnitCostExact=null;break;
                case "NotEnoughInfluence":price.InstantMoneyCostExact=price.InstantUnitCostExact=null;break;
                case "NotEnoughUnits":price.InstantMoneyCostExact=price.InstantInfluenceCostExact=null;break;
                default:return false;
            }
            return ChannelsMatch(price,masks);
        }

        public static bool HasCampButton(FormationMenu menu)=>menu?.Buttons!=null &&
            menu.Buttons.Count(b=>b!=null && b.Name=="CreateCamp" && b.Ready==true &&
                b.FailureFlags!=null && Disclosable(b.FailureFlags,true) && b.FailureFlags.All(f=>f.Names.Length==0))==1;

        public static bool SameCampPrice(CampPlacementPriceDto price,string game,string load,int viewer,int turn,
            int frame,ulong army,int tile,List<EngineFlags> masks)=>ChannelsMatch(price,masks) && price.GameId==game && price.LoadId==load &&
            price.Viewer==viewer && price.Turn==turn && price.Frame==frame && price.ArmyGuid==army && price.Tile==tile;

        public static bool Safe(FormationMenu menu,FormationSelection q)
        {
            var site=menu.CurrentSettlementSite;
            return site==null || (!q.Air && site.Tile==q.Tile && site.Frame>=q.FromFrame && site.Frame<=menu.Frame &&
                (site.CreateCamp!=null || site.FoundCity!=null) &&
                (site.CampPrice==null || site.CreateCamp!=null && site.Frame.HasValue && HasCampButton(menu) &&
                    SameCampPrice(site.CampPrice,q.GameId,q.LoadId,q.Viewer,q.Turn,site.Frame.Value,q.Formation,q.Tile,site.CreateCamp)) &&
                (site.CreateCamp==null || Disclosable(site.CreateCamp,true)) &&
                (site.FoundCity==null || Disclosable(site.FoundCity,true)));
        }

        public static bool Bound(FormationMenu menu,EmpireCompleteHumanView v)
        {
            var site=menu.CurrentSettlementSite;
            if (site==null)return true;
            if (menu.Selection==null || !menu.Selection.Matches(v) || !Safe(menu,menu.Selection) ||
                !site.Tile.HasValue || !Visible(v,site.Tile.Value))return false;
            bool known=Deposit(v,site.Tile.Value);
            return (site.CreateCamp==null || Disclosable(site.CreateCamp,known)) &&
                (site.FoundCity==null || Disclosable(site.FoundCity,known));
        }
    }
}
