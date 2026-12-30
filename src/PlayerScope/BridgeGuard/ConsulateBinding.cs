#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class ConsulateBinding
    {
        public static bool Covers(string kind)=>kind=="consulate_agreement" || kind=="leverage_action" ||
            kind=="demilitarize_territory";

        // The same proposition is mirrored in the viewer's embassy and the
        // human panel. Never use the host's selected diplomatic cursor.
        public static bool Incoming(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r)
        {
            var p=r?.PendingConsulateProposition;
            return m!=null && p!=null && p.Status=="Proposed" && p.InitiatorEmpireIndex==r.OtherEmpireIndex &&
                r.OtherEmpireIndex>=0 && r.OtherEmpireIndex!=m.EmpireIndex && p.SignerEmpireIndex==m.EmpireIndex &&
                !DiplomaticViewerRules.PartialContact(r) && !string.IsNullOrEmpty(p.AgreementType);
        }

        public static bool BoundCell(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r,ConsulateOption x) =>
            m!=null && r!=null && x!=null && x.Viewer==m.EmpireIndex && x.Turn==m.Turn &&
            x.Peer==r.OtherEmpireIndex && x.Peer!=x.Viewer && DiplomaticViewerRules.KnowsMajor(m,x.Peer) &&
            r.OtherIsAlive==true && !DiplomaticViewerRules.PartialContact(r) &&
            !string.IsNullOrEmpty(x.Agreement) && !string.IsNullOrEmpty(x.Flags) && !string.IsNullOrEmpty(x.Action);

        private static bool Reply(string action)=>action=="Accept" || action=="Refuse";

        // A zero failure cell is not a button. The native cursor selects the
        // pending item even for Countered. Only OtherHasMadeProposal (incoming
        // Proposed) shows replies. Both pending states lock the other items.
        public static bool PanelButton(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r,ConsulateOption x)
        {
            if (!BoundCell(m,r,x) || r.ConsulateAgreements==null)return false;
            var p=r.PendingConsulateProposition;
            if (p!=null && (p.Status=="Proposed" || p.Status=="Countered"))
                return Reply(x.Action) && Incoming(m,r) && p.AgreementType==x.Agreement &&
                    p.TurnProposed>=0 && p.TurnProposed<=m.Turn;
            var items=r.ConsulateAgreements.Where(a=>a!=null && a.AgreementType==x.Agreement).Take(2).ToArray();
            if (x.Action=="Cancel")
                return items.Length==1 && (items[0].State=="Accepted" || items[0].State=="Frozen");
            return x.Action=="Propose" && items.Length==0;
        }

        public static bool CanSee(EmpireCompleteHumanView v,TerritoryCompleteState t)
        {
            if (v?.Meta==null || t==null || t.TerritoryIndex<0 || v.Map?.HexTilesIncluded!=true)return false;
            if (v.Meta.EmpireIndex>=0 && t.OwnerEmpireIndex==v.Meta.EmpireIndex)return true;
            if (!(t.OwnerEmpireIndex is int owner))return false;
            if (owner>=0)
            {
                bool known = v.Meta.NumberOfMajorEmpires>0 && owner>=v.Meta.NumberOfMajorEmpires
                    ? v.Diplomacy?.KnownMinorFactions!=null &&
                      v.Diplomacy.KnownMinorFactions.Any(m=>m!=null && m.MinorEmpireIndex==owner)
                    : DiplomaticViewerRules.KnowsMajor(v.Meta,owner);
                if (!known)return false;
            }
            if (t.AdminCenterTileIndex>=0)
                return FieldIdentity.Visible(v,t.AdminCenterTileIndex)?.TerritoryIndex==t.TerritoryIndex;
            // A missing center can be a fogged one. Only a fully visible territory qualifies.
            return t.TotalTileCount>0 && v.Map.ExploredHexTiles.Count(h=>h.TerritoryIndex==t.TerritoryIndex &&
                h.VisibilityState=="LiveVisible")==t.TotalTileCount;
        }

        private static string Hash(params object[] fields)
        {
            string text=string.Join("|",fields.Select(x=>x is float f?ReviewNumber.Bits(f):Convert.ToString(x,CultureInfo.InvariantCulture)));
            using(var h=SHA256.Create())return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        public static string Review(EmpireCompleteHumanView v,string kind,IDictionary<string,string> a)
        {
            if (!Covers(kind) || a==null || v?.Meta==null || v.Diplomacy==null || v.Meta.EmpireIndex<0)return "";
            string Get(string key)=>a.TryGetValue(key,out var z)?z:"";
            if (!int.TryParse(Get(kind=="demilitarize_territory"?"territoryIndex":"otherEmpireIndex"),
                NumberStyles.None,CultureInfo.InvariantCulture,out int to))return "";
            int me=v.Meta.EmpireIndex,turn=v.Meta.Turn;
            if (kind=="demilitarize_territory")
            {
                if (a.Keys.Any(k=>k!="territoryIndex" && k!="review"))return "";
                var area=v.Diplomacy.Demilitarization;
                if (area==null || area.Viewer!=me || area.Turn!=turn ||
                    !(area.TerritoryFlags.ContainsKey(to) || area.Eligible.Contains(to)))return "";
                var t=v.Map.ExploredTerritories.SingleOrDefault(z=>z.TerritoryIndex==to);
                if (t==null || !CanSee(v,t))return "";
                return Hash(kind,me,turn,to,t.OwnerEmpireIndex,t.AdminCenterTileIndex,area.ActiveTerritory,area.Duration,area.TerritoryFlags.TryGetValue(to,out var flags)?flags:null);
            }
            var found=v.Diplomacy.MajorRelations.Where(r=>r.OtherEmpireIndex==to && r.OtherIsAlive==true).Take(2).ToList();
            if (found.Count!=1 || to==me || !DiplomaticViewerRules.KnowsMajor(v.Meta,to))return "";
            var rel=found[0];
            string name=Get("action");
            if (kind=="leverage_action")
            {
                if (a.Keys.Any(k=>k!="otherEmpireIndex" && k!="action" && k!="review"))return "";
                var choices=rel.LeverageActions.Where(q=>q.Name==name).Take(2).ToArray();
                if (choices.Length!=1)return "";
                var x=choices[0];
                var demands=v.Diplomacy.Demands.Where(z=>z.InitiatorEmpireIndex==me && z.TargetEmpireIndex==to)
                    .OrderBy(z=>z.Index).Select(z=>Hash(z.Index,z.Status,z.TurnCreated,z.GrievanceCount,z.MoneyValue,ReviewNumber.Price(z.MoneyValueExact),z.TargetGainType,z.TargetTerritoryIndex));
                return Hash(kind,me,to,turn,name,x.LeveragePointCost,x.Value,ReviewNumber.Price(x.LeveragePointCostExact),ReviewNumber.Price(x.ValueExact),x.AppliedStatusName,x.DurationTurns,x.LastUsedTurn,
                    name=="LeverageEnforceDemands"?string.Join(",",demands):"");
            }
            string agreement=Get("agreement");
            if (v.Diplomacy.ExpansionActive!=true || rel.ConsulateOptions==null ||
                a.Keys.Any(k=>k!="otherEmpireIndex" && k!="action" && k!="agreement" && k!="review"))return "";
            var cells=rel.ConsulateOptions.Where(x=>x!=null && x.Agreement==agreement && x.Action==name).Take(2).ToArray();
            if (cells.Length!=1 || cells[0].Flags!="None" || !PanelButton(v.Meta,rel,cells[0]))return "";
            var p=rel.PendingConsulateProposition;
            if (Reply(name))
                return Hash(kind,me,turn,to,agreement,name,p.InitiatorEmpireIndex,p.SignerEmpireIndex,p.Status,p.TurnProposed,p.Bribe,ReviewNumber.Price(p.BribeExact));
            if (name=="Propose")
                return Hash(kind,me,turn,to,agreement,name,ReviewNumber.Price(rel.ConsulatePanelProposeInfluence),
                    ReviewNumber.Price(rel.ConsulateOrderProposeInfluence));
            var old=rel.ConsulateAgreements.FirstOrDefault(x=>x.AgreementType==agreement);
            return Hash(kind,me,turn,to,agreement,name,old?.InitiatorEmpireIndex,old?.State,old?.TurnActivated);
        }
    }
}
