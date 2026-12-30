#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static class ConsulateChoice
    {
        public static bool Covers(string kind)=>kind=="consulate_agreement" || kind=="leverage_action" ||
            kind=="demilitarize_territory";

        public static bool Valid(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r,ConsulateOption x) =>
            ConsulateBinding.BoundCell(m,r,x);

        public static bool Offered(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r,ConsulateOption x) =>
            ConsulateBinding.PanelButton(m,r,x) && x.Flags=="None" &&
            r.ConsulateOptions.Count(a=>a!=null && a.Action==x.Action && a.Agreement==x.Agreement)==1;

        public static bool ScopedAgreements(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r,bool? expansion)
        {
            if (m==null || r==null || r.ConsulateOptions==null || r.ConsulateAgreements==null)return false;
            var p=r.PendingConsulateProposition;
            bool quotes=r.ConsulatePanelProposeInfluence.HasValue || r.ConsulateOrderProposeInfluence.HasValue;
            if (r.ConsulateOptions.Count==0 && !quotes && p==null && r.ConsulateAgreements.Count==0)return true;
            int me=m.EmpireIndex, peer=r.OtherEmpireIndex;
            if (me==peer || !DiplomaticViewerRules.KnowsMajor(m,peer) || DiplomaticViewerRules.PartialContact(r) ||
                p!=null && !DiplomaticViewerRules.IsBilateralProposal(me,peer,p.InitiatorEmpireIndex,p.SignerEmpireIndex) ||
                r.ConsulateAgreements.Any(x=>x==null || x.InitiatorEmpireIndex>=0 &&
                    x.InitiatorEmpireIndex!=me && x.InitiatorEmpireIndex!=peer))return false;
            if ((quotes || r.ConsulateOptions.Count!=0) && (expansion!=true || r.OtherIsAlive!=true))return false;
            return r.ConsulateOptions.All(x=>Valid(m,r,x)) &&
                !r.ConsulateOptions.GroupBy(x=>new{x.Agreement,x.Action}).Any(g=>g.Count()!=1);
        }

        // Preserve signed effects. Stocks and costs use the nonnegative price
        // domain. Legacy Single values lack a raw amount and can be unknown.
        private static decimal? Read(float? value,decimal? exact,bool signed) =>
            signed ? ReviewNumber.Signed(exact,value) : ReviewNumber.Charge(exact,value);
        public static decimal? LeverageStock(MajorDiplomaticRelationDto r)=>Read(r?.MyLeverageStock,r?.MyLeverageStockExact,false);
        public static decimal? Cost(LeverageActionDto x)=>Read(x?.LeveragePointCost,x?.LeveragePointCostExact,false);
        public static decimal? Effect(LeverageActionDto x)=>Read(x?.Value,x?.ValueExact,true);
        public static bool AvailableFor(MajorDiplomaticRelationDto r,LeverageActionDto x)=>
            CanUse(x) && LeverageStock(r)>=Cost(x);

        public static bool VisibleItem(LeverageActionDto row) => row!=null &&
            row.FailureFlags?.Split(',', '|').Any(token=>token.Trim()=="FeatureNotImplemented")!=true;

        public static bool CanUse(LeverageActionDto x)=>x!=null && x.IsAvailable && x.FailureFlags=="None" &&
            !string.IsNullOrWhiteSpace(x.Name) && x.Name.StartsWith("Leverage",StringComparison.Ordinal) &&
            !x.Name.EndsWith("_Deprecated",StringComparison.Ordinal) && Cost(x).HasValue;

        public static bool CanSee(EmpireCompleteHumanView v,TerritoryCompleteState t) =>
            ConsulateBinding.CanSee(v, t);

        public static bool Scoped(EmpireCompleteHumanView v)
        {
            if (v?.Diplomacy==null || v.Meta==null)return false;
            foreach (var r in v.Diplomacy.MajorRelations)
                if (!ScopedAgreements(v.Meta,r,v.Diplomacy.ExpansionActive))return false;
            var area=v.Diplomacy.Demilitarization;
            if (area==null)return true;
            bool Known(int id)=>v.Map.ExploredTerritories.Count(t=>t.TerritoryIndex==id && CanSee(v,t))==1;
            return area.Viewer==v.Meta.EmpireIndex && area.Turn==v.Meta.Turn && area.Eligible!=null &&
                v.Diplomacy.ExpansionActive==true && v.Map?.HexTilesIncluded==true &&
                (!area.ActiveTerritory.HasValue || Known(area.ActiveTerritory.Value)) &&
                area.Eligible.Count==area.Eligible.Distinct().Count() && area.Eligible.All(Known) &&
                area.TerritoryFlags!=null && area.TerritoryFlags.Keys.All(Known);
        }

        public static bool Available(EmpireCompleteHumanView v) =>
            v?.Diplomacy?.ExpansionActive==true && Scoped(v) &&
            (v.Diplomacy.Demilitarization?.Eligible.Count>0 || v.Diplomacy.MajorRelations.Any(r=>
                r.OtherIsAlive==true && r.OtherEmpireIndex!=v.Meta.EmpireIndex && DiplomaticViewerRules.KnowsMajor(v.Meta,r.OtherEmpireIndex) &&
                (r.ConsulateOptions.Any(x=>Offered(v.Meta,r,x)) || v.Diplomacy.HasConsulate && r.LeverageActions.Any(x=>AvailableFor(r,x)))));

        public static string Review(EmpireCompleteHumanView v,string kind,IDictionary<string,string> a)
        {
            if (v?.Diplomacy?.ExpansionActive!=true)return "";
            string digest=ConsulateBinding.Review(v,kind,a);
            if (string.IsNullOrEmpty(digest))return "";
            if (kind=="demilitarize_territory")
            {
                var area=v.Diplomacy.Demilitarization;
                return area.Cooldown==0 && area.Flags=="None" && area.Eligible.Contains(int.Parse(a["territoryIndex"],CultureInfo.InvariantCulture)) ? digest : "";
            }
            int to=int.Parse(a["otherEmpireIndex"],CultureInfo.InvariantCulture);
            var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==to);
            if (kind=="leverage_action")return v.Diplomacy.HasConsulate && r.LeverageActions.Any(x=>x.Name==a["action"] && AvailableFor(r,x))?digest:"";
            return r.ConsulateOptions.Any(x=>x.Action==a["action"] && x.Agreement==a["agreement"] && Offered(v.Meta,r,x))?digest:"";
        }

    }
}
