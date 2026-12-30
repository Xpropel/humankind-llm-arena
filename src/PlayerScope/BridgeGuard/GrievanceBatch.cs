#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A native batch has no selector array. Every applicable entry of this one
    // relation must be identified and reviewed, in the order used by the game.
    public sealed class GrievanceBatch
    {
        public const string Demand="CreateDemand";
        public const string Renounce="RenounceGrievance";
        public int Other {get;private set;}
        public string Action {get;private set;}
        public string Indices {get;private set;}
        public string Review {get;private set;}
        public IReadOnlyList<GrievanceDto> Rows {get;private set;}

        private GrievanceBatch() { }

        public static GrievanceBatch Read(EmpireCompleteHumanView view,int other,string action)
        {
            var meta=view?.Meta;
            var dip=view?.Diplomacy;
            if (meta==null || !meta.IsAlive || meta.IsReady!=false || meta.Turn<0 ||
                string.IsNullOrEmpty(meta.LoadId) || string.IsNullOrEmpty(meta.GameId) ||
                view.UnavailableSections?.Count!=0 || dip?.GrievanceViewerEmpireIndex!=meta.EmpireIndex ||
                dip.Grievances==null || (action!=Demand && action!=Renounce) ||
                !DiplomaticViewerRules.CanReadGrievancePartner(view,other))return null;
            var links=dip.MajorRelations.FindAll(r=>r!=null && r.OtherEmpireIndex==other);
            if(links.Count!=1 || links[0].IsAtWar!=false || links[0].DiplomaticState=="War" ||
                links[0].GrievanceOpportunities==null)return null;
            var eligible=new List<GrievanceDto>();
            var seen=new HashSet<int>();
            int? count=null;
            foreach(var option in links[0].GrievanceOpportunities)
            {
                if(option==null)return null;
                if(option.Action!=action)continue;
                if(option.GrievanceIndex<0 || !seen.Add(option.GrievanceIndex))return null;
                if(!option.IsAvailable)
                {
                    if(option.BatchAvailable==true || option.FailureFlags=="None" ||
                        string.IsNullOrEmpty(option.FailureFlags))return null;
                    continue;
                }
                if(option.BatchAvailable!=true || option.FailureFlags!="None" ||
                    !(option.NumberOfUsableGrievances is int usableGrievances) || usableGrievances<=0 ||
                    count.HasValue && count!=option.NumberOfUsableGrievances ||
                    !DiplomaticViewerRules.MatchesGrievance(view,other,option))return null;
                count=option.NumberOfUsableGrievances;
                var rows=dip.Grievances.FindAll(g=>g!=null && g.Index==option.GrievanceIndex);
                if(rows.Count!=1)return null;
                var g=rows[0];
                if(g.AggrievedEmpireIndex!=meta.EmpireIndex || g.OffenderEmpireIndex!=other ||
                    g.TurnCreated<0 || g.TurnCreated!=option.TurnObserved || g.TurnCreated>meta.Turn ||
                    g.Status!="Active" || g.Renounced!=false || g.OverridedByDemand!=false || g.LinkedDemandIndex>=0 ||
                    string.IsNullOrEmpty(g.GrievanceType) || g.GrievanceType!=option.GrievanceType ||
                    g.MaxDuration!=option.MaxDuration)return null;
                eligible.Add(g);
            }
            if(eligible.Count==0 || eligible.Count!=count)return null;
            return new GrievanceBatch{Other=other,Action=action,Rows=eligible,
                Indices=string.Join(",",eligible.Select(g=>g.Index.ToString(CultureInfo.InvariantCulture))),
                Review=Fingerprint(view,links[0],action,eligible)};
        }

        public static GrievanceBatch Checked(EmpireCompleteHumanView view,Dictionary<string,string> fields)
        {
            if(fields==null || fields.Count!=4 ||
                !fields.TryGetValue("otherEmpireIndex",out string peer) ||
                !int.TryParse(peer,NumberStyles.None,CultureInfo.InvariantCulture,out int other) ||
                !fields.TryGetValue("action",out string action) ||
                !fields.TryGetValue("grievanceIndices",out string indices) ||
                !fields.TryGetValue("review",out string review))return null;
            var selection=Read(view,other,action);
            return selection!=null && selection.Indices==indices && selection.Review==review?selection:null;
        }

        // Use only the requesting seat's public terms in this wire comparison.
        private static string Fingerprint(EmpireCompleteHumanView view,MajorDiplomaticRelationDto peer,
            string action,List<GrievanceDto> rows)
        {
            using(var output=new MemoryStream())
            using(var writer=new BinaryWriter(output,Encoding.UTF8,true))
            using(var hash=SHA256.Create())
            {
                writer.Write(view.Meta.GameId);writer.Write(view.Meta.LoadId);writer.Write(view.Meta.Turn);
                writer.Write(view.Meta.EmpireIndex);writer.Write(peer.OtherEmpireIndex);
                writer.Write(peer.DiplomaticState??"");writer.Write(action);writer.Write(rows.Count);
                foreach(var g in rows)
                {
                    writer.Write(g.Index);writer.Write(g.TurnCreated);writer.Write(g.GrievanceType);
                    writer.Write(g.MaxDuration?.ToString(CultureInfo.InvariantCulture)??"");
                    writer.Write(g.TargetEntityGuid?.ToString(CultureInfo.InvariantCulture)??"");
                    writer.Write(g.TargetTerritoryIndex);writer.Write(g.TargetGainType??"");
                    writer.Write(g.TargetGainParamName??"");
                    writer.Write(g.MoneyValueExact?.ToString("G29",CultureInfo.InvariantCulture)??"");
                    writer.Write(g.MoneyValue?.ToString("R",CultureInfo.InvariantCulture)??"");
                    var offer=peer.GrievanceOpportunities.Find(x=>x.Action==action && x.GrievanceIndex==g.Index);
                    writer.Write(offer.MoralGainExact?.ToString("G29",CultureInfo.InvariantCulture)??"");
                    writer.Write(offer.OtherMoralGainExact?.ToString("G29",CultureInfo.InvariantCulture)??"");
                    writer.Write(offer.LeveragePointGainExact?.ToString("G29",CultureInfo.InvariantCulture)??"");
                }
                writer.Flush();
                return BitConverter.ToString(hash.ComputeHash(output.ToArray())).Replace("-","");
            }
        }
    }
}
