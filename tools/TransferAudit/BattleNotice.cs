using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The TurnToolHandler can prepend a live alert before an authenticated
    // tool body. Only detach a complete alert for the same participant and
    // the same stable battle. Text in the alert cannot satisfy a reply check.
    const string Notice="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** ";
    const string Detail="  - Telemetry: ";
    const string SimNotice="  - Simultaneous-Turn Notice. Battle state may change before your command arrives. If you receive `BattleClosed`, check your current military panel and any available report.";
    static string ActionBody(string body,J before,J after,int viewer,bool allowErrorPrefix=false)
    {
        var text=body.Replace("\r\n","\n");
        if(!text.StartsWith(Notice,StringComparison.Ordinal))return text;
        var lines=text.Split('\n');
        bool simLine=lines.Length>=5 && lines[2]==SimNotice && lines[3]=="";
        int replyIdx=simLine?4:3;
        if(!simLine && (lines.Length<4 || lines[2]!=""))return "";
        if(!lines[1].StartsWith(Detail,StringComparison.Ordinal) ||
            text.Split(Notice,StringSplitOptions.None).Length!=2 || text.Split(Detail,StringSplitOptions.None).Length!=2)return "";
        bool isSuccess=lines[replyIdx].StartsWith("SUCCESS: ",StringComparison.Ordinal) &&
            text.Split("SUCCESS: ",StringSplitOptions.None).Length==2;
        bool isErr=allowErrorPrefix && lines[replyIdx].StartsWith("ERROR [PlayerPathUnavailable] ",StringComparison.Ordinal) &&
            text.Split("ERROR [PlayerPathUnavailable] ",StringSplitOptions.None).Length==2 &&
            !text.Contains("SUCCESS: ",StringComparison.Ordinal);
        if(!isSuccess && !isErr)return "";
        string id=Match(lines[0],"battleId=\\\"([1-9]\\d*)\\\"");
        if(!PositiveId(id) || viewer<0)return "";
        bool CheckBattleView(J view,bool requirePresent){
            var meta=view.P("Meta");
            if(meta.I("EmpireIndex")!=viewer || meta.S("LoadId")=="" || meta.S("GameId")=="" ||
                meta.S("LoadId")!=before.P("Meta").S("LoadId") || meta.S("GameId")!=before.P("Meta").S("GameId") ||
                meta.I("Turn")!=before.P("Meta").I("Turn") || meta.I("Turn")<=0)return false;
            var match=view.P("Military").List("ActiveBattles").Where(q=>q.P("BattleGuid").Value()==id).ToArray();
            if(match.Length==0)return !requirePresent;
            if(match is not [var battle] || battle.P("IsFinished").ValueKind!=JsonValueKind.False ||
                !battle.At("ViewerTurn.OwnContenderVerified").Known() || !battle.P("ViewerTurn").B("OwnContenderVerified") ||
                battle.P("ViewerTurn").I("EmpireIndex")!=viewer || battle.At("ViewerTurn.BattleState").Value()!=battle.S("BattleState"))return false;
            int width=meta.I("WorldWidth"),tile=battle.I("BattleTileIndex");
            int left=battle.I("AttackerEmpireIndex"),right=battle.I("DefenderEmpireIndex"),round=battle.I("CurrentRound");
            string bState=battle.S("BattleState");
            bool allowedState=simLine ? bState is "ContenderRound" or "Confirmation" : bState=="ContenderRound";
            if(width<1 || tile<0 || tile>=(long)width*meta.I("WorldHeight") || left<0 || right<0 || left==right ||
                left!=viewer && right!=viewer || !allowedState || (bState=="ContenderRound" && round<0))return false;
            string location=$"`battleId=\"{id}\"` @ ({tile%width},{tile/width})";
            string state=$"State=`{bState}`, Attacker=E{left} ";
            string roundToken=bState=="Confirmation" && round<=0 ? "Round=`unknown/" : $"Round=`{round}/";
            return lines[0].StartsWith(Notice+location+" ("+state,StringComparison.Ordinal) &&
                lines[1].StartsWith(Detail+location+" | "+state,StringComparison.Ordinal) &&
                lines[1].Contains(roundToken,StringComparison.Ordinal) &&
                lines.Take(2).All(s=>s.Contains($" vs Defender=E{right} ",StringComparison.Ordinal) &&
                    s.Contains(left==viewer?$"Attacker=E{viewer} (You) vs":$"Defender=E{viewer} (You)",StringComparison.Ordinal));
        }
        if(!CheckBattleView(after,requirePresent:true) || !CheckBattleView(before,requirePresent:!simLine))return "";
        if(before.P("Meta").I("SandboxFrame")<0 || after.P("Meta").I("SandboxFrame")<=before.P("Meta").I("SandboxFrame"))return "";
        return string.Join('\n',lines.Skip(replyIdx));
    }

    static void NoticeControls(Action<bool,string> check)
    {
        J View(int frame,int round=8,int peer=0,bool verified=true)=>JsonSerializer.SerializeToElement(new{
            Meta=new{GameId="match",LoadId="game",EmpireIndex=2,Turn=94,WorldWidth=76,WorldHeight=45,SandboxFrame=frame},
            Military=new{ActiveBattles=new[]{new{BattleGuid=5064,BattleState="ContenderRound",CurrentRound=round,
                BattleTileIndex=1544,AttackerEmpireIndex=2,DefenderEmpireIndex=peer,IsFinished=false,
                ViewerTurn=new{OwnContenderVerified=verified,EmpireIndex=2,BattleState="ContenderRound"}}}}});
        const string cell="`battleId=\"5064\"` @ (24,20)";
        const string roles="State=`ContenderRound`, Attacker=E2 (You) vs Defender=E0 (target)";
        const string line="SUCCESS: Diplomatic action `StallForTime` with Empire #1.";
        const string original=Notice+cell+" ("+roles+")\n"+Detail+cell+" | "+roles+", Round=`8/12`, VisibleUnits=[]\n\n"+line;
        string Read(string s)=>ActionBody(s,View(307),View(310),2);
        check(Read(original)==line && Read(original.Replace("\n","\r\n"))==line && Read(line)==line,"12.separate-battle-and-diplomacy");
        check(Read(original.Replace("5064","5046"))=="" && Read(original.Replace("24,20","20,24"))=="" &&
            Read(original.Replace("E2","E1"))=="" && Read(original.Replace("8/12","7/12"))=="","12.alert-identity-and-clock");
        check(Read(original.Replace(Detail,"other"))=="" && Read(original.Replace("\n\n","\n"))=="" &&
            Read(original.Replace("[]",line))=="" && Read(original+"\n"+line)=="" &&
            !Read(original.Replace("[]","Demand#D999")).Contains("Demand#D999"),"12.alert-cannot-fill-receipt");
        check(ActionBody(original,View(307),View(310,7),2)=="" && ActionBody(original,View(307),View(310,peer:1),2)=="" &&
            ActionBody(original,View(307),View(310,verified:false),2)=="" && ActionBody(original,View(310),View(307),2)=="",
            "12.changed-battle-interval");
    }
}
