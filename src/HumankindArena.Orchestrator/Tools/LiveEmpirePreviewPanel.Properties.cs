using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveEmpirePreviewPanel
{
    // The player's own displayed modifier is already on the empire banner.
    // A HUD value does not expose a property tree or authorize a native query.
    private static float? ObservedFameBonus(EmpireCompleteHumanView view)
    {
        var m=view.Meta;
        if(!m.IsAlive || m.EmpireIndex<0 || m.EmpireGuid==0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
           m.WorldSeed.HasValue || m.SandboxFrame<0 || m.Turn<=0 || m.CapturedAtUtc==default ||
           m.SeatObservationSequence is not >0 || m.ObservationSequence is not >0 ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           view.UnavailableSections is not {Count:0} ||
           m.FameGainBonus is not float value || !float.IsFinite(value) ||
           value==float.MinValue || value==float.MaxValue)return null;
        return value;
    }

    // One empire's research queue exposes its spendable balance. A rate or a
    // per-technology investment is a different number and cannot fill this field.
    private static decimal? OwnResearchStock(EmpireCompleteHumanView view)
    {
        var m=view.Meta;
        if(m is not {IsAlive:true,WorldSeed:null,EmpireIndex:>=0,EmpireGuid:>0,Turn:>0,SandboxFrame:>=0,
            ObservationSequence:>0,SeatObservationSequence:>0} || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) ||
            view.Technology is not {QueueObserved:true,Queue:not null,ResearchStockExact:decimal amount,
                CurrentResearchStock:float displayed} tech ||
            tech.QueueViewerEmpireIndex!=m.EmpireIndex || tech.QueueSource is not (ResearchVisibility.Department or ResearchVisibility.Ai) ||
            tech.ResearchStockSource!=tech.QueueSource+".CurrentResourceStock" || amount<0 ||
            !float.IsFinite(displayed) || displayed!=(float)amount ||
            !ResearchQueueTiming.Observed(view) || ResearchQueueTiming.ObservedStock(tech)!=amount)return null;
        return amount;
    }

    // Summary labels are bound to this seat's current HUD observation. They
    // never authorize arbitrary simulation properties or a standings lookup.
    private static ToolProcessOutcome? ReadPlayerProperty(EmpireCompleteHumanView view,
        NativeEmpireQueryRequest req,string tab,string? page)
    {
        if (req.EntityGuid is not ulong targetGuid || targetGuid == 0)
            return new(false,"ERROR [EmpirePreviewOutOfScope]: Select your own empire or settlement and a displayed property.",
                new(),view,"EmpirePreviewOutOfScope",tab);
        var catalog=PlayerPropertyCatalog.Read(view,targetGuid);
        if (!catalog.Owned || !PlayerPropertyCatalog.Identifier(req.PropertyName) ||
            req.SubPropertyName!=null && !PlayerPropertyCatalog.Identifier(req.SubPropertyName))
            return new(false,"ERROR [EmpirePreviewOutOfScope]: Select your own empire or settlement and a displayed property.",
                new(),view,"EmpirePreviewOutOfScope",tab);

        ToolProcessOutcome Result(string text,string code="")
        {
            if (!PanelPages.ReadSelection(text,page,out var selected,tab is "cities" or "settlements"))
                return new(false,selected,new(),view,"InvalidPage",tab);
            return new(code.Length==0,selected,new(),view,code,tab);
        }

        if (req.PropertyName=="list" && req.SubPropertyName==null)
        {
            string prefix=catalog.Empire?"prop:":req.EntityGuid!.Value.ToString(CultureInfo.InvariantCulture)+":prop:";
            var options=catalog.Options().Select(x=>"- "+prefix+x).ToList();
            if (catalog.Empire)
            {
                var info=view.Meta.EmpireInfo;
                if (OwnResearchStock(view).HasValue)
                    options.Add("- prop:ResearchStock (science currently held in your research queue)");
                if (ObservedFameBonus(view).HasValue)
                    options.Add("- prop:FameGainBonus (observed modifier on fame rewards)");
                if (TreasuryReading.Amount(view.Meta.OwnFame,view.Meta.OwnFameExact).HasValue)
                    options.Add("- prop:Fame (your observed fame)");
                if (DiplomacyNumbers.Read(info?.StrategicResourceAccessCountExact,info?.StrategicResourceAccessCount).HasValue)
                    options.Add("- prop:StrategicAccess (observed HUD counter)");
                if (DiplomacyNumbers.Read(info?.LuxuryResourceAccessCountExact,info?.LuxuryResourceAccessCount).HasValue)
                    options.Add("- prop:LuxuryAccess (observed HUD counter)");
            }
            return Result($"Displayed properties for E{view.Meta.EmpireIndex} T{view.Meta.Turn} frame {view.Meta.SandboxFrame}\n"+
                (options.Count==0?"No verified bindings in this observation.":string.Join("\n",options)));
        }

        if (catalog.Empire && tab is ("economy" or "empire") && req.SubPropertyName==null)
        {
            var info=view.Meta.EmpireInfo;
            if (req.PropertyName is "ResearchStock" or "ScienceStock")
            {
                string scope=FormattableString.Invariant($"E{view.Meta.EmpireIndex} T{view.Meta.Turn} frame {view.Meta.SandboxFrame} observation {view.Meta.SeatObservationSequence}");
                if(OwnResearchStock(view) is not decimal amount)
                    return Result($"ERROR [EmpirePreviewUnavailable]: Research stock is unconfirmed for {scope}. Refresh view_panel(tab=\"research\").",
                        "EmpirePreviewUnavailable");
                return Result(FormattableString.Invariant(
                    $"ResearchStock={amount:G29} science currently held in your research queue. For science per turn use prop:ResearchNet. {scope}."));
            }
            if (req.PropertyName is nameof(TurnMetaAndVictoryState.FameGainBonus) or "FameBonus")
            {
                string scope=FormattableString.Invariant($"E{view.Meta.EmpireIndex} T{view.Meta.Turn} frame {view.Meta.SandboxFrame}");
                if(ObservedFameBonus(view) is not float bonus)
                    return Result($"ERROR [EmpirePreviewUnavailable]: No verified fame bonus for {scope}.","EmpirePreviewUnavailable");
                string ratio=bonus.ToString("R",CultureInfo.InvariantCulture);
                string pct=bonus.ToString("+0.###%;-0.###%;0%",CultureInfo.InvariantCulture);
                return Result($"FameGainBonus={ratio} ({pct}) · own fame reward modifier · {scope}. For current fame use prop:Fame.");
            }
            if (req.PropertyName is "Fame" or nameof(TurnMetaAndVictoryState.OwnFame))
            {
                var fame=TreasuryReading.Amount(view.Meta.OwnFame,view.Meta.OwnFameExact);
                string origin=$"E{view.Meta.EmpireIndex} T{view.Meta.Turn} frame {view.Meta.SandboxFrame} · Meta.OwnFame";
                return fame.HasValue
                    ? Result($"Fame={fame.Value.ToString("G29",CultureInfo.InvariantCulture)} · {origin}.")
                    : Result($"ERROR [EmpirePreviewUnavailable]: {origin} has no reading.","EmpirePreviewUnavailable");
            }
            bool strategic=req.PropertyName is "StrategicAccess" or nameof(EmpireInfoExtraDto.StrategicResourceAccessCount);
            bool luxury=req.PropertyName is "LuxuryAccess" or nameof(EmpireInfoExtraDto.LuxuryResourceAccessCount);
            if (strategic || luxury)
            {
                var value=strategic
                    ? DiplomacyNumbers.Read(info?.StrategicResourceAccessCountExact,info?.StrategicResourceAccessCount)
                    : DiplomacyNumbers.Read(info?.LuxuryResourceAccessCountExact,info?.LuxuryResourceAccessCount);
                string field=strategic?nameof(EmpireInfoExtraDto.StrategicResourceAccessCount):
                    nameof(EmpireInfoExtraDto.LuxuryResourceAccessCount);
                string label=strategic?"StrategicAccess":"LuxuryAccess";
                string data=$"E{view.Meta.EmpireIndex} T{view.Meta.Turn} frame {view.Meta.SandboxFrame} · EmpireInfo.{field}";
                string hint="Use view_panel(tab=\"economy\") for revealed resources, production and delivery.";
                return value.HasValue
                    ? Result($"{label}={value.Value.ToString("G29",CultureInfo.InvariantCulture)} · {data}. {hint}")
                    : Result($"ERROR [EmpirePreviewUnavailable]: {data} has no reading. {hint}","EmpirePreviewUnavailable");
            }
        }

        // Sub-properties are native pairs. Never send a caller-provided free-form
        // child or combine it with a display title, even for an owned settlement.
        if (req.SubPropertyName!=null && !catalog.Contains(req.PropertyName,req.SubPropertyName))
        {
            string prefix=catalog.Empire?"prop:":req.EntityGuid!.Value.ToString(CultureInfo.InvariantCulture)+":prop:";
            return Result("ERROR [UnknownPropertyName]: Select one of the displayed property pairs.\n"+
                string.Join("\n",catalog.Options().Select(x=>"- "+prefix+x)),EmpirePreviewChecks.UnknownPropertyNameStatus);
        }
        return null;
    }
}
