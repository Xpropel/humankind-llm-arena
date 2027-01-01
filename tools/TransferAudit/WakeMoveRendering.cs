using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Capture only compact comparison inputs during the existing action-view read.
    // No extra archive reads, retained views, exported names or new check rows.
    sealed record WakeMoveSource(int Sequence,string Battle,string ReadUnit,string MovedUnit,
        int Width,int Height,RetiredStamp Input,RetiredStamp Returned,string Title,string ShortLineSha);
    readonly List<WakeMoveSource> wakeMoveSources=[];

    static bool WakeMoveArgs(J tool,int count,out J args)
    {
        args=default;
        string json=tool.S("ArgumentsJson");
        if(json.Length is <2 or >4096)return false;
        try{args=Parse(json);}
        catch(JsonException){return false;}
        return DecisionKeys(args) && WholeObject(args,count);
    }

    // This is the simple non-localized major-versus-major renderer. Omit the
    // diagnostic when a fallback, translation or unrecognized command is needed.
    static string? WakeMoveShortLine(J view,J battle,int seat,int width,int height,string id)
    {
        int attacker=battle.I("AttackerEmpireIndex"),defender=battle.I("DefenderEmpireIndex");
        int peer=attacker==seat?defender:attacker;
        var dip=view.P("Diplomacy");
        int cell=battle.I("BattleTileIndex");
        if(attacker!=seat && defender!=seat || peer<0 || peer==seat || peer>=view.P("Meta").I("NumberOfMajorEmpires") ||
           cell<0 || cell>=(long)width*height || battle.I("BattleColumn")!=cell%width || battle.I("BattleRow")!=cell/width ||
           !HasRows(dip,"KnownMinorFactions") || dip.List("KnownMinorFactions").Any(x=>x.I("MinorEmpireIndex")==peer) ||
           dip.List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==peer).ToArray() is not [var other] ||
           battle.At("ViewerTurn.CanRetreatNow").ValueKind!=K.False)return null;
        string label=other.S("OtherEmpireName");
        if(label.Length is <1 or >96 || label!=label.Trim() || !char.IsAsciiLetterOrDigit(label[0]) ||
           label.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not (' ' or '-' or '_' or '.' or '\'')))return null;
        string Role(int e)=>e==seat?$"E{seat} (You)":$"E{peer} ({label})";
        string failure=battle.S(attacker==seat?"AttackerRetreatFailures":"DefenderRetreatFailures");
        if(failure.Length is <1 or >96 || !char.IsAsciiLetter(failure[0]) || !failure.All(char.IsAsciiLetterOrDigit))return null;
        string note=failure switch{
            "None"=>"",
            "Invalid"=>", RetreatLocked=\u0060Invalid\u0060 (retreat not permitted in current battle state/role)",
            _=>$", RetreatLocked=\u0060{failure}\u0060"};
        const string choices="\"move_unit\" | \"attack_unit\" | \"move_attack\" | \"swap_units\" | \"end_unit\" | \"end_round\"";
        return $"**[HARD LOCK | Active Battle]** \u0060battleId=\"{id}\"\u0060 @ ({cell%width},{cell/width}) "+
            $"(State=\u0060ContenderRound\u0060, Attacker={Role(attacker)} vs Defender={Role(defender)}{note})"+
            $" => Call \u0060battle_command(battleId=\"{id}\", action={choices})\u0060"+
            $" Open view_panel(tab=\"military\", targetId=\"battle:{id}\") for visible terrain, own units and phase orders."+
            " Choose one operation, then refresh.";
    }

    void RememberWakeMoveSource(ActionWitness w,J before,J after)
    {
        var cfg=m.P("RedactedConfig");
        int limit=cfg.I("TacticalWakeUpRounds");
        string id=w.Primary.S("ActionId"),battle=w.Parameters.S("battleGuid"),moved=w.Parameters.S("battleUnitGuid");
        if(live || preparation || m.S("Status") is not ("Paused" or "Completed") || !cfg.B("RequireManualBattles") ||
           limit is <3 or >40 || w.Phase<2 || w.Round!=limit-2 || w.Delivery!=null ||
           w.Kind!="battle_tactical" || w.Order!="OrderBattleMove" || w.Parameters.S("phase")!="ContenderRound" ||
           !PositiveId(battle) || !PositiveId(moved) || id=="" || w.Primary.I("OutcomeKind")!=1 ||
           !SuccessfulOrder(w.Primary) || w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionType")!=w.Kind ||
           tools.Where(x=>x.S("ToolCallId")==id).ToArray() is not [var command] ||
           tools.Where(x=>x.I("ProviderCallSequence")==command.I("ProviderCallSequence")).ToArray() is not [var panel,var last] ||
           !last.Equals(command) || panel.S("ToolName")!="view_panel" || !WakeMoveArgs(panel,2,out var q) ||
           q.S("tab")!="military" || q.S("targetId").Split(':') is not ["battle",var key,"unit",var unit,"moves"] ||
           key!=battle || !PositiveId(unit))return;

        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),turn=w.T,seat=w.Seat;
        int round=before.I("CurrentRound"),subturn=before.P("ViewerTurn").I("CurrentTurn");
        if(width<=0 || height<=0 || (long)width*height>int.MaxValue || round<0 || subturn<0 ||
           w.Parameters.S("round")!=round.ToString() || w.Parameters.S("battleTurn")!=subturn.ToString() ||
           !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
           CivicPanelClock(a,"") is not {} start || CivicPanelClock(b,"") is not {} end ||
           start.Frame>=end.Frame || !DecisionOrdered(start,end) || end.Frame!=w.Frame ||
           before.I("BattleColumn")!=after.I("BattleColumn") || before.I("BattleRow")!=after.I("BattleRow"))return;

        // CheckBattle has already resolved exactly one battle per page by GUID.
        // Other unrelated or paused battles do not identify the queried unit.
        bool Read(J view,J match,out J actor)
        {
            actor=default;
            var meta=view.P("Meta");var viewer=match.P("ViewerTurn");var report=match.P("Report");
            if(!DecisionKeys(meta) || meta.S("GameId")!=game || meta.S("LoadId")!=load ||
               meta.I("Turn")!=turn || meta.I("EmpireIndex")!=seat || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
               meta.S("BridgeVersion")!="0.6.20" || meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height ||
               meta.I("NumberOfMajorEmpires")!=a.I("NumberOfMajorEmpires") || meta.I("NumberOfMajorEmpires")<=seat ||
               DecisionUtc(meta,"CapturedAtUtc")==null || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               match.P("BattleGuid").Value()!=battle || match.P("IsFinished").ValueKind!=K.False ||
               match.I("AttackerEmpireIndex")!=before.I("AttackerEmpireIndex") || match.I("DefenderEmpireIndex")!=before.I("DefenderEmpireIndex") ||
               match.I("BattleTileIndex")!=before.I("BattleTileIndex") || match.I("CurrentRound")!=round ||
               match.I("EmpirePlayingIndex")!=seat || match.S("BattleState")!="ContenderRound" ||
               viewer.S("BattleState")!="ContenderRound" || viewer.I("CurrentTurn")!=subturn ||
               viewer.I("EmpireIndex")!=seat || !viewer.B("OwnContenderVerified") || !viewer.B("RequireManualBattles") ||
               !viewer.B("PlayerControlEnabled") || viewer.P("ForceAIControl").ValueKind!=K.False ||
               viewer.P("AutoDeploy").ValueKind!=K.False || !report.B("Available") ||
               report.List("Units").Where(x=>x.P("BattleUnitGuid").Value()==unit).ToArray() is not [var u] ||
               u.I("EmpireIndex")!=seat || !u.B("IsVisibleToViewer") || u.P("IsDead").ValueKind!=K.False ||
               u.P("IsUndeployed").ValueKind!=K.False || !PositiveId(u.P("UnitGuid").Value()) ||
               u.I("TileIndex")<0 || u.I("TileIndex")>=width*height ||
               u.I("Column")!=u.I("TileIndex")%width || u.I("Row")!=u.I("TileIndex")/width)return false;
            actor=u;return true;
        }
        if(!Read(w.Before,before,out var old) || !Read(w.After,after,out var now) ||
           !SameData(old.P("UnitGuid"),now.P("UnitGuid")) || !SameData(old.P("ArmyGuid"),now.P("ArmyGuid")) ||
           old.S("DefinitionName")=="" || old.S("DefinitionName")!=now.S("DefinitionName") ||
           moved!=unit && old.I("TileIndex")!=now.I("TileIndex") ||
           WakeMoveShortLine(w.After,after,seat,width,height,battle) is not {} line)return;
        string title=$"Battle {battle} | E{seat} T{turn} F{start.Frame} round {round} | own battleUnitId={unit} "+
            $"at ({old.I("Column")},{old.I("Row")}) | movement page 1/";
        wakeMoveSources.Add(new(command.I("ProviderCallSequence"),battle,unit,moved,width,height,start,end,title,Digest(line)));
    }

    static bool WakeMovePageText(WakeMoveSource source,J panel,string wire)
    {
        if(RebuildSuperseded(panel,wire,1,source.Input,source.Returned.Frame,"Mismatch") is not {RendererCrlf:false} ||
           wire.Length>65536)return false;
        // The signed digest covers every internal CRLF and path character.
        // Only the frame heading was replaced. No claim about a listed path.
        string body=wire[(wire.IndexOf('\n')+1)..];
        int lf=body.IndexOf('\n');
        if(lf<=source.Title.Length || !body.StartsWith(source.Title,StringComparison.Ordinal) ||
           !int.TryParse(body.AsSpan(source.Title.Length,lf-source.Title.Length),out int pages) ||
           pages<1 || body[..lf]!=source.Title+pages || (pages-1L)*8>=(long)source.Width*source.Height)return false;
        string[] lines=body[(lf+1)..].Split("\r\n",StringSplitOptions.None);
        int n=lines.Length-(pages>1?2:1);
        if(n is <1 or >8 || pages>1 && (n!=8 || lines[^2]!="More candidates with page=2."))return false;
        bool Point(string x)
        {
            if(x.Length<5 || x[0]!='(' || x[^1]!=')')return false;
            var xy=x[1..^1].Split(',');
            return xy.Length==2 && int.TryParse(xy[0],out int col) && int.TryParse(xy[1],out int row) &&
                col>=0 && col<source.Width && row>=0 && row<source.Height && x==$"({col},{row})";
        }
        var cells=new HashSet<string>(StringComparer.Ordinal);
        int confirmed=0;
        foreach(string row in lines.Take(n)){
            int gap=row.IndexOf(' ');
            if(gap<1 || !Point(row[..gap]) || !cells.Add(row[..gap]))return false;
            if(row[gap..]==" unconfirmed")continue;
            const string path=" move_unit | path ";
            if(!row.AsSpan(gap).StartsWith(path,StringComparison.Ordinal))return false;
            var steps=row[(gap+path.Length)..].Split(" → ",StringSplitOptions.None);
            if(steps[^1]!=row[..gap] || !steps.All(Point))return false;
            confirmed++;
        }
        return confirmed>0 && lines[^1]==$"Confirmed moves {confirmed}/{n} on this page. Never infer a blocker from an unconfirmed cell. "+
            $"Do not retry unconfirmed cells on this frame. Refresh battle:{source.Battle}:roster after changes. Read only. No order sent.";
    }

    static bool WakeMoveFooter(string tail,WakeMoveSource source,int t,int e,int response,int limit,bool expired)
    {
        if(response!=limit-1 || tail.Length is <1 or >4096)return false;
        int f=source.Returned.Frame;string id=source.Battle;
        string[] line=tail.Split('\n');
        string head=$"[T{t} E{e} reply response {response}/{limit}] 2 response(s) left including this one.";
        if(expired)head+=$" Tactical instructions from frames before T{t} E{e} F{f} have expired. Check current controls before acting.";
        return line.Length==9 && line[0]=="" && line[1]=="" &&
            line[2]==head+$" Your observed decisions at frame {f}: ActiveBattle {id}." && Digest(line[3])==source.ShortLineSha &&
            line[4]==$"Manual input for E{e} at T{t} F{f}. Instant resolution and AI delegation are disabled." &&
            line[5]==$"battleId={id}, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:{id}\"). "+
                "Use end_round to finish this phase. Your private notes do not close decisions or submit end_turn." &&
            line[6]=="" && line[7]==$"[RoundCapNotice:{response}/{limit}]" &&
            line[8]=="TURN INPUT NOTICE. 2 tool-calling rounds remain in this wake-up session. Answer only outstanding decisions."+
                " Review optional actions and their receipts now. Leave the final call for \u0060end_turn(summary=...)\u0060 or a required decision."+
                " The host will hold unresolved input and cannot choose for you.";
    }
}
