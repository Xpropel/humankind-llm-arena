using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using Flags=Amplitude.Mercury.Interop.InternationalFailureFlags;

namespace HumankindLLMBridge
{
    /// <summary>Viewer-scoped Congress facts. Aggregate tallies mirror the public scoreboard; voter identities are FoW-gated and private bribe inputs are never exposed.</summary>
    internal static partial class CongressFacts
    {
        private static bool In<T>(T[] a,int n)=>n>=0 && a!=null && n<a.Length;
        private static T[] Row<T>(T[][] a,int n)=>In(a,n)?a[n]:null;
        private static bool Peer(TurnMetaAndVictoryState meta,AIEmpire me,int other)
        {
            if (other==me.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(meta,other) ||
                !In(me.EmbassiesByEmpireIndex,other))return false;
            var e=me.EmbassiesByEmpireIndex[other];
            return e!=null && e.IsKnown && e.OwnerEmpireIndex==me.EmpireIndex && e.OtherEmpireIndex==other;
        }

        internal static InternationalVoteStateDto Read(TurnMetaAndVictoryState meta,AIEmpire me) => Read(meta,me,null);

        internal static InternationalVoteStateDto Read(TurnMetaAndVictoryState meta,AIEmpire me,EmpireCompleteHumanView view)
        {
            var intl=AISnapshots.International;
            if (intl==null || me==null || me.EmpireIndex<0 || meta?.EmpireIndex!=me.EmpireIndex ||
                AISnapshots.Game?.Turn!=meta.Turn || (view!=null &&
                (!ReferenceEquals(view.Meta,meta) || AISnapshots.Game.SandboxFrame!=meta.SandboxFrame)))
                return new InternationalVoteStateDto();
            int seat=meta.EmpireIndex;
            var x=new InternationalVoteStateDto {
                ViewerEmpireIndex=seat,SnapshotKnown=true,
                IsCivicVoteUnlocked=intl.IsCivicVoteUnlocked,IsCrisisVoteUnlocked=intl.IsCrisisVoteUnlocked,
                IsIdeologicalConsensusUnlocked=intl.IsIdeologicalConsensusUnlocked};
            if (x.IsCivicVoteUnlocked)
            {
                x.NextSessionLeaderEmpireIndex=DiplomaticViewerRules.KnownMajorOrUnknown(meta,intl.NextCivicVoteSessionLeaderEmpireIndex);
                if (x.NextSessionLeaderEmpireIndex>=0)x.NextSessionTurnBegin=intl.NextCivicVoteSessionTurnBegin;
                int k=intl.ActiveCivicVoteIndex;
                x.CivicVoteDataComplete=!intl.AnyActiveCivicVote;
                if (intl.AnyActiveCivicVote && In(intl.CivicVoteInfos.Data,k) && k<intl.CivicVoteInfos.Length &&
                    UniqueActiveCivic(intl.CivicVoteInfos,k) && intl.CivicVoteInfos[k].TurnBegin<=meta.Turn)
                {
                    var cv=intl.CivicVoteInfos[k];
                    bool known=In(cv.MajorEmpireBallots,seat);
                    x.CivicVoteDataComplete=true;
                    x.AnyActiveCivicVote=true;
                    string name=cv.CivicName.ToString();
                    var civicDto=new InternationalCivicVoteDto {
                        CivicName=name,State=cv.CurrentState.ToString(),TurnBegin=cv.TurnBegin,TurnEnd=cv.TurnEnd,
                        SessionLeaderEmpireIndex=DiplomaticViewerRules.KnownMajorOrUnknown(meta,cv.SessionLeaderEmpireIndex),
                        MyBallotKnown=known,MyChoiceIndex=known && cv.MajorEmpireBallots[seat].HasVoted()?cv.MajorEmpireBallots[seat].ChoiceIndex:-1,
                        TotalSwayEquilibriumExact=cv.MajorEmpireBallots!=null ? NativeValue.Exact(cv.ComputeTotalSwayEquilibrium()) : null};
                    int choiceCount=0;
                    if (known)
                    {
                        if (me.Civics.Data!=null)
                            for (int i=0;i<Math.Min(me.Civics.Length,me.Civics.Data.Length);i++)
                            {
                                var def=me.Civics[i].Definition;
                                if (def?.Choices==null || def.Name!=cv.CivicName)continue;
                                choiceCount=def.Choices.Length;
                                for (int j=0;j<def.Choices.Length;j++)
                                {
                                    var row=Row(intl.VoteForCivicChoiceFailuresPerChoicePerEmpire,j);
                                    if (def.Choices[j]==null || !In(row,seat))continue;
                                    x.Options.Add(new CongressOptionDto {Action="VoteForCivicChoiceIndex",ViewerEmpireIndex=seat,
                                        Definition=name,Choice=j,ChoiceName=def.Choices[j].Name.ToString(),Flags=row[seat].ToString()});
                                }
                                break;
                            }
                        Bribes(meta,me,x,cv.MajorEmpireBallots[seat].BribeInfos,Row(intl.CivicBribeFailuresPerEmpirePerTarget,seat),name,null);
                    }
                    if (cv.MajorEmpireBallots!=null)
                        PopulateCivicTallies(meta,seat,cv.MajorEmpireBallots,choiceCount,civicDto);
                    x.ActiveCivicVote=civicDto;
                }
                else if (!intl.AnyActiveCivicVote && x.NextSessionLeaderEmpireIndex==seat && me.Civics.Data!=null)
                {
                    for (int i=0;i<Math.Min(me.Civics.Length,me.Civics.Data.Length);i++)
                    {
                        if (!In(intl.NextCivicVoteSessionCanProposeCivics,i) || !intl.NextCivicVoteSessionCanProposeCivics[i] ||
                            me.Civics[i].Definition==null)continue;
                        var name=me.Civics[i].Definition.Name;
                        x.NumberOfProposableCivics++;
                        x.Options.Add(new CongressOptionDto {ViewerEmpireIndex=seat,Action="start_civic_vote",
                            Definition=name.ToString(),Flags=Start.Quote(seat,name)});
                    }
                }
            }
            if (x.IsCrisisVoteUnlocked)
            {
                // DeclareInternationalCrisis belongs to the bilateral diplomacy screen.
                var slots=VisibleSlots(meta,intl.CrisisVoteInfos,out bool complete);
                x.CrisisDataComplete=complete;
                foreach (var pair in slots)
                {
                    int i=pair.Value;
                    string selector=pair.Key;
                    var c=intl.CrisisVoteInfos[i];
                    bool isActive=c.CurrentState==InternationalCrisisVoteInfo.State.Active;
                    bool waitingForResult=c.IsWaitingForResult();
                    bool hasBallots=c.MajorEmpireBallots!=null;
                    bool known=In(c.MajorEmpireBallots,seat);
                    int side=known && c.MajorEmpireBallots[seat].HasVoted()?c.MajorEmpireBallots[seat].SideWithEmpireIndex:-1;
                    if (side!=-1 && side!=c.DeclaratorEmpireIndex && side!=c.TargetedEmpireIndex){known=false;side=-1;}
                    int? winnerIdx=null;
                    int? loserIdx=null;
                    if (!isActive && hasBallots)
                    {
                        c.ComputeVoteResults(out int w,out int l);
                        if ((w==c.DeclaratorEmpireIndex && l==c.TargetedEmpireIndex) ||
                            (l==c.DeclaratorEmpireIndex && w==c.TargetedEmpireIndex))
                        {
                            winnerIdx=w;loserIdx=l;
                        }
                    }
                    var crisisDto=new InternationalCrisisVoteDto {
                        State=c.CurrentState.ToString(),DeclaratorEmpireIndex=c.DeclaratorEmpireIndex,
                        TargetedEmpireIndex=c.TargetedEmpireIndex,TurnBegin=c.TurnBegin,TurnEnd=c.TurnEnd,
                        MyBallotKnown=known,MySidedEmpireIndex=side,
                        MySwayContributionExact=known && side>=0
                            ? NativeValue.Exact(c.MajorEmpireBallots[seat].SwayContribution) : null,
                        TotalSwayEquilibriumExact=hasBallots ? NativeValue.Exact(c.ComputeTotalSwayEquilibrium()) : null,
                        IsWaitingForResult=waitingForResult,
                        IsWaitingForResultFromViewer=hasBallots ? (bool?)c.IsWaitingForResultFromEmpire(seat) : null,
                        LoserActionChosen=c.LoserActionChosen.ToString(),
                        WinnerEmpireIndex=winnerIdx,
                        LoserEmpireIndex=loserIdx,
                        DeclaratorMoralExact=ReadCrisisMoral(c.DeclaratorMoralInfo,c.DeclaratorEmpireIndex,c.TargetedEmpireIndex,isActive || waitingForResult),
                        TargetedMoralExact=ReadCrisisMoral(c.TargetedMoralInfo,c.TargetedEmpireIndex,c.DeclaratorEmpireIndex,isActive || waitingForResult)};
                    if (hasBallots)
                        PopulateCrisisTallies(meta,seat,c,crisisDto);
                    AppendCrisisDemandSummaries(view,me,c.DeclaratorEmpireIndex,c.TargetedEmpireIndex,
                        c.TurnBegin,c.DeclaratorDemandsInfo,c.DeclaratorOnGoingDemands,crisisDto.DemandSummaries);
                    AppendCrisisDemandSummaries(view,me,c.TargetedEmpireIndex,c.DeclaratorEmpireIndex,
                        c.TurnBegin,c.TargetedDemandsInfo,c.TargetedOnGoingDemands,crisisDto.DemandSummaries);
                    x.ActiveCrisisVotes.Add(crisisDto);
                    if (!isActive || !known)continue;
                    void Side(string action,Flags[] flags)
                    {
                        if (In(flags,seat))x.Options.Add(new CongressOptionDto {Action=action,ViewerEmpireIndex=seat,
                            CrisisSelection=selector,Flags=flags[seat].ToString()});
                    }
                    Side("SideWithCrisisDeclarator",Row(intl.SideWithDeclaratorFailuresPerCrisisPerEmpire,i));
                    Side("SideWithCrisisTargeted",Row(intl.SideWithTargetedFailuresPerCrisisPerEmpire,i));
                    Bribes(meta,me,x,c.MajorEmpireBallots[seat].BribeInfos,Row(Row(intl.CrisisBribeFailuresPerCrisisPerEmpirePerTarget,i),seat),"",selector);
                }
                x.ActiveCrisisVotesCount=x.ActiveCrisisVotes.Count;
            }
            if (!x.IsIdeologicalConsensusUnlocked)return x;
            x.ConsensusDataComplete=intl.IdeologicalConsensusInfos.Length<=(intl.IdeologicalConsensusInfos.Data?.Length??0);
            for (int i=0;i<Math.Min(intl.IdeologicalConsensusInfos.Length,intl.IdeologicalConsensusInfos.Data?.Length??0);i++)
            {
                var c=intl.IdeologicalConsensusInfos[i];
                if (!c.IsUnlocked)continue;
                string def=c.DefinitionName.ToString();
                x.IdeologicalConsensuses.Add(new IdeologicalConsensusDto {
                    ConsensusIndex=i,DefinitionName=def,ContributionCount=NativeValue.Number(c.ContributionCount),
                    ContributionRequired=NativeValue.Number(c.ContributionRequiredCount),ActiveOrientationName=c.ActiveOrientationName.ToString(),
                    MyContributionCount=In(c.MajorEmpireContributionCounts,seat)?(int?)c.MajorEmpireContributionCounts[seat]:null,
                    ContributionCountExact=NativeValue.Exact(c.ContributionCount),
                    ContributionRequiredExact=NativeValue.Exact(c.ContributionRequiredCount),
                    GlobalConsensusExact=NativeValue.Exact(c.GlobalConsensus),
                    GlobalConsensus=NativeValue.Number(c.GlobalConsensus),
                    ActiveGlobalConsensusExact=NativeValue.Exact(c.ActiveGlobalConsensus),
                    ActiveSectionIndex=c.ActiveSectionIndex>=0 ? (int?)c.ActiveSectionIndex : null,
                    UnlockTurn=NativeValue.FiniteTurns(c.UnlockTurn)});
                var row=Row(intl.IdeologicalConsensusDataPerAxisPerEmpire,i);
                if (!In(row,seat))continue;
                var fee=row[seat];
                x.Options.Add(new CongressOptionDto {Action="ContributeToIdeologicalConsensus",ViewerEmpireIndex=seat,Choice=i,
                    Definition=def,Flags=fee.ContributionFailures.ToString(),
                    Influence=(fee.ContributionFailures & ~Flags.NotEnoughInfluence)==0?NativeValue.Price(fee.ContributionInfluenceCost):null,
                    InfluenceExact=(fee.ContributionFailures & ~Flags.NotEnoughInfluence)==0?NativeValue.ExactPrice(fee.ContributionInfluenceCost):null});
            }
            return x;
        }

        private static void PopulateCivicTallies(
            TurnMetaAndVictoryState meta,
            int seat,
            InternationalCivicVoteInfo.BallotInfo[] ballots,
            int choiceCount,
            InternationalCivicVoteDto dto)
        {
            var byChoice=new SortedDictionary<int,CongressBallotTallyDto>();
            var invalidSway=new HashSet<int>();
            for (int c=0;c<choiceCount;c++)
                byChoice[c]=new CongressBallotTallyDto {ChoiceIndex=c,TotalSwayExact=0m};
            for (int e=0;e<ballots.Length;e++)
            {
                var b=ballots[e];
                if (!b.HasVoted())continue;
                int ch=b.ChoiceIndex;
                if (!byChoice.TryGetValue(ch,out var tally))
                {
                    tally=new CongressBallotTallyDto {ChoiceIndex=ch,TotalSwayExact=0m};
                    byChoice[ch]=tally;
                }
                tally.VoterCount++;
                decimal? sway=NativeValue.Exact(b.SwayContribution);
                if (!sway.HasValue)
                {
                    invalidSway.Add(ch);
                    tally.TotalSwayExact=null;
                }
                else if (!invalidSway.Contains(ch) && tally.TotalSwayExact.HasValue)
                {
                    tally.TotalSwayExact=tally.TotalSwayExact.Value+sway.Value;
                }
                if (e==seat || DiplomaticViewerRules.KnowsMajor(meta,e))
                {
                    tally.KnownVoterEmpireIndices.Add(e);
                    dto.KnownBallots.Add(new CongressKnownBallotDto {
                        EmpireIndex=e,ChoiceIndex=ch,SwayContributionExact=sway});
                }
            }
            foreach (var kv in byChoice)
                dto.ChoiceTallies.Add(kv.Value);
        }

        private static void PopulateCrisisTallies(
            TurnMetaAndVictoryState meta,
            int seat,
            InternationalCrisisVoteInfo c,
            InternationalCrisisVoteDto dto)
        {
            var declTally=new CongressBallotTallyDto {ChoiceIndex=c.DeclaratorEmpireIndex,TotalSwayExact=0m};
            var targTally=new CongressBallotTallyDto {ChoiceIndex=c.TargetedEmpireIndex,TotalSwayExact=0m};
            bool declInvalid=false,targInvalid=false;
            var ballots=c.MajorEmpireBallots;
            for (int e=0;e<ballots.Length;e++)
            {
                var b=ballots[e];
                if (!b.HasVoted())continue;
                bool isDecl=b.SideWithEmpireIndex==c.DeclaratorEmpireIndex;
                bool isTarg=b.SideWithEmpireIndex==c.TargetedEmpireIndex;
                if (!isDecl && !isTarg)continue;
                var tally=isDecl ? declTally : targTally;
                tally.VoterCount++;
                decimal? sway=NativeValue.Exact(b.SwayContribution);
                if (!sway.HasValue)
                {
                    if (isDecl) declInvalid=true; else targInvalid=true;
                    tally.TotalSwayExact=null;
                }
                else if (!(isDecl ? declInvalid : targInvalid) && tally.TotalSwayExact.HasValue)
                {
                    tally.TotalSwayExact=tally.TotalSwayExact.Value+sway.Value;
                }
                if (e==seat || DiplomaticViewerRules.KnowsMajor(meta,e))
                {
                    tally.KnownVoterEmpireIndices.Add(e);
                    dto.KnownBallots.Add(new CongressKnownBallotDto {
                        EmpireIndex=e,ChoiceIndex=b.SideWithEmpireIndex,SwayContributionExact=sway});
                }
            }
            dto.SideTallies.Add(declTally);
            dto.SideTallies.Add(targTally);
        }

        private static decimal? ReadCrisisMoral(DiplomaticMoralInfo info,int owner,int other,bool allowLiveFallback)
        {
            if (info.MaxMoral.Raw>0)
                return NativeValue.Exact(info.Moral);
            if (allowLiveFallback && DiplomacyL1Access.TryGetRelationContext(owner,other,out _,out object ambassy) && ambassy!=null)
            {
                var exact=MoralAccess.ReadExact(ambassy);
                if (exact.HasValue)return exact;
            }
            // A rounded AI float cannot recover a native fixed-point reading.
            return null;
        }

        private static void AppendCrisisDemandSummaries(
            EmpireCompleteHumanView view,
            AIEmpire me,
            int ownerEmpire,
            int targetEmpire,
            int voteTurn,
            DiplomaticDemandsCollectionInfo demandsInfo,
            OnGoingDemandCollection onGoing,
            List<string> summaries)
        {
            // UI.InternationalScreen_CrisisVoteSide follows only the indices recorded
            // by the crisis. An order freshness check does not need demand summaries.
            if (view==null || voteTurn<0 || voteTurn>view.Meta.Turn) return;
            bool useInfo=demandsInfo.DemandInfo.Data!=null && demandsInfo.DemandInfo.Length>0 &&
                demandsInfo.OnGoingDemands.DemandIndexesCount>0 && demandsInfo.OnGoingDemands.DemandIndexes!=null;
            var indexes=useInfo ? demandsInfo.OnGoingDemands : onGoing;
            if (indexes.DemandIndexesCount<=0 || indexes.DemandIndexes==null)return;
            AIEmpire ownerAi=null;
            if (!useInfo)
            {
                var majors=AISnapshots.Game?.MajorEmpires;
                if (In(majors,ownerEmpire))ownerAi=majors[ownerEmpire];
                if (ownerAi==null || ownerAi.EmpireIndex!=ownerEmpire || ownerAi.DiplomaticDemands.Data==null || ownerAi.DiplomaticDemands.Length<=0)return;
            }
            if (indexes.DemandIndexesCount>indexes.DemandIndexes.Length) return;
            int count=indexes.DemandIndexesCount;
            var seen=new HashSet<int>();
            for (int idx=0;idx<count;idx++)
            {
                int dIdx=indexes.DemandIndexes[idx];
                if (dIdx<0 || !seen.Add(dIdx))continue;
                DiplomaticDemandInfo d;
                if (useInfo)
                {
                    if (dIdx>=demandsInfo.DemandInfo.Length || dIdx>=demandsInfo.DemandInfo.Data.Length)continue;
                    d=demandsInfo.DemandInfo[dIdx];
                }
                else
                {
                    if (dIdx>=ownerAi.DiplomaticDemands.Length || dIdx>=ownerAi.DiplomaticDemands.Data.Length)continue;
                    d=ownerAi.DiplomaticDemands[dIdx];
                }
                if (!d.IsAllocated || d.PoolAllocationIndex!=dIdx || d.MyEmpireIndex!=ownerEmpire ||
                    d.OtherEmpireIndex!=targetEmpire || d.CreationTurn<0 || d.CreationTurn>voteTurn)continue;
                summaries.Add(FormatDemandSummary(view,me,d));
            }
        }

        private static string FormatDemandSummary(EmpireCompleteHumanView view,AIEmpire me,DiplomaticDemandInfo d)
        {
            string grievance=d.GrievanceType.ToString();
            string gainType=d.DemandGainType.ToString();
            string detail;
            if (d.DemandGainType==DemandGainType.Territory)
            {
                int? terrIdx=ResolveTerritoryIndexByGuid(d.DemandGain.GainGuid);
                detail=terrIdx.HasValue && IsTerritoryExplored(view,me,terrIdx.Value) ? $"Territory Terr#{terrIdx.Value}" : "Territory (unexplored)";
            }
            else if (d.DemandGainType==DemandGainType.Money)
            {
                detail=d.DemandGain.GainParam>=0
                    ? (d.GrievanceCount>1 ? $"Money {d.DemandGain.GainParam}x{d.GrievanceCount}" : $"Money {d.DemandGain.GainParam}")
                    : "Money";
            }
            else
            {
                string paramName=StaticString.IsNullOrEmpty(d.DemandGain.GainParamName)
                    ? string.Empty : d.DemandGain.GainParamName.ToString();
                if (d.DemandGainType==DemandGainType.DiplomaticAction && string.IsNullOrEmpty(paramName) &&
                    d.DemandGain.GainParam>=0 && d.DemandGain.GainParam<(int)DiplomaticAction.Count)
                {
                    var act=(DiplomaticAction)d.DemandGain.GainParam;
                    if (Enum.IsDefined(typeof(DiplomaticAction),act))paramName=act.ToString();
                }
                detail=string.IsNullOrEmpty(paramName) ? gainType : $"{gainType} {paramName}";
            }
            return $"E{d.MyEmpireIndex}->E{d.OtherEmpireIndex}: {grievance} ({detail})";
        }

        private static int? ResolveTerritoryIndexByGuid(ulong gainGuid)
        {
            if (gainGuid==0UL)return null;
            var world=AISnapshots.World;
            if (world?.TerritoryInfo!=null)
            {
                for (int i=0;i<world.TerritoryInfo.Length;i++)
                {
                    if (world.TerritoryInfo[i].GUID==gainGuid)
                        return world.TerritoryInfo[i].TerritoryIndex;
                }
            }
            return null;
        }

        private static bool IsTerritoryExplored(EmpireCompleteHumanView view,AIEmpire me,int territoryIndex)
        {
            if (territoryIndex<0)return false;
            if (view==null || !SocietyVisibility.Explored(view,territoryIndex))return false;
            var game=AISnapshots.Game;
            var world=AISnapshots.World;
            if (game==null || me==null || world?.Territories==null || territoryIndex>=world.Territories.Length)
                return false;
            var terr=world.Territories[territoryIndex];
            if (terr==null)return false;
            float ratio=game.ComputeTerritoryExploredPercentage(terr,me.EmpireBits);
            return ratio>0f && ratio<=1f;
        }

        private static void Bribes(TurnMetaAndVictoryState meta,AIEmpire me,InternationalVoteStateDto x,
            InternationalBribeInfo[] info,Flags[] flags,string civic,string selector)
        {
            if (info==null || flags==null)return;
            for (int i=0;i<info.Length && i<flags.Length;i++)
            {
                if (!Peer(meta,me,i))continue;
                var q=info[i];
                if (q.InitiatorMajorEmpireIndex!=me.EmpireIndex || q.TargetedMajorEmpireIndex!=i)continue;
                var stock=me.EmbassiesByEmpireIndex[i].LeverageActionPointStock;
                int? purchased=q.PurchasedBribeActionCount>=0 && q.PurchasedBribeActionCount<int.MaxValue
                    ? (int?)q.PurchasedBribeActionCount:null;
                int? limit=null;
                // Only expose the purchase range the native button can quote. Its private
                // maximum is derived from the other empire's initial sway. Never export that input.
                if (purchased.HasValue && q.MaximumBribeActionCount>=purchased.Value &&
                    q.MaximumBribeActionCount<int.MaxValue && flags[i]==Flags.None &&
                    NativeValue.Cost(stock) && NativeValue.Cost(q.LeverageCostToBribe))
                {
                    int lo=0,hi=q.MaximumBribeActionCount-purchased.Value;
                    while (lo<hi)
                    {
                        int mid=lo+(hi-lo)/2+1;
                        if ((long)mid*q.LeverageCostToBribe.Raw<int.MaxValue && q.CanPurchaseBribe(stock,mid))lo=mid;
                        else hi=mid-1;
                    }
                    limit=lo;
                }
                x.Options.Add(new CongressOptionDto {Action=selector==null?"BribeForCivicVote":"BribeForCrisisVote",
                    ViewerEmpireIndex=me.EmpireIndex,EmpireIndex=i,CrisisSelection=selector,Definition=civic,Flags=flags[i].ToString(),
                    LeveragePerAction=NativeValue.Price(q.LeverageCostToBribe),Purchased=purchased,
                    LeveragePerActionExact=NativeValue.ExactPrice(q.LeverageCostToBribe),
                    PurchasedSwayExact=NativeValue.Exact(q.PurchasedBonusSway),PurchasedSway=NativeValue.Number(q.PurchasedBonusSway),CanBuy=limit});
            }
        }

        private static class MoralAccess
        {
            private static readonly FieldInfo FiEmpireMoral=AccessTools.Field(
                AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAmbassy"),"EmpireMoral");
            private static readonly FieldInfo FiMoral=AccessTools.Field(
                AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticMoral"),"Moral");

            internal static decimal? ReadExact(object ambassy)
            {
                try
                {
                    if (ambassy==null || FiEmpireMoral==null || FiMoral==null)return null;
                    object dm=FiEmpireMoral.GetValue(ambassy);
                    if (dm!=null && FiMoral.GetValue(dm) is FixedPoint fp)
                        return NativeValue.Exact(fp);
                }
                catch { CaptureDiagnostics.Unavailable(); }
                return null;
            }
        }

        private static class Start
        {
            private static readonly FieldInfo Ancillary=AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),"InternationalAncillary");
            private static readonly MethodInfo Civic=AccessTools.Method("Amplitude.Mercury.Simulation.InternationalAncillary:GetStartCivicVoteFailureFlags");
            internal static string Quote(int seat,object target)
            {
                try
                {
                    if (Civic==null)return null;
                    if (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                    {
                        var a=Ancillary?.GetValue(null);
                        return a!=null && Civic.Invoke(a,new object[]{seat,target}) is Flags f ? f.ToString() : null;
                    }, out string quoted))
                        return quoted;
                }
                catch { CaptureDiagnostics.Unavailable(); }
                return null;
            }
        }
    }
}
