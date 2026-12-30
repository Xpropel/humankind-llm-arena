using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace HumankindLLMBridge
{
    // Only named members of audited native notifications are projected. Unknown kinds retain their
    // envelope. There is no generic expansion of structs, object properties or arbitrary collections.
    internal sealed partial class NotificationPayload
    {
        private readonly EmpireCompleteHumanView view;
        private readonly Dictionary<int,CompetitiveDeedDto> deedNotices;
        private readonly Dictionary<TurnNotificationDto,PendingBattleSlotNotice> pendingBattleNotices;
        private readonly int me;
        private readonly string load;
        private readonly HashSet<int> tiles = new HashSet<int>();
        private readonly HashSet<int> exploredTiles = new HashSet<int>();
        private readonly HashSet<int> regions = new HashSet<int>();
        private readonly HashSet<ulong> assets;
        private readonly HashSet<ulong> ownCollections = new HashSet<ulong>();
        private TurnNotificationDto row;

        internal NotificationPayload(
            EmpireCompleteHumanView source,
            string scope,
            Dictionary<int,CompetitiveDeedDto> deedNotices,
            Dictionary<TurnNotificationDto,PendingBattleSlotNotice> pendingBattleNotices = null)
        {
            this.deedNotices=deedNotices;
            this.pendingBattleNotices=pendingBattleNotices;
            view=source;
            load=scope;
            me=view.Meta.EmpireIndex;
            assets=NotificationGuard.Assets(view,me);
            if (view.Map?.ExploredHexTiles!=null)
                foreach (var h in view.Map.ExploredHexTiles)
                {
                    if (h==null || h.TileIndex<0) continue;
                    exploredTiles.Add(h.TileIndex);
                    if (h.VisibilityState=="LiveVisible") tiles.Add(h.TileIndex);
                }
            if (view.Map?.ExploredTerritories!=null)
                foreach(var t in view.Map.ExploredTerritories)if(t!=null && t.TerritoryIndex>=0)regions.Add(t.TerritoryIndex);
            if (view.Settlements!=null)
                foreach(var city in view.Settlements)if (city!=null)
                {
                    if (city.TileIndex>=0){tiles.Add(city.TileIndex);exploredTiles.Add(city.TileIndex);}
                    if (city.Districts!=null)
                        foreach (var dist in city.Districts)
                            if (dist!=null && dist.TileIndex>=0){tiles.Add(dist.TileIndex);exploredTiles.Add(dist.TileIndex);}
                }
            if (view.Military?.OwnArmies!=null)
                foreach (var army in view.Military.OwnArmies)
                    if (army!=null && army.OwnerEmpireIndex==me)
                    {
                        if (army.ArmyGuid!=0UL) ownCollections.Add(army.ArmyGuid);
                        if (army.TileIndex>=0){tiles.Add(army.TileIndex);exploredTiles.Add(army.TileIndex);}
                    }
            if (view.Military?.OwnSquadrons!=null)
                foreach (var sq in view.Military.OwnSquadrons)
                    if (sq!=null && sq.OwnerEmpireIndex==me && sq.SquadronGuid!=0UL)
                        ownCollections.Add(sq.SquadronGuid);
        }

        private bool Known(int i)=>i>=0 && (i==me || DiplomaticViewerRules.KnowsMajor(view.Meta,i) ||
            view.Diplomacy?.KnownMinorFactions?.Exists(x=>x!=null && x.MinorEmpireIndex==i)==true);
        private bool HasFullContact(int i)
        {
            if (i < 0 || i == me || !DiplomaticViewerRules.KnowsMajor(view.Meta, i)) return false;
            var rels = view.Diplomacy?.MajorRelations;
            if (rels == null) return false;
            MajorDiplomaticRelationDto match = null;
            for (int r = 0; r < rels.Count; r++)
            {
                var rowRel = rels[r];
                if (rowRel == null || rowRel.OtherEmpireIndex != i) continue;
                if (match != null) return false;
                match = rowRel;
            }
            if (match == null || match.OtherIsAlive != true || match.IsFullyKnown != true ||
                DiplomaticViewerRules.PartialContact(match))
                return false;
            string effectiveState = match.Conflict?.EffectiveState ?? match.DiplomaticState;
            return ReputationVisibility.FullContact(effectiveState);
        }
        private static bool TryResolveArtificialWonderName(int wonderIndex, out string definitionName)
        {
            definitionName = null;
            if (wonderIndex < 0) return false;
            List<SandboxWondersL1Access.WonderL1View> wonders;
            if (!SandboxWondersL1Access.TryGetWonders(out wonders) || wonders == null) return false;
            for (int i = 0; i < wonders.Count; i++)
            {
                var w = wonders[i];
                if (w.Index == wonderIndex && w.HasDefinition && !string.IsNullOrEmpty(w.DefinitionName))
                {
                    definitionName = w.DefinitionName;
                    return true;
                }
            }
            return false;
        }

        private void Partial()=>row.PayloadComplete=false;
        private void Put(string name,object value)
        {
            // Nested values are built below using only public tokens and scalar properties.
            if (value is FixedPoint amount)value=NativeValue.Exact(amount);
            if (value is StaticString text)value=StaticString.IsNullOrEmpty(text)?"":text.ToString();
            if (value is Enum flag)
            {
                string shown=NativeFlags.Describe(flag);
                if (shown==null){Partial();return;}
                if (flag.GetType().IsDefined(typeof(FlagsAttribute),false))
                {
                    var word=NativeFlags.Read(flag);
                    if (word==null){Partial();return;}
                    row.Payload[name+"Mask"]=new Data{{"EnumType",word.EnumType},{"MaskHex",word.MaskHex},{"Names",word.Names}};
                }
                value=shown;
            }
            if (value==null){Partial();return;}
            if (value is int || value is short || value is long || value is ulong || value is bool ||
                value is string || value is decimal)
            {
                row.Payload[name]=value;
                // Keep the narrow scalar projection for existing receipt matchers and old text consumers.
                row.Fields[name]=Convert.ToString(value,CultureInfo.InvariantCulture);
            }
            else Partial();
        }
        private string Position(WorldPosition p)=>p.IsWorldPositionValid() ?
            FormattableString.Invariant($"({p.Column},{p.Row}#{p.ToTileIndex()})") : null;
        private bool Place(string name,WorldPosition p)
        {
            if (!p.IsWorldPositionValid() || !tiles.Contains(p.ToTileIndex())){Partial();return false;}
            int tile=p.ToTileIndex();
            row.Payload[name]=new Data{{"Column",p.Column},{"Row",p.Row},{"TileIndex",tile}};
            row.Fields[name]=Position(p);
            return true;
        }
        private bool Contact(string name,int index)
        {
            if (Known(index)){Put(name,index);return true;}
            Partial();
            return false;
        }
        private int? ResolveGainTerritoryIndex(ulong gainGuid)
        {
            if (gainGuid==0UL || regions.Count==0)return null;
            bool anyL1Ready=false;
            foreach (int territoryIndex in regions)
            {
                if (!WorldL1Pools.TryGetTerritoryInfo(territoryIndex,out var l1Terr,out bool l1Ready))
                {
                    if (!l1Ready)break;
                    anyL1Ready=true;
                    continue;
                }
                anyL1Ready=true;
                if (l1Terr.GUID==gainGuid)return SocietyVisibility.Explored(view,territoryIndex) ? (int?)territoryIndex : null;
            }
            if (anyL1Ready)return null;
            return CompleteHumanStateExtractor.ResolveDemandGainTerritoryIndex(view,
                Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData,gainGuid);
        }

        private Data Gain(DemandGain g,DemandGainType type)
        {
            if (type==DemandGainType.Territory)
            {
                if (ResolveGainTerritoryIndex(g.GainGuid) is int id && id>=0)return new Data{{"TerritoryIndex",id}};
                Partial();
                return new Data();
            }
            return new Data{{"GainParam",g.GainParam},{"GainParamName",g.GainParamName.ToString()}};
        }

        private void RecordEventTurn(int turn,string source)
        {
            if (turn>=0 && turn<=view.Meta.Turn)
            {
                row.Turn=turn;
                row.TurnSource=source;
            }
        }

        internal void Write(TurnNotificationDto dto,object data)
        {
            row=dto;
            dto.PayloadComplete=true;
            switch (data)
            {
                case BattleAftermathNotificationData battle:Aftermath(battle.BattleAftermathInfo);return;
                case NarrativeEventNotificationData n:
                    if(n.EmpireIndex!=me){Partial();return;}
                    Put("EmpireIndex",n.EmpireIndex);Put("NarrativeEventDefinitionName",n.NarrativeEventDefinitionName);
                    Put("Choice",n.Choice);Put("Duration",n.Duration);
                    if ((ulong)n.SimulationEntityGUID!=0)Put("SimulationEntityGUID",(ulong)n.SimulationEntityGUID);
                    Put("TurnWhenLastTriggered",n.TurnWhenLastTriggered);
                    RecordEventTurn(n.TurnWhenLastTriggered,"TurnWhenLastTriggered");
                    return;
                case CityOwnerChangedNotificationData city:
                    Contact("NewEmpireIndex",city.NewEmpireIndex);
                    if(NotificationTimelineCache.WasOwnCity(load,me,(ulong)city.CityGUID,city.TileIndex))
                    {
                        Put("CityGUID",(ulong)city.CityGUID);
                        Put("TileIndex",city.TileIndex);
                    }
                    else Partial();
                    return;
                case EndGameApproachingNotificationData ending:
                    Put("EndGameCause",ending.EndGameCause);Put("NotificationType",ending.NotificationType);
                    Put("TurnUntilEnd",ending.TurnUntilEnd);
                    if(ending.EmpireIndexes!=null)
                    {
                        var known=new List<int>();
                        foreach(int i in ending.EmpireIndexes)if(Known(i))known.Add(i);else Partial();
                        row.Payload["EmpireIndexes"]=known;
                    }
                    return;
                case ForcedToSurrenderNotificationData terms: Surrender(terms);return;
                case TechnologyCompletedNotificationData tech:
                    Put("TechnologyDefinitionName",tech.TechnologyDefinitionName);
                    if (tech.UnlockInfo!=null)
                    {
                        var list=new List<Data>();
                        foreach (var q in tech.UnlockInfo)list.Add(new Data{{"UnlockType",q.UnlockType.ToString()},
                            {"UnlockCategory",q.UnlockCategory.ToString()},{"UnlockElementName",q.UnlockElementName.ToString()},
                            {"Amount",NativeValue.Exact(q.Amount)}});
                        row.Payload["UnlockInfo"]=list;
                    }
                    return;
                case StatusCategoryCanceledNotificationData cancel:
                    // IL-verified fields: CancelledStatusCategoryDefinitionName, AllEntitiesLocalizedType,
                    // NewlyAppliedInitiatorGUID, Entities (EntityGuid, TileIndex, EntityName). No Reason/RemainingTurns/SettlementGUID.
                    Put("CancelledStatusCategoryDefinitionName",cancel.CancelledStatusCategoryDefinitionName);
                    if (!string.IsNullOrEmpty(cancel.AllEntitiesLocalizedType))
                        Put("AllEntitiesLocalizedType",cancel.AllEntitiesLocalizedType);
                    if (cancel.NewlyAppliedInitiatorGUID!=0)
                    {
                        if (assets.Contains(cancel.NewlyAppliedInitiatorGUID))
                            Put("NewlyAppliedInitiatorGUID",cancel.NewlyAppliedInitiatorGUID);
                        else Partial();
                    }
                    if(cancel.Entities!=null)
                    {
                        var entities=new List<Data>();
                        foreach(var entity in cancel.Entities)
                        {
                            if(!assets.Contains(entity.EntityGuid)){Partial();continue;}
                            var safe=new Data{{"EntityGuid",entity.EntityGuid},{"EntityName",entity.EntityName ?? ""}};
                            if(tiles.Contains(entity.TileIndex))safe.Add("TileIndex",entity.TileIndex);
                            entities.Add(safe);
                        }
                        row.Payload["Entities"]=entities;
                    }
                    return;
                case MoodMessageNotificationData message:
                    if (Known(message.OtherEmpireIndex))
                    {
                        Put("OtherEmpireIndex",message.OtherEmpireIndex);
                        // The localization-key array is static metadata, not this message’s payload.
                    }
                    Partial();return; // No AI behaviour state.
                case CulturalOsmosisEventTriggeredNotificationData c:
                    var os=c.CulturalOsmosisEventInfo;
                    if (os.ReceivingEmpireIndex!=me || os.ProposingEmpireIndex==me){Partial();return;}
                    Contact("ProposingEmpireIndex",os.ProposingEmpireIndex);
                    Put("ReceivingEmpireIndex",os.ReceivingEmpireIndex);Put("EventType",os.EventType);
                    Put("ItemName",os.ItemName);Put("CivicChoiceName",os.CivicChoiceName);
                    Put("AcceptMoneyCost",os.AcceptMoneyCost);Put("DiscardInfluenceCost",os.DiscardInfluenceCost);
                    Put("DiscardScienceBoost",os.DiscardScienceBoost);
                    Put("AcceptFailureFlags",os.AcceptFailureFlags);Put("DiscardFailureFlags",os.DiscardFailureFlags);
                    if (assets.Contains(os.SettlementSimulationEntityGUID))
                    {
                        Put("SettlementSimulationEntityGUID",os.SettlementSimulationEntityGUID);
                        Place("WorldPosition",c.WorldPosition);
                    }
                    Partial();return;
                case InternationalCivicVoteStartedNotificationData x:Civic(x.InternationalCivicVoteInfo,true);return;
                case InternationalCivicVoteEndingSoonNotificationData y:Civic(y.InternationalCivicVoteInfo,false);return;
                case InternationalCrisisVoteStartedNotificationData z:Crisis(z.InternationalCrisisVoteInfo,true);return;
                case InternationalCrisisVoteEndingSoonNotificationData w:Crisis(w.InternationalCrisisVoteInfo,false);return;
                case InternationalIdeologicalConsensusChangedNotificationData a:Consensus(a.InternationalIdeologicalConsensusInfo,false);return;
                case InternationalIdeologicalConsensusUnlockedNotificationData b:Consensus(b.InternationalIdeologicalConsensusInfo,true);return;
            }
            Simple(data);
        }

        private void Surrender(ForcedToSurrenderNotificationData x)
        {
            if (!Known(x.OtherEmpireIndex) || x.OtherEmpireIndex==me){Partial();return;}
            Put("OtherEmpireIndex",x.OtherEmpireIndex);Put("SubmissionIncluded",x.SubmissionIncluded);
            Put("MoneyRetributionIncluded",x.MoneyRetributionIncluded);
            if (x.MoneyRetributionIncluded)
            {
                if (x.NumberOfMoneyRetribution>=0)Put("NumberOfMoneyRetribution",x.NumberOfMoneyRetribution);
                else Partial();
                if (NativeValue.ExactPrice(x.MoneyGainPerRetribution).HasValue)
                    Put("MoneyGainPerRetribution",x.MoneyGainPerRetribution);
                else Partial();
            }
            if(x.IncludedDemands!=null)
            {
                var claims=new List<Data>();
                foreach(var d in x.IncludedDemands)
                {
                    if (!d.Included || d.DemandIndex<0){Partial();continue;}
                    // A notification can outlive the referenced claim. Its pool index
                    // must never reconnect a historical notice to a newly allocated row.
                    claims.Add(new Data{{"DemandGainType",d.DemandGainType.ToString()},
                        {"NumberOfGrievances",d.NumberOfGrievances},{"WarCostPerGrievance",NativeValue.Exact(d.WarCostPerGrievance)},
                        {"Included",d.Included},{"DemandGain",Gain(d.DemandGain,d.DemandGainType)}});
                }
                if (claims.Count>0)Partial();
                row.Payload["IncludedDemands"]=claims;
            }
            if(x.SurrenderTerritories!=null)
            {
                var lands=new List<Data>();
                foreach(var t in x.SurrenderTerritories)
                {
                    if (!t.Included || !regions.Contains(t.TerritoryIndex)){Partial();continue;}
                    lands.Add(new Data{{"TerritoryIndex",t.TerritoryIndex},{"WarCost",NativeValue.Exact(t.WarCost)},{"Included",t.Included}});
                }
                row.Payload["SurrenderTerritories"]=lands;
            }
        }

        private void Civic(InternationalCivicVoteInfo vote,bool recordStartTurn)
        {
            Put("CurrentState",vote.CurrentState);Put("CivicName",vote.CivicName);
            Contact("SessionLeaderEmpireIndex",vote.SessionLeaderEmpireIndex);
            Put("TurnBegin",vote.TurnBegin);Put("TurnEnd",vote.TurnEnd);
            if (recordStartTurn)RecordEventTurn(vote.TurnBegin,"TurnBegin");
            Partial(); // Public election data only. Ballots and sway stay in the viewer’s Congress panel.
        }

        private void Crisis(InternationalCrisisVoteInfo vote,bool recordStartTurn)
        {
            if (!Known(vote.DeclaratorEmpireIndex) || !Known(vote.TargetedEmpireIndex)){Partial();return;}
            Contact("DeclaratorEmpireIndex",vote.DeclaratorEmpireIndex);Contact("TargetedEmpireIndex",vote.TargetedEmpireIndex);
            Put("CurrentState",vote.CurrentState);Put("TurnBegin",vote.TurnBegin);Put("TurnEnd",vote.TurnEnd);
            if (recordStartTurn)RecordEventTurn(vote.TurnBegin,"TurnBegin");
            Partial();
        }

        private void Consensus(InternationalIdeologicalConsensusInfo c,bool recordUnlockTurn)
        {
            if(!c.IsUnlocked){Partial();return;}
            Put("DefinitionName",c.DefinitionName);Put("UnlockTurn",c.UnlockTurn);
            Put("ContributionCount",c.ContributionCount);Put("ContributionRequiredCount",c.ContributionRequiredCount);
            Put("GlobalConsensus",c.GlobalConsensus);Put("ActiveOrientationName",c.ActiveOrientationName);
            if (recordUnlockTurn)RecordEventTurn(c.UnlockTurn,"UnlockTurn");
            if (c.MajorEmpireContributionCounts!=null && me<c.MajorEmpireContributionCounts.Length)
                Put("MyContributionCount",c.MajorEmpireContributionCounts[me]);
            Partial();
        }

        private void Aftermath(BattleAftermathInfo battle)
        {
            var a=battle.Attacker;
            var d=battle.Defender;
            int attacker=a.LeaderEmpireIndex, defender=d.LeaderEmpireIndex;
            if ((ulong)battle.BattleGUID==0 || attacker==defender ||
                a.BattleContenderAftermathInfos==null || d.BattleContenderAftermathInfos==null ||
                !battle.IsContender(me)){Partial();return;}
            bool atk=attacker==me || a.ThirdPartyReinforcementEmpireIndexes?.Contains(me)==true;
            bool def=defender==me || d.ThirdPartyReinforcementEmpireIndexes?.Contains(me)==true;
            if (atk==def){Partial();return;}
            var group=atk?a:d;
            var other=atk?d:a;
            BattleGroupRoleType expectedRole=atk?BattleGroupRoleType.Attacker:BattleGroupRoleType.Defender;
            if (group.Role!=expectedRole ||
                group.BattleContenderAftermathInfos.Count(c=>c.EmpireIndex==me)!=1 ||
                other.BattleContenderAftermathInfos.Any(c=>c.EmpireIndex==me) ||
                !group.TryGetContender(me,out BattleContenderAftermathInfo contender) ||
                contender.EmpireIndex!=me || contender.Role!=group.Role){Partial();return;}
            Put("BattleGUID",(ulong)battle.BattleGUID);Put("VictoryType",battle.VictoryType);
            Put("WasSiege",battle.WasSiege);Put("WasAmbush",battle.WasAmbush);
            Put("NumberOfRounds",battle.NumberOfRounds);
            Contact("AttackerEmpireIndex",attacker);Contact("DefenderEmpireIndex",defender);
            string side=atk?"Attacker":"Defender";
            Put("OwnGroupRole",side);
            Put(side+"Result",group.BattleResult);
            if (me==group.LeaderEmpireIndex)
            {
                Put(side+"Units",group.NumberOfUnits);
                Put(side+"DeadUnits",group.NumberOfDeadUnits);
                Put(side+"HealthBefore",group.HealthRatioBeforeBattle);
                Put(side+"HealthAfter",group.HealthRatioAfterBattle);
                if (atk && row.IsNewThisTurn)row.EngagementReceipt=EngagementReceipts.ForOwnNotification(me,view.Meta.Turn,battle);
            }
            else
            {
                Put(side+"Units",contender.NumberOfUnits);
                if (TryCountOwnDeadUnits(contender,me,out int ownDead))
                    Put(side+"DeadUnits",ownDead);
                Put(side+"HealthBefore",contender.HealthRatioBeforeBattle);
                Put(side+"HealthAfter",contender.HealthRatioAfterBattle);
            }
            Partial();
        }

        private static bool TryCountOwnDeadUnits(BattleContenderAftermathInfo contender,int seat,out int deadUnits)
        {
            deadUnits=0;
            // The engine never writes BattleContenderAftermathInfo.NumberOfDeadUnits (it stays 0).
            // Sum only verified own unit entries; omit DeadUnits if the roster is incomplete.
            var parties=contender.ParticipantAftermathInfos;
            if (contender.EmpireIndex!=seat || contender.NumberOfUnits<0 || parties==null ||
                contender.ParticipantAftermathInfosCount<0 || contender.ParticipantAftermathInfosCount>parties.Length)
                return false;
            var seen=new HashSet<ulong>();
            int total=0, dead=0;
            for (int i=0;i<contender.ParticipantAftermathInfosCount;i++)
            {
                var party=parties[i];
                if (party.EmpireIndex!=seat || party.BattleUnitAftermathInfos==null)return false;
                foreach (var u in party.BattleUnitAftermathInfos)
                {
                    if (u.EmpireIndex!=seat || (ulong)u.UnitGUID==0 || !seen.Add((ulong)u.UnitGUID) ||
                        !NativeValue.Present(u.HealthRatioAfter))return false;
                    total++;
                    if (u.IsDead)dead++;
                }
            }
            if (total!=contender.NumberOfUnits)return false;
            deadUnits=dead;
            return true;
        }

        // This switch is an explicit per-kind field allowlist. No default reflection or ToString on unknown objects.
        private void Simple(object data)
        {
            object Get(string name)=>data.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public)?.GetValue(data);
            void Value(string name)=>Put(name,Get(name));
            void ReceivedName()
            {
                string key=NoticeNameScope.Member(row.Category);
                if (key==null || row.PayloadComplete!=true || !(Get(key) is EntityNameInfo copy))
                {
                    Partial();
                    return;
                }
                // The seven notification UI delegates format EntityNameInfo.ToString().
                // Use a value copy so the struct's localization cache stays detached.
                string label=copy.ToString();
                if (NoticeNameScope.Visible(view,row,key,label))Put(key,label);
                else Partial();
            }
            bool TryGetEmpireIndex(string name, out int idx)
            {
                object raw = Get(name);
                if (raw is int i) { idx = i; return true; }
                if (raw is short s) { idx = s; return true; }
                idx = -1;
                return false;
            }
            bool Empire(string name)
            {
                if (TryGetEmpireIndex(name, out int idx)) return Contact(name, idx);
                Partial();
                return false;
            }
            bool Asset(string name)
            {
                var value=Get(name);
                ulong id=value is SimulationEntityGUID guid?(ulong)guid:value is ulong u?u:0;
                if(assets.Contains(id)){Put(name,id);return true;}
                Partial();
                return false;
            }
            bool OwnCollection(string name)
            {
                var value=Get(name);
                ulong id=value is SimulationEntityGUID guid?(ulong)guid:value is ulong u?u:0;
                if(id!=0UL && ownCollections.Contains(id)){Put(name,id);return true;}
                Partial();
                return false;
            }
            bool OwnDecoyTile(string name)
            {
                if(Get(name) is int i && i>=0 && (tiles.Contains(i) || exploredTiles.Contains(i))){Put(name,i);return true;}
                Partial();
                return false;
            }
            bool Tile(string name)
            {
                if(Get(name) is int i && tiles.Contains(i)){Put(name,i);return true;}
                Partial();
                return false;
            }
            bool Site(string name)
            {
                if(Get(name) is WorldPosition p)return Place(name,p);
                Partial();
                return false;
            }
            bool Special(string name)
            {
                var value=Get(name);
                if (name=="TerritoryIndex" && value is int t && regions.Contains(t)){Put(name,t);return true;}
                if (value is DemandGain g && Get("DemandGainType") is DemandGainType type){row.Payload[name]=Gain(g,type);return true;}
                if (value is Enum resource && view.Economy?.Resources?.Exists(r=>r!=null && r.HasAppeared && r.IsDiscovered &&
                    (r.Name==resource.ToString() || r.MapResourceName==resource.ToString()))==true){Put(name,resource);return true;}
                Partial();
                return false;
            }
            switch(row.Category)
            {
                case "AllianceBroken":
                case "JustifiedWarAvailable":
                case "WarAllOutWarStarted":
                case "WarEndedBySurrender":
                case "WarEndedByWhitePeace":
                case "YouCanForceASurrender":
                    Empire("OtherEmpireIndex"); break;
                case "AllianceEndedBetweenThirdParties":
                case "AllianceStarted":
                case "DiplomaticFirstMeet":
                case "OtherWarEscalationNextTurn":
                case "OtherWarEscalationSoon":
                case "WarDeclaredBetweenThirdParties":
                case "WarEndedBetweenThirdParties":
                case "WarEscalationAvailable":
                    Empire("InitiatorEmpireIndex"); Empire("OtherEmpireIndex"); break;
                case "ArmyDisorganizedByThem":
                    Asset("ArmyGuid"); Tile("TileIndex"); break;
                case "ArmyGarrisonDestroyed":
                case "TradeLeechActionForcedToBeCancelled":
                    Asset("ArmyGUID"); Tile("TileIndex"); break;
                case "ArmyKilledBySpyHuntKiller":
                case "ArmyKilledBySpyHunt":
                    if (Tile("TileIndex")) Value("NumberOfUnits"); break;
                case "ArmyLostAtSeaDestroyed":
                case "ArmyTrespassingDestroyed":
                case "OceanicTilesReveal":
                case "TradeLeechStartedByUs":
                    Tile("TileIndex"); break;
                case "DecoyArmyRevealedByThem":
                    OwnDecoyTile("TileIndex"); break;
                case "ArmyLostAtSea":
                case "ArmyNewlyLostAtSea":
                case "CanBuildFirstSettlement":
                case "RentLastTurn":
                    Asset("ArmyGUID"); break;
                case "ArmyMarkedForSpyHunt":
                    Tile("TileIndex"); Asset("ArmyGUID"); break;
                case "ArmyRetreatDestroyed":
                    Asset("ArmyGUID"); Tile("TileIndex"); Partial(); break;
                case "ArmyStartsStealingTerritory":
                    Empire("OtherEmpireIndex"); Special("TerritoryIndex"); break;
                case "ArtificialWonderCompletedByYou":
                    Value("ArtificialWonderIndex");
                    if (Get("ArtificialWonderIndex") is int completedWonderIdx &&
                        TryResolveArtificialWonderName(completedWonderIdx, out string completedWonderName))
                        Put("ArtificialWonderDefinitionName", completedWonderName);
                    Value("FameGain");
                    break;
                case "ArtificialWonderDestroyed":
                    if (Get("ArtificialWonderIndex") is int destroyedWonderIdx &&
                        TryResolveArtificialWonderName(destroyedWonderIdx, out string destroyedWonderName))
                        Put("ArtificialWonderDefinitionName", destroyedWonderName);
                    else Partial();
                    if (Empire("DestroyerEmpireIndex")) Value("DamageSource");
                    break;
                case "BattleLost":
                    if (Empire("OtherEmpireIndex")) Value("MoralLoss");
                    Site("BattlePosition"); Value("IsSiege"); Value("IsRetreat"); Value("IsAmbush"); break;
                case "BattleWon":
                    if (Empire("OtherEmpireIndex")) Value("MoralGain");
                    Site("BattlePosition"); Value("IsSiege"); Value("IsAmbush"); break;
                case "BombardmentSuffered":
                    Value("BombardmentType"); Value("IsStealthy");
                    bool bombStealthy = Get("IsStealthy") is bool st && st;
                    if (!bombStealthy &&
                        TryGetEmpireIndex("StrikerEmpire", out int bombStriker) &&
                        Get("StackPoolAllocationIndex") is int bombStackIdx &&
                        Known(bombStriker) &&
                        TryVerifyBombardmentSameStrikerL1(bombStackIdx, bombStriker, me))
                        Put("StrikerEmpireIndex", bombStriker);
                    else Partial();
                    break;
                case "CanAssimilateMinorEmpire":
                    Empire("MinorEmpireIndex"); break;
                case "PreparingNuclearStrike":
                case "FiredNuclearStrike":
                    bool knownLauncher = Empire("EmpireIndex");
                    bool knownTarget = Empire("TargetEmpireIndex");
                    bool visibleTarget = Tile("TargetTileIndex");
                    bool ownStrike = knownLauncher && TryGetEmpireIndex("EmpireIndex", out int strikeLauncher) && strikeLauncher == me;
                    if (ownStrike || (knownLauncher && knownTarget && visibleTarget)) Value("UnitDefinitionName");
                    break;
                case "CanceledNuclearStrike":
                    Empire("EmpireIndex"); Empire("TargetEmpireIndex"); Tile("TargetTileIndex"); Site("LaunchSitePosition"); break;
                case "FirstNuclearStrike":
                    Empire("EmpireIndex"); Site("TargetPosition"); break;
                case "CanConvertOutpostToCity":
                case "CityStagnation":
                case "CityStarvation":
                case "CityThreatOfStarvation":
                    Asset("SettlementGUID"); break;
                case "ChallengeChapterComplete":
                    Value("EventIndex"); Value("ChapterIndex"); break;
                case "ChallengeElementComplete":
                    Value("EventIndex"); Value("ChapterIndex"); Value("EventElementIndex"); break;
                case "CityCrisis":
                    Asset("CityGUID"); Tile("TileIndex"); break;
                case "CityFreedByThirdParty":
                    Empire("LiberatingEmpireIndex"); Empire("OccupyingEmpireIndex"); Asset("SettlementGUID"); break;
                case "CityManipulatedByThem":
                case "CityManipulatedByUs":
                    Asset("CityGuid"); Tile("TileIndex"); break;
                case "CivicsForced":
                    Value("CivicsDefinitionName"); Value("NewChoiceDefinitionName"); Value("NewChoiceIndex"); break;
                case "CivicsPointGain":
                    Value("Gain"); break;
                case "CompetitiveDeedLocked":
                case "CompetitiveDeedWonByYou":
                    if(Get("CompetitiveDeedIndex") is int nativeDeedIndex && deedNotices.TryGetValue(nativeDeedIndex,out var deed) &&
                        DeedVisibility.NoticeAllowed(deed,me,row.Category))
                    {
                        Put("CompetitiveDeedDefinitionName",deed.DefinitionName);
                        if(deed.ElementName!=null)Put("CompetitiveDeedElementName",deed.ElementName);
                        if(deed.MapTargetName!=null)Put("CompetitiveDeedMapTarget",deed.MapTargetName);
                        if(deed.ViewerWinningTurn.HasValue)
                        {
                            Put("CompetitiveDeedWinningTurn",deed.ViewerWinningTurn.Value);
                            if (row.Category=="CompetitiveDeedWonByYou")
                                RecordEventTurn(deed.ViewerWinningTurn.Value,"CompetitiveDeedWinningTurn");
                        }
                    }
                    // The raw position can disclose how many hidden instances precede this row.
                    Partial();
                    if(row.Category=="CompetitiveDeedWonByYou"){Site("WorldPosition"); Value("Focus"); Value("FocusMode");}
                    break;
                case "ConsulatAgreementAccepted":
                case "ConsulatAgreementCanceled":
                case "ConsulatAgreementProposed":
                case "ConsulatAgreementRefused":
                    if (Empire("InitiatorEmpireIndex")) Value("Agreement"); break;
                case "ConsulatAgreementAvailable":
                    Empire("InitiatorEmpireIndex"); break;
                case "ConsulatAgreementFreezed":
                    if (Empire("InitiatorEmpireIndex") & Empire("AgressorEmpireIndex")) Value("NumberOfAgreements"); break;
                case "ConsulatAgreementUnfreezed":
                    if (Empire("InitiatorEmpireIndex")) Value("NumberOfAgreements"); break;
                case "ConsulatDestroyed":
                    Tile("ConsulatTileIndex"); Empire("DestructorEmpireIndex"); break;
                case "ConsulatLeverageAction":
                    if (Empire("InitiatorEmpireIndex") & Empire("OtherEmpireIndex")) { Value("LeverageActionType"); Value("NumberOfAffectedTargets"); } break;
                case "CulturalAgreementsDowngraded":
                    if (Empire("OtherEmpireIndex")) { Value("NewCulturalAgreementsLevel"); Value("OldCulturalAgreementsLevel"); } break;
                case "CulturalConversionEnded":
                    Special("TerritoryIndex"); Empire("EmpireIndex"); break;
                case "CultureConversionStarted":
                    if (Special("TerritoryIndex")) Value("NumberOfTurnBeforeConversion");
                    if (TryGetEmpireIndex("ContestantIndex", out int cultureContestant) && Known(cultureContestant))
                        Put("ContestantEmpireIndex", cultureContestant);
                    else Partial();
                    break;
                case "CuriosityCollected":
                case "IntelCollected":
                    if (Asset("ArmyGUID") | Tile("TileIndex")) Value("CuriosityDefinitionName"); Partial(); break;
                case "DemandCreated":
                    Empire("CreatorEmpireIndex"); Partial(); break;
                case "DemandsAccepted":
                case "DemandsWithdrawn":
                    if (Empire("OtherEmpireIndex")) Value("DemandsCount"); break;
                case "DemandsReceived":
                    if (Empire("OtherEmpireIndex")) { Value("DemandGainType"); Special("DemandGain"); } break;
                case "DemilitarizedTerritory":
                    Empire("InitiatorEmpireIndex"); Special("TerritoryIndex"); break;
                case "DiplomaticAgreementRefused":
                    if (Empire("InitiatorEmpireIndex") & Empire("OtherEmpireIndex")) { Value("AgreementCategory"); Value("CurrentAgreementsLevel"); } break;
                case "DiplomaticAgreementSigned":
                    if (Empire("InitiatorEmpireIndex") & Empire("OtherEmpireIndex")) { Value("SignedAgreementCategory"); Value("SignedAgreementsLevel"); } break;
                case "DiplomaticReaction":
                    if (Empire("InitiatorEmpireIndex") & Empire("OtherEmpireIndex")) Value("DiplomaticAction"); break;
                case "DiplomaticStateChanged":
                    if (Empire("OtherEmpireIndex")) { Value("PreviousState"); Value("CurrentState"); } break;
                case "DistrictDisruptedByThem":
                    if (Tile("TileIndex")) Value("DistrictDefinitionName"); break;
                case "EconomicalAgreementsDowngraded":
                    if (Empire("OtherEmpireIndex")) { Value("NewEconomicalAgreementsLevel"); Value("OldEconomicalAgreementsLevel"); } break;
                case "EmpireHasBeenEliminated":
                case "YourEmpireHasBeenEliminated":
                    Empire("EliminatedEmpireIndex"); Empire("EliminationInitiator"); break;
                case "EndGame":
                    Value("EndGameCause"); Value("CustomEndGameUIMapperName"); break;
                case "EraStarUnlocked":
                    Value("EraStarDefinitionName"); Value("Level"); Value("EraIndex"); break;
                case "FactionEvolution":
                    Value("FactionDefinitionName"); Partial(); break;
                case "FinalEra":
                    Value("EndGameDefinition"); Empire("EmpireIndex"); break;
                case "FirstArmyRespawned":
                    Tile("TileIndex"); Asset("ArmyGuid"); break;
                case "FirstGrowthLocked":
                    Asset("CityGUID"); Tile("TileIndex"); break;
                case "FirstNationalProjectFinished":
                    Empire("EmpireIndex"); Site("ProjectPosition"); Value("Family"); Value("IsSpaceRaceVictoryActive"); break;
                case "GiftAccepted":
                    Empire("EmpireWhoAccepted"); Partial(); break;
                case "GiftRefused":
                    Empire("EmpireWhoRefused"); Partial(); break;
                case "GrievanceAvailable":
                    if (Empire("OtherEmpireIndex")) { Value("GrievanceType"); Value("GrievanceIndex"); Tile("TileIndex"); } break;
                case "GrievanceForgiven":
                    if (Empire("OtherEmpireIndex")) { Value("GrievanceType"); Tile("TileIndex"); } break;
                case "GrievanceRenounced":
                    if (Empire("OtherEmpireIndex")) { Value("GrievanceCount"); Value("GrievanceType"); } break;
                case "HolySiteDestroyed":
                    if (Tile("TileIndex")) { Value("HolySiteName"); Value("DamageSource"); }
                    Empire("DestroyerEmpireIndex");
                    break;
                case "InformationAgreementsDowngraded":
                    if (Empire("OtherEmpireIndex")) { Value("NewInformationAgreementsLevel"); Value("OldInformationAgreementsLevel"); } break;
                case "InternationalUnlockedByOther":
                case "InternationalUnlockedByYou":
                    Empire("UnlockerEmpireIndex"); break;
                case "LandmarkDiscovered":
                    Value("IsFirstToDiscover"); Value("LocalizedName"); Empire("FirstDiscovererEmpireIndex"); Value("Type"); Value("TerrainTypeName"); Partial(); break;
                case "MilitaryAgreementsDowngraded":
                    if (Empire("OtherEmpireIndex")) { Value("NewMilitaryAgreementsLevel"); Value("OldMilitaryAgreementsLevel"); } break;
                case "MinorPatronageLevelLowered":
                    Empire("MinorEmpireIndex"); Tile("TileIndex"); break;
                case "MinorTreatyLost":
                case "NewTreatyGroupUnlock":
                    Empire("MinorEmpireIndex"); Tile("TileIndex"); Partial(); break;
                case "NationalProjectFinished":
                case "NationalProjectOwnedFinished":
                    Empire("EmpireIndex"); Site("ProjectPosition"); Value("Family"); Value("FameEarned"); Value("ProjectLevel"); break;
                case "NationalProject_SpaceLaunch_Success":
                    if (Tile("TileIndex")) { Value("SpaceLaunchProbabilityState"); Value("NotFirstSuccess"); } break;
                case "NationalProject_SpaceLaunch_Failure":
                    if (Tile("TileIndex")) Value("SpaceLaunchProbabilityState"); break;
                case "NaturalWonderDiscovered":
                    Value("NaturalWonderDefinitionName"); Value("IsFirstToDiscover"); Value("FameGain"); Value("ScienceGain"); Value("KnowledgeGain"); Partial(); break;
                case "NewSettlementCreated":
                    Asset("InitiatorGUID"); Asset("SettlementGUID"); break;
                case "NoRemainingCityOrArmy":
                    Empire("VictorEmpireIndex"); break;
                case "OpponentBadgeUpdated":
                    if (TryGetEmpireIndex("OtherEmpireIndex", out int badgePeer) && HasFullContact(badgePeer))
                    {
                        Put("OtherEmpireIndex", badgePeer);
                        Value("Badge");
                        Value("BadgeLevel");
                    }
                    else
                    {
                        Empire("OtherEmpireIndex");
                        Partial();
                    }
                    break;
                case "OpponentMoraleLow":
                case "YourMoraleLow":
                    if (Empire("OtherEmpireIndex")) Value("MoralAmount");
                    break;
                case "OtherEmpireBoughtYouAResourceDeposit":
                    Empire("OtherEmpireIndex"); Special("ResourceType"); Tile("TileIndex"); break;
                case "OtherEmpireInvestedInYourResource":
                    if (Empire("OtherEmpireIndex")) { Value("MoneyGained"); Special("ResourceType"); Tile("TileIndex"); } break;
                case "OtherEmpireResigned":
                    Empire("ResignedEmpireIndex"); Partial(); break;
                case "OtherFactionEvolution":
                    Value("OtherFactionDefinitionName");
                    if (Empire("OtherEmpireIndex")) Value("PreviousOtherFactionDefinitionName");
                    break;
                case "OtherStealthCollectionRevealed":
                    Special("TerritoryIndex"); break;
                case "PollutionAtmosphereIncreasedFirstTime":
                    Value("PollutionLevel"); Empire("TopPolluterIndex"); Value("FameGained"); Value("AppliedStatusName"); break;
                case "PollutionAtmosphereIncreased":
                    Value("PollutionLevel"); Empire("TopPolluterIndex"); Value("AppliedStatusName"); break;
                case "PollutionTerritoryIncreased":
                    if (Special("TerritoryIndex")) { Value("PollutionLevel"); Value("StatusApplied"); } break;
                case "PopulationGain":
                    if (Site("SettlementPosition")) { Value("PopulationGain"); ReceivedName(); } break;
                case "PopulationLossMigration":
                case "PopulationLossStarvation":
                    if (Site("SettlementPosition")) { Value("PopulationLoss"); ReceivedName(); } break;
                case "PopulationStolen":
                    if (Asset("StealingSettlement") | Asset("VictimSettlement")) Value("PopulationStolen"); break;
                case "Ransacked":
                    Empire("AttackerEmpireIndex"); Tile("TileIndex"); Partial(); break;
                case "RansackSuccessfulByYou":
                    Tile("TileIndex"); Empire("DefenderEmpireIndex"); break;
                case "RansackSuccessfulOnYou":
                    Tile("TileIndex"); Empire("AttackerEmpireIndex"); break;
                case "ReligionChanged":
                    if (Empire("LeaderIndex")) ReceivedName(); break;
                case "ReligiousConversionEnded":
                    if (Special("TerritoryIndex")) ReceivedName(); break;
                case "ReligiousConversionStarted":
                    if (Special("TerritoryIndex")) { Value("ConversionTime"); ReceivedName(); } break;
                case "ResourceTraded":
                    if (Empire("BuyerEmpireIndex")) Value("SellerGain"); break;
                case "RevolutionFinished":
                    Value("RevolutionDefinitionName"); break;
                case "RevolutionHappening":
                    Value("RevolutionDefinitionName"); Value("NumberOfCivicsReseted"); Value("NumberOfCivicsRefunded"); break;
                case "StealthActivity":
                    if (Special("TerritoryIndex")) Value("TurnCountdown"); break;
                case "StealthCollectionRevealed":
                case "StealthSoonOutOfStealth":
                    OwnCollection("CollectionGUID"); break;
                case "TenetChosen":
                    if (Empire("LeaderIndex")) { Value("TenetName"); ReceivedName(); } break;
                case "TerritoryOwnerChanged":
                    if (Special("TerritoryIndex") & Empire("NewEmpireIndex")) { Value("MoneyCost"); Value("TransactionNature"); } break;
                case "ThirdPartyReinforcedTheirGroup":
                case "ThirdPartyReinforcedYourGroup":
                case "ThirdPartyReinforcementOpportunity":
                    Empire("AlliedEmpireIndex");
                    var rawBattleGuid = Get("BattleGUID");
                    ulong battleGuid = rawBattleGuid is SimulationEntityGUID bg ? (ulong)bg : (rawBattleGuid is ulong bu ? bu : 0UL);
                    bool otherFieldsComplete = row.PayloadComplete == true;
                    Partial();
                    if (battleGuid != 0UL && pendingBattleNotices != null)
                        pendingBattleNotices[row] = new PendingBattleSlotNotice { BattleGuid = battleGuid, OtherFieldsComplete = otherFieldsComplete };
                    break;
                case "TradeLeechInitiatedAgainstUs":
                    Empire("ArmyOwnerIndex"); Tile("TileIndex"); break;
                case "Trade":
                    bool tradePeer = Empire("OtherEmpireIndex");
                    Tile("ResourceTileIndex"); Special("Resource");
                    if (tradePeer)
                    {
                        bool forwarded = Get("IsForwardingTrade") is bool fwd && fwd;
                        Value("IsForwardingTrade");
                        if (!forwarded || Empire("SourceForwardedEmpireIndex")) Value("SellingPrice");
                    }
                    break;
                case "TradeRansackGained":
                    bool ransackKnown = Empire("AttackerEmpireIndex") & Tile("RansackedTileIndex") &
                        Empire("ResourceOwnerIndex") & Empire("TradeRoadDestinationEmpireIndex");
                    Tile("ResourceTileIndex"); Asset("DestinationSettlement"); Special("Resource");
                    if (ransackKnown) Value("RansackValue");
                    break;
                case "TradeRelationDestroyed":
                case "TradeRelationShortSupplied":
                case "TradeRelationSuspended":
                    Empire("SellerEmpireIndex"); Empire("DestroyerEmpireIndex"); Tile("TileIndex"); break;
                case "TradeRoadDestroyedDestination":
                    Empire("OriginEmpireIndex"); Special("ResourceType"); break;
                case "TradeRoadDestroyedOrigin":
                    Empire("DestinationEmpireIndex"); Special("ResourceType"); break;
                case "TradeRoadFreezedDestination":
                case "TradeRoadFreezedOrigin":
                    Empire("OtherEmpireIndex"); Special("Resource"); break;
                case "UnlockedFactionEvolutionReminder":
                    // This is a mutable public static game value, not a member of the empty instance.
                    Put("ReminderPeriod",NotificationGuard.ReminderPeriod(data.GetType()));break;
                case "UnsanctionedWarDeclaredBetweenThirdParties":
                    if (Empire("InitiatorEmpireIndex") & Empire("OtherEmpireIndex")) Value("LeverageGain"); break;
                case "UnsanctionedWarDeclared":
                    if (Empire("OtherEmpireIndex")) { Value("LeverageGain"); Value("EmpireMoral"); Value("OtherEmpireMoral"); }
                    break;
                case "VassalageBrokenBetweenThirdParties":
                    Empire("VassalEmpireIndex"); Empire("LiegeEmpireIndex"); break;
                case "WarAllOutWarReminder":
                    // Native DiplomaticAncillary.NewTurnBegin_AllOutWarPenaltyReminder (IL 0117) copies
                    // RightAmbassy.AllOutWarStabilityPenalty into LeftEmpire's notification; never emit raw StabilityPenalty.
                    Empire("OtherEmpireIndex"); Partial(); break;
                case "WarDeclared":
                    if (Empire("OtherEmpireIndex")) { Value("EmpireMoral"); Value("OtherEmpireMoral"); }
                    break;
                case "WarEndedByLiberation":
                    Empire("OtherEmpireIndex"); Empire("ExLiegeIndex"); Empire("ExVassalIndex"); break;
                case "WarEndedBySubmission":
                    Empire("OtherEmpireIndex"); Empire("LiegeIndex"); Empire("VassalIndex"); break;
                default:
                    // The wrapper already checked the native assembly and namespace.
                    // A genuinely fieldless struct has no per-event payload to lose.
                    if (!NotificationGuard.Fieldless(data.GetType()))Partial();
                    break;
            }
        }
    }
}
