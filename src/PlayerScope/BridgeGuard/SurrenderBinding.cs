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
    public class SurrenderBinding
    {
        public int Other;
        public string Op;
        public bool Submit;
        public bool? Submission;
        public readonly Dictionary<int,bool> Lands = new Dictionary<int,bool>();
        public readonly Dictionary<int,bool> Demands = new Dictionary<int,bool>();
        private bool IncomingChoice;
        public bool ClaimChoiceMatches(EmpireCompleteHumanView v,SurrenderPropositionDto current)
        {
            if (Demands.Count==0)return true;
            if (v?.Meta==null || current==null)return false;
            if (!DemandIdentity.Current(v.Meta))return !IncomingChoice;
            return IncomingChoice==(current.WinnerEmpireIndex!=v.Meta.EmpireIndex) && current.DemandTerms!=null &&
                Demands.All(x=>current.DemandTerms.Count(t=>t.DemandIndex==x.Key &&
                    DemandIdentity.ValidTerm(v.Meta,current,t,v.Diplomacy.Demands))==1);
        }
        public int EditCount => (Submission.HasValue?1:0)+Lands.Count+Demands.Count;
        public bool Edits => EditCount>0;
        public bool Force => Op=="force";
        public bool Configuring => Op=="propose" || Force;

        // A button is bound to the position in IncludedDemands. The position
        // can change when the native array is rebuilt or includes empty slots.
        public static int? DemandPosition<T>(T[] terms,int? poolIndex,Func<T,int> key)
        {
            if (terms==null || !poolIndex.HasValue || poolIndex.Value<0 || key==null)return null;
            int? position=null;
            for(int i=0;i<terms.Length;i++)
            {
                if (key(terms[i])!=poolIndex.Value)continue;
                if (position.HasValue)return null;
                position=i;
            }
            return position;
        }

        public static bool IsDraft(SurrenderPropositionDto s) => s!=null &&
            (s.Status=="Draft" || s.Status=="None" && (s.EditorSlot=="CurrentSurrenderToOtherProposition" ||
             s.EditorSlot=="ForcedOtherToSurrenderProposition"));
        public static bool ForceSlot(SurrenderPropositionDto s) => IsDraft(s) &&
            (s.EditorSlot=="ForcedOtherToSurrenderProposition" ||
             s.Status=="Draft" && s.EditorSlot==null && s.EmpireToFill>=0 && s.EmpireToFill==s.WinnerEmpireIndex);

        // A pool entry can retain the prior submission flag while being edited.
        // Only a submitted proposition identifies an actor who can answer.
        public static int? ReplyEmpire(SurrenderPropositionDto s)
        {
            if (s==null || s.EditorSlot!=null || s.Status!="Proposed" && s.Status!="Countered" ||
                !s.IsForced.HasValue || s.WinnerEmpireIndex<0 || s.LoserEmpireIndex<0 ||
                s.WinnerEmpireIndex==s.LoserEmpireIndex)return null;
            return s.IsForced.Value ? s.LoserEmpireIndex : s.WinnerEmpireIndex;
        }

        // The allocator slot is shared across negotiations. Bind it inside the current
        // viewer and load without exposing that index or a correlation between the two players.
        // The identity remains stable through one edit. Review below also covers the terms.
        public static string OfferKey(string secret, int viewer, int turn, int winner, int loser, int slot)
        {
            if (string.IsNullOrEmpty(secret) || viewer<0 || winner<0 || loser<0 || winner==loser ||
                (viewer!=winner && viewer!=loser) || turn<0 || slot<0) return null;
            string input=FormattableString.Invariant($"surrender/v1/{viewer}/{turn}/{winner}/{loser}/{slot}");
            using (var mac=new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
                return BitConverter.ToString(mac.ComputeHash(Encoding.UTF8.GetBytes(input))).Replace("-","");
        }

        public static bool IsPrivateOffer(SurrenderPropositionDto p) => p!=null &&
            !p.PoolAllocationIndex.HasValue && p.OfferReference!=null && p.OfferReference.Length==64 &&
            p.OfferReference.All(Uri.IsHexDigit);

        public static bool SameOffer(SurrenderPropositionDto a,SurrenderPropositionDto b)
        {
            if (a==null || b==null || a.WinnerEmpireIndex!=b.WinnerEmpireIndex || a.LoserEmpireIndex!=b.LoserEmpireIndex)
                return false;
            if (a.OfferReference!=null || b.OfferReference!=null)
                return IsPrivateOffer(a) && IsPrivateOffer(b) && a.OfferReference==b.OfferReference;
            // Off-line evidence from before this protocol had the actual index.
            return a.PoolAllocationIndex>=0 && b.PoolAllocationIndex==a.PoolAllocationIndex;
        }

        public static string Review(SurrenderPropositionDto s)
        {
            if (s==null)return "";
            var values=new List<string> { s.WinnerEmpireIndex.ToString(),s.LoserEmpireIndex.ToString(),s.EmpireToFill.ToString(),
                s.OfferReference ?? s.PoolAllocationIndex?.ToString(CultureInfo.InvariantCulture),IsDraft(s) ? null : s.ProposedAtTurn?.ToString(CultureInfo.InvariantCulture),
                s.Status,IsDraft(s) ? null : s.IsForced?.ToString(),s.EditorSlot,s.ReceivesEdits?.ToString(),s.IncludedTermsComplete?.ToString(),
                ReviewNumber.Bits(s.WinnerWarScore)+"/"+ReviewNumber.Price(s.WinnerWarScoreExact),s.MoneyRetributionIncluded.ToString(),
                s.MoneyRetributionCount?.ToString(CultureInfo.InvariantCulture)??"?",ReviewNumber.Bits(s.MoneyRetributionGainPer)+"/"+ReviewNumber.Price(s.MoneyRetributionGainPerExact),
                ReviewNumber.Bits(s.MoneyRetributionWarCostPer)+"/"+ReviewNumber.Price(s.MoneyRetributionWarCostPerExact),
                s.SubmissionIncluded.ToString(),ReviewNumber.Bits(s.SubmissionWarCost)+"/"+ReviewNumber.Price(s.SubmissionWarCostExact),
                ReviewNumber.Bits(s.OverallDemandCost)+"/"+ReviewNumber.Price(s.OverallDemandCostExact),s.SubmissionFailureFlags,s.MustIncludeDemands?.ToString(),
                ReviewNumber.Bits(s.IncludedDemandCost)+"/"+ReviewNumber.Price(s.IncludedDemandCostExact),
                ReviewNumber.Bits(s.IncludedTerritoriesCost)+"/"+ReviewNumber.Price(s.IncludedTerritoriesCostExact) };
            foreach (var t in s.TerritoryTerms.OrderBy(x=>x.TerritoryIndex))
                values.Add($"T{t.TerritoryIndex}/{t.Included}/{t.FailureFlags}/{t.Connectivity}/{t.TargetedByDemandCount}/"+ReviewNumber.Bits(t.WarCost)+"/"+ReviewNumber.Price(t.WarCostExact));
            // V1 serialized a bool on each claim. Preserve those bytes for old
            // reviews. Current-only claims cannot share their review with V1.
            if (s.DemandTerms.Any(d=>!d.IsObsolete.HasValue))values.Add("surrender/current-claims/v2");
            foreach (var d in s.DemandTerms.OrderBy(x=>x.DemandIndex))
                values.Add($"D{d.DemandIndex}/{d.IncomingReference}/{d.Included}/{d.IsObsolete}/{d.NumberOfGrievances}/{d.DemandGainType}/{d.CurrentStatus}/{d.CurrentValidity}/{ReviewNumber.Price(d.MoneyPerGrievanceExact)}/{ReviewNumber.Bits(d.MoneyPerGrievance)}/{d.ClaimCreated}/{d.GrievanceType}/{d.TargetTerritoryIndex}/{d.TargetGainParamName}/{ReviewNumber.Price(d.MoneyGainedForObsolescence)}/"+
                    FormattableString.Invariant($"{ReviewNumber.Price(d.MoneyAmount)}/{ReviewNumber.Bits(d.ConversionGain)}/{ReviewNumber.Price(d.ConversionGainExact)}/")+ReviewNumber.Bits(d.WarCostPerGrievance)+"/"+ReviewNumber.Price(d.WarCostPerGrievanceExact));
            using (var sha=System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("|",values))));
        }

        // Live authors must choose draft versus submission. Archived receipts can
        // still be parsed independently without replaying an implicit choice.
        public static T ParsePlayerInput<T>(IDictionary<string,string> p) where T:SurrenderBinding,new()
        {
            if (p==null)return null;
            var choice=Parse<T>(p);
            if(choice==null || (choice.Configuring && !p.ContainsKey("submit")) ||
                choice.EditCount>1 || (choice.Submit && choice.Edits))return null;
            return choice;
        }

        public static T Parse<T>(IDictionary<string,string> p) where T : SurrenderBinding,new()
        {
            string Read(string k) => p.TryGetValue(k,out var value) ? value : "";
            var s = new T {Op=Read("op")?.Trim().ToLowerInvariant()};
            if (!int.TryParse(Read("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out s.Other) ||
                p.ContainsKey("force") || (!s.Configuring && s.Op!="allow_ally" && s.Op!="cancel" && s.Op!="accept" && s.Op!="refuse")) return null;
            if (!s.Configuring && p.Keys.Any(k=>k!="op" && k!="otherEmpireIndex" && k!="review"))return null;
            if (p.Keys.Any(k=>k!="op" && k!="otherEmpireIndex" && k!="review" && k!="submit" &&
                k!="vassalize" && k!="territoryIndices" && k!="excludeTerritoryIndices" &&
                k!="demandIndices" && k!="excludeDemandIndices"))return null;
            if (p.ContainsKey("submit") && !bool.TryParse(Read("submit"),out s.Submit))return null;
            if (p.ContainsKey("vassalize"))
            {
                if (!bool.TryParse(Read("vassalize"),out bool b))return null;
                s.Submission=b;
            }
            bool List(string key,Dictionary<int,bool> items,bool include)
            {
                if (!p.ContainsKey(key))return true;
                if (string.IsNullOrWhiteSpace(Read(key)))return false;
                foreach(var token in Read(key).Split(','))
                {
                    string raw=token.Trim();
                    bool incoming=ReferenceEquals(items,s.Demands) && raw.StartsWith("D",StringComparison.Ordinal);
                    if (incoming)raw=raw.Substring(1);
                    if (ReferenceEquals(items,s.Demands))
                    {
                        if (items.Count>0 && s.IncomingChoice!=incoming)return false;
                        s.IncomingChoice=incoming;
                    }
                    if (!int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int i) || items.ContainsKey(i) ||
                        incoming && raw!=i.ToString(CultureInfo.InvariantCulture))
                        return false;
                    items.Add(i,include);
                }
                return true;
            }
            return List("territoryIndices",s.Lands,true) && List("excludeTerritoryIndices",s.Lands,false) &&
                List("demandIndices",s.Demands,true) && List("excludeDemandIndices",s.Demands,false)?s:null;
        }

        public SurrenderPropositionDto Current(EmpireCompleteHumanView view)
        {
            int me=view.Meta.EmpireIndex;
            var matches=view.Diplomacy.SurrenderPropositions.Where(s=>s!=null &&
                ((s.WinnerEmpireIndex==me && s.LoserEmpireIndex==Other) ||
                 (s.WinnerEmpireIndex==Other && s.LoserEmpireIndex==me)) &&
                DiplomaticViewerRules.CanReadSurrender(me,s.WinnerEmpireIndex,s.LoserEmpireIndex,s.EmpireToFill,s.Status))
                .ToArray();
            if (matches.Length==1)return matches[0];
            var active=matches.Where(s=>Op=="accept" || Op=="refuse" ? !IsDraft(s) :
                Op=="cancel" ? IsDraft(s) && s.ReceivesEdits==true : OwnDraft(me,s)).Take(2).ToArray();
            return active.Length==1 ? active[0] : null;
        }

        public bool OwnDraft(int me,SurrenderPropositionDto s) =>
            Configuring && s!=null && IsDraft(s) && s.EmpireToFill==me &&
            s.WinnerEmpireIndex==(Force?me:Other) && s.LoserEmpireIndex==(Force?Other:me) && ForceSlot(s)==Force;

        public static bool ObservedClaim(EmpireCompleteHumanView view,SurrenderDemandTermDto term)
        {
            if (term==null || term.ClaimCreated<0 || string.IsNullOrWhiteSpace(term.GrievanceType) ||
                string.IsNullOrWhiteSpace(term.CurrentStatus))return false;
            if (term.CurrentValidity==false)return term.ConversionGainExact.HasValue || term.ConversionGain.HasValue ||
                !DemandIdentity.ActiveList(view?.Meta) && term.MoneyGainedForObsolescence.HasValue;
            if (term.DemandGainType=="Territory")return SocietyVisibility.Explored(view,term.TargetTerritoryIndex);
            if (term.DemandGainType=="Money")return term.MoneyPerGrievanceExact.HasValue || term.MoneyPerGrievance.HasValue;
            return !string.IsNullOrWhiteSpace(term.DemandGainType);
        }

        // IsObsolete in the draft is set at initialization. The game's selection
        // panel binds the current diplomatic demand. Demand indices can be reused.
        public static void Bind(TurnMetaAndVictoryState m,SurrenderPropositionDto p,SurrenderDemandTermDto term,IEnumerable<DemandDto> demands)
        {
            if (term==null)return;
            term.CurrentStatus=null;
            term.MoneyPerGrievance=null;
            term.MoneyPerGrievanceExact=null;
            term.CurrentValidity=null;
            term.TargetTerritoryIndex=-1;
            term.TargetGainParamName=null;
            term.MoneyAmount=null;
            term.ConversionGain=null;
            term.ConversionGainExact=null;
            term.ClaimCreated=-1;
            term.GrievanceType=null;
            if (m==null || p==null || demands==null || term.DemandIndex<0 || term.NumberOfGrievances<1 ||
                !DiplomaticViewerRules.CanReadSurrender(m.EmpireIndex,p.WinnerEmpireIndex,p.LoserEmpireIndex,p.EmpireToFill,p.Status) ||
                !DiplomaticViewerRules.CanReadDemand(m,p.WinnerEmpireIndex,p.WinnerEmpireIndex,p.LoserEmpireIndex))return;
            var matches=demands.Where(x=>x!=null && x.Index==term.DemandIndex &&
                x.InitiatorEmpireIndex==p.WinnerEmpireIndex && x.TargetEmpireIndex==p.LoserEmpireIndex).Take(2).ToList();
            if (matches.Count!=1)return;
            var d=matches[0];
            if (DemandIdentity.Current(m) && (!DemandIdentity.Valid(m,d) || d.IncomingReference!=term.IncomingReference))return;
            if (d.GrievanceCount!=term.NumberOfGrievances || string.IsNullOrEmpty(d.TargetGainType) ||
                d.TargetGainType!=term.DemandGainType || d.TurnCreated>m.Turn || d.TurnCreated<0 ||
                !IsDraft(p) && p.ProposedAtTurn>0 && d.TurnCreated>p.ProposedAtTurn)return;
            term.ClaimCreated=d.TurnCreated;
            term.GrievanceType=d.GrievanceType;
            term.CurrentStatus=d.Status;
            term.CurrentValidity=d.Status=="Valid" ? true : d.Status=="Invalid" ? false : (bool?)null;
            term.MoneyPerGrievance=d.MoneyValue;
            term.MoneyPerGrievanceExact=d.MoneyValueExact;
            term.ConversionGain=d.ConversionGain;
            term.ConversionGainExact=d.ConversionGainExact;
            term.TargetTerritoryIndex=d.TargetTerritoryIndex;
            term.TargetGainParamName=d.TargetGainParamName;
        }
    }
}
