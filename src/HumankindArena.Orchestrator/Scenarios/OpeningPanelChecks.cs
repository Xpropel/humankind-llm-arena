using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Additional viewer-bound paths exercised only when auditing an entire set
// of independently verified openings. No simulation or external calls.
internal sealed class OpeningPanelChecks
{
    private int _tacticalReplies,_replyChars,_priorChars;
    private int _projectReads, _denyMoney, _denyInfluence, _denyPopulation;
    private int _reads,_participants,_observers,_air,_cities,_requirements,_listed,_denied,_shortages;

    public void Check(EmpireCompleteHumanView v,Func<string,string?,string> read)
    {
        void Probe(string tab,string? target=null,string? mustContain=null)
        {
            string text=read(tab,target);
            if(string.IsNullOrWhiteSpace(text)||mustContain!=null && !text.Contains(mustContain,StringComparison.Ordinal))
                throw new InvalidDataException("Missing typed panel for "+tab);
            ++_reads;
        }
        int seat=v.Meta.EmpireIndex;
        Probe("rules");
        Probe("trade","internal",$"Trade | T{v.Meta.Turn} | E{seat}");
        foreach(var w in v.WondersAndProjects.ArtificialWonders.Where(w=>w.IsEngineProductionCostExact==true &&
            w.EngineProductionCostExact.HasValue && w.ProductionCostSource=="EngineDefCost"))
        {
            var selector=$"project_cost:{w.DefinitionName}";
            var text=read("wonders",selector);
            var cost=w.EngineProductionCostExact!.Value.ToString("0.############################",System.Globalization.CultureInfo.InvariantCulture);
            if (!text.Contains("ViewerDefinitionCost="+cost+" Industry") ||
                !w.IsClaimedByViewer && (text.Contains("OwnProjectCost=") || text.Contains("Invested=")))
                throw new InvalidDataException("Viewer quote or project visibility mismatch");
            _projectReads++;
        }
        foreach (var work in v.WondersAndProjects.EmpireWideConstructions.Where(p=>p.EmpireIndex==seat &&
            p.VisibleSiteOnly==false && p.IsAllocated && p.Status is "InConstruction" or "Freezed"))
        {
            var parent=v.WondersAndProjects.ArtificialWonders.SingleOrDefault(w=>w.DefinitionName==work.DefinitionName);
            var suffix=parent?.PlacementSettlementGuid is >0 ? $":{parent.PlacementSettlementGuid}" : "";
            var text=read("wonders",$"project_cost:{work.DefinitionName}{suffix}");
            string Value(decimal? number) => number?.ToString("0.############################",System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
            if (!text.Contains("OwnProjectCost="+Value(work.CostExact)+" Industry") ||
                !text.Contains("Invested="+Value(work.InvestedExact)+" |") ||
                !text.Contains("ProductionPerTurn="+Value(work.ProductionGainPerTurnExact)) ||
                suffix!="" && !text.Contains("cityId="+parent!.PlacementSettlementGuid))
                throw new InvalidDataException("Shared project readings do not match the seat.");
            _projectReads++;
        }
        Probe("military","reports");
        Probe("military","air",$"Own air force | E{seat} T{v.Meta.Turn}");
        Probe("military","operations",$"Own field operations | E{seat} T{v.Meta.Turn}");
        foreach(var unit in v.Military.OwnSquadrons.Where(x=>x.SquadronGuid!=0))
        {
            Probe("military",$"squadron:{unit.SquadronGuid}",$"squadronId={unit.SquadronGuid} ");
            _air++;
        }
        if (v.Military.ActiveBattles.Any(b=>b.ViewerTurn?.RequireManualBattles==true))
        {
            var manuals=new ManualRepository();
            if(TurnPromptAssembler.TacticalReply(v,manuals) is {} reply)
            {
                var full=TurnPromptAssembler.AssembleWithReport(v,manuals);
                _tacticalReplies++;
                _replyChars+=reply.PromptMarkdown.Length;
                _priorChars+=full.PromptMarkdown.Length;
            }
        }
        foreach(var b in v.Military.ActiveBattles.Where(b=>!b.IsFinished))
        {
            if(b.ViewerTurn?.EmpireIndex==seat && b.BattleGuid!=0)
            {
                foreach(string suffix in new[]{"",":roster",":terrain",":support",":targets"})
                    Probe("military",$"battle:{b.BattleGuid}{suffix}",$"## Battle {b.BattleGuid}");
                _participants++;
            }
            else if (b.BattleGuid==0 || b.ViewerTurn==null &&
                b.AttackerEmpireIndex!=seat && b.DefenderEmpireIndex!=seat)
            {
                foreach (var suffix in new[]{"",":roster",":terrain",":support",":targets"})
                    Probe("military",$"battle:{b.BattleGuid}{suffix}","No matching participant battle");
                _observers++;
            }
        }
        foreach(var city in v.Settlements)
        {
            if(city.Status=="City" && city.SettlementGuid!=0)
            {
                foreach(var tab in new[]{"overview","catalog","damage","actions","sites","queue"})
                    Probe("cities",$"{city.SettlementGuid}:{tab}");
                _cities++;
            }
            foreach(var row in city.AvailableConstructions)
            {
                _listed++;
                if(row.IsAvailable && (row.BuyoutWithMoneyCost>0 || row.BuyoutMoneyExact>0m || row.OrderMoneyBuyoutExact>0m) &&
                    (CatalogQuote.Currency(row,"Money")==false || row.BuyoutInputs?.DefinitionAllowsBuyout==false))
                {
                    if(CatalogQuote.Currency(row,"Money")!=false || CatalogQuote.MoneyAllowed(row) ||
                        CatalogQuote.CanPay(v.Economy,row) || CatalogQuote.TryGetDirectQuote(row,"Money")!=null ||
                        CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row,"Money") ||
                        CatalogQuote.Money(row)!="unavailable" ||
                        CatalogQuote.Preview(v,row).Contains("Money buyout preview", StringComparison.Ordinal))
                        throw new InvalidDataException("Forbidden catalog quote");
                    _denied++;
                }
                bool blockedMoney=CatalogQuote.IsCurrencyDenied(row,"Money");
                bool blockedInfluence=CatalogQuote.IsCurrencyDenied(row,"Influence");
                bool blockedPopulation=CatalogQuote.IsCurrencyDenied(row,"Population");
                if (blockedMoney || blockedInfluence || blockedPopulation)
                {
                    string extras=BuyoutLedger.FormatAvailableBuyoutExtras(row);
                    string preview=CatalogQuote.Preview(v,row);
                    void VerifyBlocked(string currency)
                    {
                        if (CatalogQuote.Currency(row,currency)!=false ||
                            CatalogQuote.TryGetDirectQuote(row,currency)!=null ||
                            preview.Contains(currency+" buyout preview", StringComparison.Ordinal))
                            throw new InvalidDataException("Blocked catalog action shown as payable: "+currency);
                    }
                    if (blockedMoney)
                    {
                        VerifyBlocked("Money");
                        if(CatalogQuote.MoneyAllowed(row) || CatalogQuote.CanPay(v.Economy,row))
                            throw new InvalidDataException("Forbidden money payment.");
                        _denyMoney++;
                    }
                    if (blockedInfluence)
                    {
                        VerifyBlocked("Influence");
                        if (extras.Contains("InfBuyout") || CatalogQuote.Influence(row,true).Length!=0)
                            throw new InvalidDataException("Forbidden influence price shown.");
                        _denyInfluence++;
                    }
                    if (blockedPopulation)
                    {
                        VerifyBlocked("Population");
                        if (extras.Contains("PopBuyout") || preview.Contains("Population quote"))
                            throw new InvalidDataException("Forbidden population price shown.");
                        _denyPopulation++;
                    }
                }
                if(row.RequiredResources.Count==0)continue;
                var display=CatalogQuote.Access(v,row,true);
                foreach(var need in row.RequiredResources)
                {
                    var own=ConstructionResources.Match(v.Economy.Resources,need);
                    if(own==null || own.IsStrategic!=need.IsStrategic ||
                        !display.Contains("("+own.Name+") · access ",StringComparison.Ordinal))
                        throw new InvalidDataException("Catalog requirements mismatch");
                    _requirements++;
                    if(own.TotalAccessCount>=0 && need.MinimalLevelAccess is float required && own.TotalAccessCount<required)_shortages++;
                }
            }
        }
    }

    public override string ToString()=>
        $"Additional panel reads={_reads}, project quotes={_projectReads}, participant battles={_participants}, observer-only denials={_observers}, "+
        $"own squadrons={_air}, city catalogs={_cities}, entries={_listed}, blocked positive money costs={_denied}, "+
        $"denied rows checked money={_denyMoney} influence={_denyInfluence} population={_denyPopulation}, "+
        $"bound requirements={_requirements}, below minimum={_shortages}. "+
        $"Tactical-only replies={_tacticalReplies}, full prompt chars={_priorChars}, focused chars={_replyChars}.";
}
