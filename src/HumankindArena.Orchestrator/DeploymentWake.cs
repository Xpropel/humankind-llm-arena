using System.Globalization;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// One coordinator per turn. A compact scan may request a full inspection, never an order.
// Previously offered cells remain seen even if their list shrinks, disappears or changes order.
internal sealed class DeploymentWake
{
    internal readonly record struct Cycle(string Game,string Load,int Turn,int Seat,ulong Battle,int BattleTurn,int Round);
    internal sealed record Area(Cycle Key,int Frame,long Observation,DateTimeOffset Time,int[] Tiles);

    internal static Area[] Read(EmpireCompleteHumanView v)
    {
        if (v.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,
                WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.Military?.ActiveBattles is not {Count:>0} battles ||
            v.Map?.ExploredHexTiles==null)return [];
        var result=new List<Area>();
        int seat=m.EmpireIndex;
        foreach (var b in battles)
        {
            if (b?.BattleState!=BattlePhase.StateDeployment || !TacticalRules.IsOurPhase(b,seat) ||
                b.ViewerTurn is not {AutoDeploy:false,RequireManualBattles:true,VisibleArenaTiles:not null} t ||
                b.NativeBattleIndex.HasValue || b.ViewerBattleSlot is not int slot || slot<0 || slot>=battles.Count ||
                !ReferenceEquals(battles[slot],b) || !ReferenceEquals(TacticalRules.Find(v,b.BattleGuid),b) ||
                !DeploymentEndChecks.OwnParticipant(b,seat) || !BattleCellVisibility.Current(b,seat) ||
                b.Report?.Warnings is not {Count:0} || b.Report.Units is not {Count:>0} rows ||
                rows.Any(u=>u==null) || b.BattleUnits==null || b.BattleUnits.Any(u=>u==null))continue;
            var actors=rows.Where(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Move)).ToArray();
            if (actors.Length==0 || actors.Any(u=>u.UnitGuid==0 || u.TileIndex>=(long)m.WorldWidth*m.WorldHeight ||
                u.Column!=u.TileIndex%m.WorldWidth || u.Row!=u.TileIndex/m.WorldWidth ||
                rows.Count(r=>r.BattleUnitGuid==u.BattleUnitGuid || r.UnitGuid==u.UnitGuid)!=1 ||
                TacticalRules.UnitAt(b,u.TileIndex)!=u))continue;

            var tiles=t.ViewerDeploymentTiles;
            if (tiles!=null && (tiles.Count>b.ArenaSize || tiles.Distinct().Count()!=tiles.Count ||
                tiles.Any(tile=>!DeploymentMenu.Visible(v,b,tile))))continue;
            bool Candidate(int tile)
            {
                var actor=actors.FirstOrDefault(u=>u.TileIndex!=tile);
                if (actor==null)return false;
                if (!v.Map.HexTilesIncluded)return true;
                var target=TacticalRules.UnitAt(b,tile);
                if (target!=null && !actors.Contains(target))return false;
                string op=target==null ? TacticalRules.Move : TacticalRules.Swap;
                return TacticalRules.Select(v,b.BattleGuid,actor.BattleUnitGuid,tile,op)!=null;
            }
            var key=new Cycle(m.GameId,m.LoadId,m.Turn,seat,b.BattleGuid,t.CurrentTurn,b.CurrentRound!.Value);
            result.Add(new(key,m.SandboxFrame,m.SeatObservationSequence.Value,m.CapturedAtUtc,
                tiles?.Where(Candidate).Order().ToArray() ?? []));
        }
        return result.ToArray();
    }

    // Track opportunities in the player view behind a successfully returned menu. The menu
    // identifies the battle and actions, not individual coordinates. Nothing is persisted.
    internal sealed class Batch
    {
        internal readonly List<Area> Shown=[];
        internal Area[] Latest=[];
        private bool started;

        internal void Observe(EmpireCompleteHumanView v,DynamicToolPaletteSnapshot menu,LlmCallAuditRecord call,
            bool complete,CancellationToken ct)
        {
            Latest=[];
            if (ct.IsCancellationRequested || !complete || !v.Map.HexTilesIncluded ||
                call is not {Succeeded:true,ParseSucceeded:true,WireMatches:true,HttpStatusCode:200,
                    PhaseKind:"WakeUp",SubPhaseIndex:>1,Round:>0} || call.SubPhase!=call.SubPhaseIndex ||
                call.OutputCapExceeded==true || call.EmpireIndex!=v.Meta.EmpireIndex || call.Turn!=v.Meta.Turn ||
                call.Round!=1 && !started)return;
            if (call.Round==1)started=true;
            if (!v.Military.ActiveBattles.Any(b=>b?.BattleState==BattlePhase.StateDeployment))return;
            const string name="battle_command";
            int i=menu.ActiveToolNames.IndexOf(name);
            if (i<0 || i>=menu.OpenAiTools.Count || menu.ActiveToolNames.LastIndexOf(name)!=i ||
                !call.ActiveTools.SequenceEqual(menu.ActiveToolNames) ||
                menu.OpenAiTools[i] is not JsonObject tool || tool["function"] is not JsonObject fn ||
                fn["name"]?.ToString()!=name || fn["parameters"] is not JsonObject schema ||
                schema["properties"] is not JsonObject fields || fields["battleId"] is not JsonObject battle ||
                battle["enum"] is not JsonArray ids || fields["action"] is not JsonObject action ||
                action["enum"] is not JsonArray actions || action["description"] is not JsonValue label ||
                !label.TryGetValue<string>(out var description) || string.IsNullOrEmpty(description))return;

            bool Offered(Area area)
            {
                string id=area.Key.Battle.ToString(CultureInfo.InvariantCulture);
                if (ids.Count(n=>n?.ToString()==id)!=1 || TacticalRules.Find(v,area.Key.Battle) is not {} b)return false;
                var listed=DeploymentMenu.For(v,b,area.Key.Seat).AllowedBattleCommands;
                return listed.Contains(TacticalRules.EndPlacement) &&
                    (area.Tiles.Length==0 || listed.Contains(TacticalRules.Move)) &&
                    listed.All(a=>actions.Any(n=>n?.ToString()==a)) &&
                    description.Contains(". "+id+" "+string.Join("/",listed)+".",StringComparison.Ordinal);
            }
            Latest=Read(v).Where(Offered).ToArray();
            Shown.AddRange(Latest);
        }
    }

    private readonly Dictionary<Cycle,HashSet<int>> seen=[];
    private readonly Dictionary<int,Area[]> recent=[];

    // Called after all seat tasks have finished, only for sessions which actually started.
    internal void Commit(int seat,Batch batch)
    {
        recent[seat]=batch.Latest.Where(a=>a.Key.Seat==seat).ToArray();
        foreach (var area in batch.Shown)
        {
            if (area.Key.Seat!=seat)continue;
            if (!seen.TryGetValue(area.Key,out var prior))seen.Add(area.Key,prior=[]);
            prior.UnionWith(area.Tiles);
        }
    }

    internal bool Changed(int seat,ReplyFrame.Signal current,ArenaMatchRunner.WakeUpWaveKind kind)
    {
        if (kind!=ArenaMatchRunner.WakeUpWaveKind.Tactical || !current.HasActionableBattlePhase ||
            !current.OwnTacticalPhase || !current.HardLock || current.Categories is not ["ActiveBattle"] ||
            current.HasNonBattleMandatory || !recent.TryGetValue(seat,out var previous))return false;
        return current.Deployments.Any(a=>a.Key.Seat==seat && a.Tiles.Length>0 &&
            previous.Any(p=>p.Key==a.Key && a.Frame>=p.Frame && a.Observation>p.Observation && a.Time>p.Time) &&
            seen.TryGetValue(a.Key,out var old) && a.Tiles.Any(tile=>!old.Contains(tile)));
    }
}
