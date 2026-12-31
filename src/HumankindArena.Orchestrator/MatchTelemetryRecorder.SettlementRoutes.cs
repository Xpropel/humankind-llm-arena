using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Follow the seat's own accepted requests. A second pending ticket cannot cancel the first.
// The immutable action hash keeps simultaneous requests for the same army separate.
internal sealed partial class SettlementRoutes
{
    internal sealed record Origin(string Game,string Load,int Seat,int Turn,string Action,string Hash,ulong Army,int Target,bool City,
        int? ValidationFrame=null);
    internal sealed record Reading(Origin Order,int Turn,int? Frame,string State,int? CurrentTile,
        string? CauseAction=null,string? CauseHash=null);
    private readonly HashSet<Origin> active=new();
    private readonly Dictionary<Origin,Reading> last=new();

    internal int[] ObservedSeats(int turn) => active.Where(o=>o.Turn<turn).Select(o=>o.Seat).Distinct().ToArray();

    // Non-iterator: accepting an action must take effect even when the caller does not consume receipts.
    public IReadOnlyList<Reading> Accept(ActionAuditLine a,string game,string load)
    {
        if (a.Parameters==null || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
            a.EmpireIndex<0 || a.Turn<1 || !a.Succeeded || a.IsTimeout || a.PostOrderResponse!="Valid" ||
            string.IsNullOrWhiteSpace(a.ActionId) || a.Hash is not {Length:64} || !a.Hash.All(char.IsAsciiHexDigit) ||
            a.EngineFailureFlags is {Count:>0} || a.PostOrderResponseValue is not (null or 1) || a.ValidationFrame<0 ||
            !ulong.TryParse(a.Parameters.GetValueOrDefault("armyGuid"), NumberStyles.None,CultureInfo.InvariantCulture,out var army) ||
            army==0) return [];
        bool settle=a.ActionType=="goto_and_settle" && a.OrderType=="OrderGoToAndSettle";
        bool cancel=a.ActionType=="cancel_army_movement" && a.OrderType=="OrderCancelArmyMovement";
        bool move=a.ActionType=="move_army" && a.OrderType=="OrderGoTo";
        // A later direct outpost may replace a march without issuing another GoTo.
        // Keep the earlier order unverified. Only a different, explicitly selected tile is evidence here.
        int alternate=-1;
        bool direct=a.ActionType=="found_outpost" && a.OrderType=="OrderArmySettle" &&
            a.PostOrderResponseValue==1 && string.IsNullOrEmpty(a.FailureCode) &&
            bool.TryParse(a.Parameters.GetValueOrDefault("convertIntoCity"),out bool toCity) && !toCity &&
            int.TryParse(a.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out alternate);
        if (a.Outcome==OrderAudit.Applied && (cancel || move || settle || direct) && a.OrderResponse=="Valid")
        {
            var events=new List<Reading>();
            foreach (var older in active.Where(o=>o.Game==game && o.Load==load && o.Seat==a.EmpireIndex &&
                         o.Army==army && o.Turn<=a.Turn && o.Hash!=a.Hash).ToArray())
            {
                if (direct && (older.Target==alternate || older.Turn==a.Turn &&
                    !(a.ValidationFrame>older.ValidationFrame))) continue;
                if (older.Turn==a.Turn && a.ValidationFrame<older.ValidationFrame ||
                    last.TryGetValue(older,out var prev) &&
                    (prev.Turn>a.Turn || prev.Turn==a.Turn && a.ValidationFrame<prev.Frame)) continue;
                var reading=new Reading(older,a.Turn,a.ValidationFrame,cancel?"Cancelled":"Superseded",direct?alternate:null,
                    a.ActionId,a.Hash);
                active.Remove(older);
                campOpenings.Remove(older);
                last[older]=reading;
                events.Add(reading);
            }
            return events;
        }
        if (!settle || a.Outcome!=OrderAudit.Pending ||
            !int.TryParse(a.Parameters.GetValueOrDefault("tileIndex"), NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            !bool.TryParse(a.Parameters.GetValueOrDefault("convertIntoCity"),out bool city)) return [];
        var origin=new Origin(game,load,a.EmpireIndex,a.Turn,a.ActionId,a.Hash,army,tile,city,a.ValidationFrame);
        if (active.Add(origin))
        {
            last.Remove(origin);
            RememberPendingCamp(origin,a);
        }
        return [];
    }

    internal static Reading? Evaluate(Origin source,EmpireCompleteHumanView v)
    {
        var m=v?.Meta;
        if (m==null || m.GameId!=source.Game || m.LoadId!=source.Load || m.EmpireIndex!=source.Seat ||
            m.Turn<=source.Turn || m.SandboxFrame<0 || m.WorldWidth<=0 || m.WorldHeight<=0 ||
            source.Target<0 || source.Target>=(long)m.WorldWidth*m.WorldHeight) return null;
        Reading Read(string state,int? tile=null)=>new(source,m.Turn,m.SandboxFrame,state,tile);
        if (v!.UnavailableSections?.Count!=0 || v.Settlements==null || v.Military?.OwnArmies==null ||
            v.Settlements.Any(s=>s==null) || v.Military.OwnArmies.Any(a=>a==null)) return Read("Unknown");
        var own=v.Military.OwnArmies.Where(a=>a.ArmyGuid==source.Army).Take(2).ToArray();
        if (own.Length>1 || own.Length==1 && own[0].OwnerEmpireIndex!=source.Seat) return Read("Unknown");
        var army=own.SingleOrDefault();
        int? at=army?.TileIndex;
        if (at is <0 || at>=(long)m.WorldWidth*m.WorldHeight) return Read("Unknown");
        var sites=v.Settlements.Where(s=>s.TileIndex==source.Target).Take(2).ToArray();
        if (sites.Length>1) return Read("Unknown",at);
        if (sites.Length==1)
        {
            var s=sites[0];
            if (s.SettlementGuid==0 || v.Settlements.Count(other=>other.SettlementGuid==s.SettlementGuid)!=1 ||
                (source.City ? s.Status!="City" : s.Status is not ("Camp" or "BeingSettled" or "City"))) return Read("Unknown",at);
            return Read(s.Status=="BeingSettled"?"SettlementStarted":"SiteObserved",at);
        }
        if (army==null) return Read("Unknown");
        if (at==source.Target) return Read("ArrivedWithoutSite",at);
        if (army.OwnCondition?.HasGoToAction!=true || army.GoToDestinationTileIndex is not int dest ||
            dest<0 || dest>=(long)m.WorldWidth*m.WorldHeight) return Read("Unknown",at);
        return Read(dest==source.Target?"InTransit":"RouteChanged",at);
    }

    public IEnumerable<Reading> Advance(EmpireCompleteHumanView v)
    {
        foreach (var source in active.ToArray())
        {
            var next=Evaluate(source,v);
            if (next==null || last.TryGetValue(source,out var prev) && (prev.Turn>next.Turn ||
                prev.Turn==next.Turn && prev.Frame>=next.Frame)) continue;
            if (next.State is "RouteChanged" or "SiteObserved")
            {
                active.Remove(source);
                campOpenings.Remove(source);
            }
            last[source]=next;
            yield return next;
        }
    }

    public string Describe(EmpireCompleteHumanView v,int seat,int turn)
    {
        var m=v.Meta;
        if (seat!=m.EmpireIndex || turn!=m.Turn || m.WorldWidth<=0 || m.WorldHeight<=0 || m.SandboxFrame<0) return "";
        var lines=new List<string>();
        foreach (var record in last.Values.Where(r=>r.Order.Seat==seat && r.Order.Game==m.GameId &&
                     r.Order.Load==m.LoadId && (r.Turn==turn && (!r.Frame.HasValue || r.Frame<=m.SandboxFrame) ||
                     r.Turn==turn-1 && r.State is "Cancelled" or "Superseded"))
                     .OrderBy(r=>r.Order.Army).ThenBy(r=>r.Order.Turn).ThenBy(r=>r.Order.Target))
        {
            var o=record.Order;
            if(o.Target<0 || o.Target>=(long)m.WorldWidth*m.WorldHeight)continue;
            if (record.State is "Cancelled" or "Superseded")
            {
                string replacement=record.CurrentTile is int tile && tile>=0 && tile<(long)m.WorldWidth*m.WorldHeight
                    ? $" A separate order requested an outpost at ({tile%m.WorldWidth},{tile/m.WorldWidth}). Original site unconfirmed." : "";
                lines.Add($"T{o.Turn} army {o.Army}, requested ({o.Target%m.WorldWidth},{o.Target/m.WorldWidth}): "+
                    $"movement {record.State} on T{record.Turn}."+replacement);
                continue;
            }
            var display=record.State=="RouteChanged"?record:Evaluate(o,v);
            if (display==null)continue;
            string pos=display.Frame==m.SandboxFrame && display.CurrentTile is int i?$"({i%m.WorldWidth},{i/m.WorldWidth})":"unknown";
            lines.Add($"T{o.Turn} army {o.Army}, requested ({o.Target%m.WorldWidth},{o.Target/m.WorldWidth}), current {pos}: {display.State}."+
                ActiveSiteAdvice(v,display)+OwnSiteAdvice(v,record,display));
        }
        return lines.Count==0?"":"\n[Own settlement requests at F"+m.SandboxFrame+
            ". A route or arrival does not prove settlement. A site alone cannot establish which order created it.]\n"+string.Join("\n",lines);
    }

    // This is the present state of one owned site. Never credit an order or infer an upgrade.
    private string OwnSiteAdvice(EmpireCompleteHumanView v,Reading opening,Reading shown)
    {
        var m=v.Meta;
        var o=shown.Order;
        if(shown.State is not ("SettlementStarted" or "SiteObserved" or "ArrivedWithoutSite") || o.City || o.Seat<0 ||
           opening.State is not ("InTransit" or "ArrivedWithoutSite" or "SettlementStarted" or "SiteObserved") ||
           opening.Frame is not int f || f>m.SandboxFrame || opening.Turn!=m.Turn || shown.Frame!=m.SandboxFrame ||
           shown.CurrentTile!=o.Target || m is not {IsAlive:true,EmpireGuid:>0,SeatObservationSequence:>0,
               WorldSeed:null,BridgeVersion:"0.6.20"} || m.CapturedAtUtc==default ||
           v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles,ExploredTerritories:{} lands})return "";
        bool Overlaps(Origin x)=>x!=o && x.Seat==o.Seat && x.Game==o.Game && x.Load==o.Load &&
            (x.Army==o.Army || x.Target==o.Target);
        if(active.Any(Overlaps) || last.Values.Any(x=>x.Turn==m.Turn && Overlaps(x.Order)))return "";

        if(shown.State=="ArrivedWithoutSite")
            return active.Contains(o) && opening.State is ("InTransit" or "ArrivedWithoutSite")
                ? AttachedSiteAdvice(v,o) : "";

        int tile=o.Target,col=tile%m.WorldWidth,row=tile/m.WorldWidth;
        if(v.Settlements.Where(s=>s.TileIndex==tile || s.Column==col && s.Row==row).Take(2).ToArray() is not [var site] ||
           site.TileIndex!=tile || site.Column!=col || site.Row!=row || site.MainTerritoryIndex<0 ||
           site.Status is not ("BeingSettled" or "Camp") || site.CityFlags!="None" ||
           site.OriginalEmpireIndex!=-1 && site.OriginalEmpireIndex!=o.Seat ||
           site.FoundationTurn<o.Turn || site.FoundationTurn>m.Turn ||
           v.Settlements.Any(s=>s!=site && (s.MainTerritoryIndex==site.MainTerritoryIndex ||
               s.AttachedTerritoryIndices?.Contains(site.MainTerritoryIndex)!=false)))return "";
        if(lands.Any(t=>t==null) || lands.Where(t=>t.TerritoryIndex==site.MainTerritoryIndex ||
               t.SettlementGuid==site.SettlementGuid || t.SettlementCenterTileIndex==tile).Take(2).ToArray() is not [var land] ||
           land.TerritoryIndex!=site.MainTerritoryIndex || land.OwnerEmpireIndex!=o.Seat || land.Claimed!=true || land.IsOwnedByCity!=false ||
           land.SettlementGuid!=site.SettlementGuid || land.SettlementStatus!=site.Status || land.SettlementCenterTileIndex!=tile ||
           tiles.Any(h=>h==null) || tiles.Where(h=>h.TileIndex==tile || h.Column==col && h.Row==row).Take(2).ToArray() is not [var cell] ||
           cell.TileIndex!=tile || cell.Column!=col || cell.Row!=row || cell.TerritoryIndex!=land.TerritoryIndex ||
           cell.VisibilityState!="LiveVisible" || cell.VisibleDistrictGuid is not >0 || cell.VisibleArmyGuid!=o.Army ||
           tiles.Any(h=>h!=cell && h.VisibilityState=="LiveVisible" &&
               (h.VisibleArmyGuid==o.Army || h.VisibleDistrictGuid==cell.VisibleDistrictGuid)))return "";
        var a=HumankindArena.PlayerScope.FieldIdentity.Army(v,o.Army);
        if(a?.OwnCondition is not {OwnRosterVerified:true,HasGoToAction:false,CanFurtherGoToAction:false,IsLockedByBattle:false} ||
           a.IsLocked!=false || a.IsAutoExplore!=false || a.IsRetreating || a.GoToDestinationTurn!=null ||
           a.GoToDestinationTileIndex!=null || a.Column!=col || a.Row!=row || a.TerritoryIndex!=land.TerritoryIndex ||
           HumankindArena.PlayerScope.FormationRoster.Select(v,false,o.Army) is not {} roster || roster.Units.Length!=a.UnitsTotalCount ||
           v.Military.OwnArmies.Any(other=>other!=a && (other.Units==null ||
               other.Units.Any(u=>u?.UnitGuid is ulong id && roster.Units.Contains(id)))))return "";

        string status=site.Status=="BeingSettled"?"BeingSettled (camp in progress)":"Camp (outpost)";
        return $" Own {status}, cityId={site.SettlementGuid}, territory {land.TerritoryIndex}. "+
            $"Inspect view_panel(tab=\"cities\",targetId=\"{site.SettlementGuid}:overview\").";
    }

    // An administrative center can occupy the selected tile while the city
    // is centered elsewhere. Describe this reading without inferring its cause.
    private static string AttachedSiteAdvice(EmpireCompleteHumanView v,Origin o)
    {
        var m=v.Meta;
        int tile=o.Target,w=m.WorldWidth;
        if(m.IsReady!=false || m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           v.Map.ExploredHexTiles is not {} cells || cells.Any(h=>h==null) ||
           v.Map.ExploredTerritories is not {} lands || lands.Any(t=>t==null) ||
           v.Settlements.Any(s=>s.AttachedTerritoryIndices==null || s.Column==tile%w && s.Row==tile/w))return "";

        HexTileCompleteState? Visible(int pos)
        {
            if(pos<0 || pos>=(long)w*m.WorldHeight ||
               cells.Where(h=>h.TileIndex==pos || h.Column==pos%w && h.Row==pos/w).Take(2).ToArray()
                   is not [{VisibilityState:"LiveVisible",TerritoryIndex:>=0} cell] ||
               cell.TileIndex!=pos || cell.Column!=pos%w || cell.Row!=pos/w)return null;
            return cell;
        }
        TerritoryCompleteState? Holding(HexTileCompleteState cell)
        {
            if(lands.Where(t=>t.TerritoryIndex==cell.TerritoryIndex || t.AdminCenterTileIndex==cell.TileIndex)
                    .Take(2).ToArray() is not [{Claimed:true,IsOwnedByCity:true,SettlementStatus:"City",SettlementGuid:>0} land] ||
               land.OwnerEmpireIndex!=o.Seat || land.TerritoryIndex!=cell.TerritoryIndex ||
               land.AdminCenterTileIndex!=cell.TileIndex)return null;
            return land;
        }

        if(Visible(tile) is not {} here || here.VisibleArmyGuid!=o.Army ||
           cells.Any(h=>h!=here && h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==o.Army) ||
           HumankindArena.PlayerScope.FieldIdentity.Army(v,o.Army) is not {OwnCondition.OwnRosterVerified:true} army ||
           army.TileIndex!=tile || army.Column!=here.Column || army.Row!=here.Row || army.TerritoryIndex!=here.TerritoryIndex ||
           v.Military.OwnArmies.Any(x=>x!=army && (x.TileIndex==tile || x.Column==here.Column && x.Row==here.Row)) ||
           v.Military.VisibleForeignArmies?.Any(x=>x==null || x.ArmyGuid==o.Army)!=false ||
           Holding(here) is not {} area || lands.Any(t=>t.SettlementCenterTileIndex==tile) ||
           Visible(area.SettlementCenterTileIndex) is not {} center || center.TerritoryIndex==area.TerritoryIndex ||
           Holding(center) is not {} main || main.SettlementGuid!=area.SettlementGuid ||
           main.SettlementCenterTileIndex!=center.TileIndex)return "";

        bool Covers(SettlementCompleteState s,int t)=>s.MainTerritoryIndex==t || s.AttachedTerritoryIndices.Contains(t);
        if(v.Settlements.Where(s=>s.SettlementGuid==area.SettlementGuid || s.TileIndex==center.TileIndex ||
                s.Column==center.Column && s.Row==center.Row || Covers(s,area.TerritoryIndex) || Covers(s,main.TerritoryIndex))
                .Take(2).ToArray() is not [{Status:"City",CityFlags:"None"} city] ||
           city.SettlementGuid!=area.SettlementGuid || city.TileIndex!=center.TileIndex ||
           city.Column!=center.Column || city.Row!=center.Row || city.MainTerritoryIndex!=main.TerritoryIndex ||
           city.AttachedTerritoryIndices.Count(t=>t==area.TerritoryIndex)!=1 ||
           city.AttachedTerritoryIndices.Count(t=>t==main.TerritoryIndex)!=1)return "";
        return FormattableString.Invariant($" This tile is the administrative center of territory {area.TerritoryIndex}, attached to your city (cityId={city.SettlementGuid}).");
    }

    // A later view may change both sight and the set of resumable armies. Never reuse a previous selection.
    private static string ActiveSiteAdvice(EmpireCompleteHumanView v,Reading shown)
    {
        var m=v.Meta;
        var o=shown.Order;
        if(shown.State!="InTransit" || o.City || !m.IsAlive || m.WorldSeed.HasValue ||
           m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default || shown.Frame!=m.SandboxFrame ||
           HumankindArena.PlayerScope.FieldIdentity.Army(v,o.Army) is not {} army ||
           army.OwnCondition is not {OwnRosterVerified:true,HasGoToAction:true,IsLockedByBattle:false} ||
           army.IsAutoExplore!=false || army.IsLocked!=false || army.IsRetreating || army.GoToDestinationTileIndex!=o.Target ||
           army.TileIndex!=shown.CurrentTile || army.Column!=army.TileIndex%m.WorldWidth || army.Row!=army.TileIndex/m.WorldWidth ||
           HumankindArena.PlayerScope.FormationRoster.Select(v,false,o.Army) is not {} roster ||
           roster.Units.Length!=army.UnitsTotalCount ||
           v.Military.OwnArmies.Any(other=>other!=army && (other?.Units==null ||
               other.Units.Any(u=>u?.UnitGuid is ulong member && roster.Units.Contains(member)))) ||
           !HumankindArena.PlayerScope.RouteDisclosure.CurrentCell(v,army.TileIndex) ||
           HumankindArena.PlayerScope.FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid!=o.Army ||
           v.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==o.Army)!=1)return "";
        bool fog=v.Map.ExploredHexTiles.Where(h=>h.TileIndex==o.Target).Take(2).ToArray() is [var target] &&
            target.Column==o.Target%m.WorldWidth && target.Row==o.Target/m.WorldWidth && target.VisibilityState=="ExploredFogged";
        var group=HumankindArena.PlayerScope.ArmyReadinessOptions.Continuing(v);
        string resume=group==null ? " Check the military panel for current orders." :
            group.Any(candidate=>candidate.ArmyGuid==o.Army)
            ? $" Continuation listed at F{m.SandboxFrame}. Before continue_routes refresh view_panel(tab=\"military\") for the full current armyIds."
            : $" Continuation not listed at F{m.SandboxFrame}.";
        return (fog?" Target in fog. Current site conditions unknown.":"")+
            " Do not repeat this found_outpost order while active."+resume;
    }
}

public sealed partial class MatchTelemetryRecorder
{
    private readonly SettlementRoutes _routes=new();
    private string RouteObservationsPath=>Path.Combine(RunDirectory,"settlement_route_observations.jsonl");

    internal string SettlementProgress(EmpireCompleteHumanView view,int seat,int turn)
    {
        lock(_fileLock) return _routes.Describe(view,seat,turn);
    }

    // Reconstruct opening observations before each turn's actions. Never trust a state label
    // copied out of the sidecar. Neither the action chain nor the observation log is rewritten.
    private void RestoreRoutes()
    {
        if (!File.Exists(_actionAuditPath) || string.IsNullOrWhiteSpace(_manifest.LastLoadId) ||
            string.IsNullOrWhiteSpace(_manifest.GameId))return;
        if (!File.ReadLines(_actionAuditPath,Utf8NoBom).Any(raw=>raw.Contains("OrderGoToAndSettle",StringComparison.Ordinal))) return;
        var chain=ActionAuditGenesisHash;
        var orders=new List<ActionAuditLine>();
        foreach (string raw in File.ReadLines(_actionAuditPath,Utf8NoBom))
        {
            if (string.IsNullOrWhiteSpace(raw))continue;
            var a=JsonSerializer.Deserialize<ActionAuditLine>(raw,ReadJson);
            if(a==null || !string.Equals(a.PrevHash,chain,StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(a.Hash,ComputeCanonicalActionAuditHash(Utf8NoBom.GetBytes(raw),"Hash"),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Cannot resume settlement tracking from a broken action chain.");
            chain=a.Hash!;
            if (a.OrderType is "OrderGoToAndSettle" or "OrderCancelArmyMovement" or "OrderGoTo" or "OrderArmySettle") orders.Add(a);
        }
        string controls=Path.Combine(RunDirectory,"operator_control");
        if (orders.Count==0 || !Directory.Exists(controls))return;
        var byTurn=orders.ToLookup(a=>a.Turn);
        var turns=new SortedSet<int>(byTurn.Select(g=>g.Key));
        foreach(string path in Directory.EnumerateFiles(controls,"turn_*.json"))
        {
            string name=Path.GetFileNameWithoutExtension(path);
            if(name.Length>5 && int.TryParse(name.AsSpan(5),NumberStyles.None,CultureInfo.InvariantCulture,out int n) &&
                n>0 && name==$"turn_{n:D4}") turns.Add(n);
        }
        foreach (int turn in turns)
        {
            var tracked=_routes.ObservedSeats(turn);
            if (tracked.Length==0 && !byTurn.Contains(turn))continue;
            string control=Path.Combine(controls,$"turn_{turn:D4}.json");
            if (!File.Exists(control))continue;
            using var doc=JsonDocument.Parse(File.ReadAllBytes(control));
            var meta=doc.RootElement;
            if (!meta.TryGetProperty("GameId",out var game) || game.GetString()!=_manifest.GameId ||
                !meta.TryGetProperty("LoadId",out var load) || load.GetString()!=_manifest.LastLoadId ||
                !meta.TryGetProperty("RunId",out var id) || id.GetString()!=RunId ||
                !meta.TryGetProperty("Turn",out var number) || !number.TryGetInt32(out int t) || t!=turn ||
                !meta.TryGetProperty("SandboxFrame",out var frame) || !frame.TryGetInt32(out int f) || f<0 ||
                !meta.TryGetProperty("ArchiveSeatSha256",out var hashes) || hashes.ValueKind!=JsonValueKind.Array)continue;
            string? SeatHash(int seat)
            {
                var hits=hashes.EnumerateArray().Where(r=>r.ValueKind==JsonValueKind.Object &&
                    r.TryGetProperty("Seat",out var s) && s.TryGetInt32(out int index) && index==seat).Take(2).ToArray();
                return hits.Length==1 && hits[0].TryGetProperty("Sha256",out var digest) &&
                    digest.ValueKind==JsonValueKind.String && IsLowerOrUpperHex64(digest.GetString())?digest.GetString():null;
            }
            foreach(int seat in tracked)
            {
                if(SeatHash(seat) is not string expected)continue;
                var opening=ReadRouteOpening(turn,seat,f,expected);
                if(opening!=null) _routes.Advance(opening).ToArray();
            }
            foreach(var action in byTurn[turn])
                if (SeatHash(action.EmpireIndex)!=null) _routes.Accept(action,_manifest.GameId,_manifest.LastLoadId);
        }
    }

    private EmpireCompleteHumanView? ReadRouteOpening(int turn,int seat,int frame,string expected)
    {
        var path=Path.Combine(RunDirectory,"turns",$"turn_{turn:D4}",$"empire_{seat}","human_view.json.gz");
        if (!File.Exists(path))return null;
        using var file=File.OpenRead(path);
        using var gzip=new GZipStream(file,CompressionMode.Decompress);
        using var sha=SHA256.Create();
        using var hashed=new CryptoStream(gzip,sha,CryptoStreamMode.Read);
        var view=JsonSerializer.Deserialize<EmpireCompleteHumanView>(hashed);
        if (view?.Meta is not {} m || m.EmpireIndex!=seat || m.Turn!=turn || m.SandboxFrame!=frame ||
            m.GameId!=_manifest.GameId || m.LoadId!=_manifest.LastLoadId || hashed.ReadByte()!=-1 ||
            !string.Equals(Convert.ToHexString(sha.Hash!),expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Settlement history does not match the archived player opening.");
        return view;
    }
}
