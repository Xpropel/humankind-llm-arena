using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class ArmyCursorCommands
{
    internal static readonly string[] Choices = { "Move","Transfer","Ransack","StealTerritory","StealTrade",
        "WatchCity","ManipulateCity","DisruptDistrict","ExploitDistrict" };
    internal static string? Read(IDictionary<string,string> input,EmpireCompleteHumanView view,bool submit,
        out ArmyCursorSelection? result)
    {
        result=null;
        if(!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return "ERROR [CurrentCursor] A current player view is required.";
        try
        {
            var args=StrictInput.Parameters(input);
            string cursor=StrictInput.Text(args,"cursor");
            if (!Choices.Contains(cursor,StringComparer.Ordinal))
                throw new PlayerInputError("Choose one exact cursor name.");
            var required=new HashSet<string>(new[]{"armyId","units","x","y","cursor"},StringComparer.OrdinalIgnoreCase);
            if(cursor=="Transfer")required.Add("targetArmyId");
            if(submit)required.Add("acceptConditions");
            var allowed=new HashSet<string>(required,StringComparer.OrdinalIgnoreCase);
            allowed.Add("penultimate");
            allowed.Add("ranged");
            if(!required.IsSubsetOf(args.Keys) || !allowed.IsSupersetOf(args.Keys))
                throw new PlayerInputError("Check all cursor inputs. Only Transfer takes targetArmyId. Only a submission takes acceptConditions.");
            var a=FormationRoster.Select(view,false,StrictInput.Guid(args["armyId"],"armyId"));
            var selected=StrictInput.Identifiers(args["units"],"units");
            int x=StrictInput.NonNegative(args,"x"), y=StrictInput.NonNegative(args,"y");
            if(a==null || !ToolSessionContext.IsValidWorldCoord(x,y,view.Meta) ||
                (long)y*view.Meta.WorldWidth+x>int.MaxValue)
                throw new PlayerInputError("Choose an owned army and a current destination.");
            var receiver=cursor=="Transfer"
                ? FormationRoster.Select(view,false,StrictInput.Guid(args["targetArmyId"],"targetArmyId")) : null;
            int? optPenultimate=args.ContainsKey("penultimate") ? StrictInput.Integer(args,"penultimate") : (int?)null;
            bool? optRanged=args.ContainsKey("ranged") ? StrictInput.Flag(args,"ranged") : (bool?)null;
            // MR-06b: pass nullable penultimate/ranged straight through to PlayerScope (ArmyCursorScope/ArmyCursorWire)
            // and Bridge wire boundary, which accepts omitted/null or explicit -1/false.
            var selection=new ArmyCursorSelection {
                Source=a,Receiver=receiver,SelectedUnits=selected,Target=y*view.Meta.WorldWidth+x,Cursor=cursor,
                Penultimate=optPenultimate,Ranged=optRanged
            };
            // Explain only this seat's submitted inputs and already observed cells.
            // The same refusal covers an unknown or foreign formation.
            if (!view.Meta.IsAlive || view.UnavailableSections?.Count!=0 || view.Map?.HexTilesIncluded!=true ||
                view.Map.ExploredHexTiles==null || view.Map.ExploredHexTiles.Any(h=>h==null))
                throw new PlayerInputError("Refresh the current player map and roster before using an army cursor. " +
                    (cursor=="Move" ? "Move requires a proper subset. Only whole-army movement uses move_army with explicit maxTurns. " : "") +
                    "No order sent.");
            if (optRanged.HasValue && optRanged.Value!=false)
                throw new PlayerInputError("This movement cursor needs ranged=false. No order sent.");
            if (optPenultimate.HasValue && optPenultimate.Value<-1)
                throw new PlayerInputError("Choose penultimate=-1 (auto) or a live-visible hex adjacent to the destination. No order sent.");
            if (selected.Any(id=>!a.Units.Contains(id)))
                throw new PlayerInputError("Select distinct current members of this army. Refresh its roster. No order sent.");
            bool Live(int tile)=>FieldIdentity.Visible(view,tile)!=null &&
                view.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)==1;
            if (FieldIdentity.Army(view,a.Formation)?.UnitsTotalCount!=a.Units.Length)
                throw new PlayerInputError("Refresh the unconfirmed roster. "+
                    (cursor=="Move" ? "Move requires a proper subset. Only whole-army movement uses move_army with explicit maxTurns. " : "")+
                    "No order sent.");
            if (!Live(a.Tile))
                throw new PlayerInputError("Refresh the army position on your current map. No order sent.");
            if (cursor=="Move" && selected.Length==a.Units.Length)
                throw new PlayerInputError("Move on this cursor requires a proper subset of units. You selected the entire army. " +
                    $"Check an existing GoTo in view_panel(tab=\"military\"). For a new whole-army order use move_army with armyId={a.Formation}, x={x}, y={y} and an explicit maxTurns. " +
                    "map_route can show known terrain outside sight, without a path verdict. No order sent.");
            if (cursor!="Move" && cursor!="Transfer" && selected.Length!=a.Units.Length)
                throw new PlayerInputError($"{cursor} requires the full current roster. Selected {selected.Length} of {a.Units.Length}. " +
                    $"Check military targetId={a.Formation}. No order sent.");
            if (selection.Target==a.Tile)
                throw new PlayerInputError($"Army {a.Formation} already occupies ({x},{y}). {cursor} here requires a different destination. " +
                    (cursor=="StealTerritory" ? "steal_target/actions:army reports territory eligibility only. "+
                        TerritoryActionAdvice.ForArmy(view,a.Formation,view.Meta.SandboxFrame)+AnnexPreview(view,a)+" " : "")+
                    "No order sent.");
            if (selection.Target is not int target || !Live(target))
                throw new PlayerInputError((cursor=="Move" ? "Your selection is a proper subset. " : "")+
                    $"{cursor} requires live sight at ({x},{y}). Choose a currently visible destination. No path verdict or order.");
            if (!ArmyCursorScope.ValidPenultimate(view,target,optPenultimate))
                throw new PlayerInputError($"penultimate={optPenultimate} must be -1 (auto) or a live-visible hex adjacent to ({x},{y}). No order sent.");
            if (cursor=="Transfer" && (receiver==null || receiver.Formation==a.Formation || receiver.Tile!=target))
                throw new PlayerInputError("Transfer requires a different current army of yours at the selected destination. No order sent.");
            if(!selection.Bound(view) || !Shape(selection))
                throw new PlayerInputError("Refresh this army and any selected receiving roster. The cursor binding is incomplete. No order sent.");
            if(submit && !StrictInput.Text(args,"acceptConditions").Split('|').All(FormationButtonChecks.Identifier))
                throw new PlayerInputError("Copy the current condition labels from army_cursor_preview.");
            result=selection;
            return null;
        }
        catch(PlayerInputError issue) { return "ERROR [CursorSelection] "+issue.Message; }
    }

    private static string AnnexPreview(EmpireCompleteHumanView view,FormationSelection source)
    {
        if (view.EraAndCulture?.AffinityTargets?.Ability!=AffinityChoices.Expansionist || !AffinityChoices.Scoped(view) ||
            view.EraAndCulture.AffinityTargets.Targets.SingleOrDefault(x=>x.TargetId==source.Formation)?.Annexing!=false ||
            view.Map?.ExploredTerritories==null || FieldIdentity.Visible(view,source.Tile)?.Neighbors is not {} edges)return "";
        foreach(var edge in edges)
        {
            if(edge==null || edge.TileIndex==source.Tile || FieldIdentity.Visible(view,edge.TileIndex) is not {} hex)continue;
            var areas=view.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==hex.TerritoryIndex).Take(2).ToArray();
            if(areas is [var area] && AffinityChoices.VisibleCenter(view,area,hex))
                return " Check use_affinity availability; otherwise select a live-visible adjacent foreign district or outpost hex. Preview that choice to check eligibility.";
        }
        return "";
    }

    private static bool Shape(ArmyCursorSelection q) =>
        (!q.Ranged.HasValue || q.Ranged==false) && (!q.Penultimate.HasValue || q.Penultimate>=-1) &&
        Choices.Contains(q.Cursor,StringComparer.Ordinal) &&
        (q.Cursor=="Transfer")== (q.Receiver!=null) && (q.Cursor=="Transfer" ||
        (q.Cursor=="Move" ? q.SelectedUnits.Length<q.Source.Units.Length : q.SelectedUnits.Length==q.Source.Units.Length));

    internal static (string? Error,GameActionCommandDto? Cmd) Order(string id,Dictionary<string,string> args,
        EmpireCompleteHumanView view)
    {
        string? error=Read(args,view,true,out var q);
        if(error!=null || q==null)return (error,null);
        static string Num<T>(T value) where T : struct,IFormattable => value.ToString(null,CultureInfo.InvariantCulture);
        static string Csv(ulong[] units)=>string.Join(",",units.Select(n=>Num(n)));
        var p=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            ["armyGuid"]=Num(q.Source.Formation),["expectedOrigin"]=Num(q.Source.Tile),
            ["fromFrame"]=Num(q.Source.FromFrame),["observedRoster"]=Csv(q.Source.Units),
            ["cursor"]=q.Cursor,["unitGuids"]=Csv(q.SelectedUnits),["tileIndex"]=Num(q.Target!.Value),
            ["acceptConditions"]=StrictInput.Text(StrictInput.Parameters(args),"acceptConditions")
        };
        if (q.Penultimate is int wirePen) p["penultimate"] = Num(wirePen);
        if (q.Ranged is bool wireRng) p["ranged"] = wireRng ? "true" : "false";
        if(q.Receiver is {} other)
        {
            p["targetArmyGuid"]=Num(other.Formation);
            p["targetRoster"]=Csv(other.Units);
        }
        return (null,new GameActionCommandDto{ActionId=id,ActionType="army_cursor_order",Parameters=p});
    }

    internal static ArmyCursorSelection? Bound(GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        try
        {
            var m=view.Meta;
            var q=ArmyCursorWire.Read(cmd.Parameters,m.EmpireIndex,m.GameId,m.LoadId,m.Turn,out _);
            return q.Bound(view) && Shape(q) ? q : null;
        }
        catch(PlayerInputError ex)
        {
            Console.Error.WriteLine($"[ArmyCursorCommands] Rejected cursor binding: {ex.Message}");
            return null;
        }
    }

    internal static string? Describe(EmpireCompleteHumanView view,ArmyCursorSelection q,ArmyCursorAnswer? answer)
    {
        if(answer==null || !answer.InScope(q,view) || !Shape(q) ||
            answer.ActionAtPosition!=q.Cursor && answer.ActionAtPosition is not ("ActionFailed" or "None"))return null;
        static string Names(EngineFlags f)=>f.Names.Length==0?"None":string.Join("|",f.Names);
        string conditions=Names(answer.Conditions.Single());
        var sb=new StringBuilder($"World cursor for army {q.Source.Formation} from tile {q.Source.Tile} to {q.Target} · frame {answer.Frame}\n");
        sb.AppendLine($"Selected units {string.Join(",",q.SelectedUnits)} · cursor {q.Cursor} · native mask {answer.ForcedAction}");
        sb.AppendLine($"ActionAtPosition={answer.ActionAtPosition} · path={answer.PathResult} · steps={answer.Steps.Count}");
        foreach(var f in answer.PathFailures.Concat(answer.ArmyFailures).Concat(answer.Conditions))
            sb.AppendLine($"{f.EnumType}={Names(f)} ({f.MaskHex})");
        if (answer.Steps.Count>0)sb.AppendLine(MovementPreviewText.Guidance);
        foreach(var step in answer.Steps)
        {
            int tile=step.Tile!.Value;
            var cost=MovementPreviewText.CursorStep(answer,step);
            sb.AppendLine($"- T{step.TurnIndex} ({tile%view.Meta.WorldWidth},{tile/view.Meta.WorldWidth}) · {cost} · {step.Transition}");
        }
        sb.AppendLine("Preview only. No order posted.");
        if(answer.PathResult=="Success" && answer.ActionAtPosition==q.Cursor &&
            answer.PathFailures.Concat(answer.ArmyFailures).All(f=>f.Names.Length==0))
        {
            if(answer.Conditions[0].Names.Contains("NeedToDeclareWar"))
                sb.Append("A separate diplomatic decision is required.");
            else if(q.Cursor is "Move" or "Transfer" && answer.Steps.Count<=1)
                sb.Append($"This route is a single step. Use army_transfer for a direct {(q.Cursor=="Move"?"split":"merge")}. The game must validate the order.");
            else sb.Append($"To request the combined order use army_cursor_order with the same inputs and acceptConditions=\"{conditions}\". The engine will check again.");
        }
        return sb.ToString();
    }
}
