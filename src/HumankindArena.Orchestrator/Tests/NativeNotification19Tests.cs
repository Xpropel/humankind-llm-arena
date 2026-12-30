using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void NativeNotification19Tests(Action<string,Action> Run)
    {
        RunNoticeNameTests(Run);
        Run("Fieldless UI descriptions stay separate from source turn and notification payload", () =>
        {
            var v=BuildBaseEra1View();
            v.Meta.EmpireIndex=0;
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.Turn=3;
            var n=new TurnNotificationDto
            {
                NotificationId=0,ViewerEmpireIndex=0,ObservedAtTurn=3,FirstSeenTurn=3,
                IsNewThisTurn=true,PayloadComplete=true,Status="None",Flags="None",Channel="Native",
                Category="NeolithicObjectives",DataType="NeolithicObjectivesNotificationData",
                StaticDescription="Visible line\nsecond line"
            };
            v.EventsAndNotifications.RecentNotifications=[n];
            string Render() => EnginePanelInspector.InspectPanel(v,"notifications",null);
            Assert(Render().Contains("Visible line second line") && Render().Contains("event turn unknown") &&
                V065Prompt(v).Contains("Visible line second line") &&
                n.Fields.Count==0 && n.Payload.Count==0 && !n.Turn.HasValue && n.TurnSource==null,
                "The static UI message became data or an invented turn.");
            n.Category="ConsulatAvailable";
            Assert(!Render().Contains("Visible line"),"A mismatched native type was accepted.");
            n.DataType="ConsulatAvailableNotificationData";
            n.StaticDescription="Consulate notice";
            Assert(Render().Contains("Consulate notice"),"The other native parameter-free message was lost.");
            n.ViewerEmpireIndex=1;
            Assert(!Render().Contains("Consulate notice"),"A different seat's notice was displayed.");
            n.ViewerEmpireIndex=0;
            n.Payload["other"]=0;
            Assert(!Render().Contains("Consulate notice"),"A nonempty payload passed a fieldless guard.");
            n.Payload.Clear();
            n.Turn=3;
            Assert(!Render().Contains("Consulate notice"),"Missing native origin was replaced by an observation.");
            n.Turn=null;
            foreach (string raw in new[]{"%Unresolved","{0}","<tag>","[arg]","text\0"})
            {
                n.StaticDescription=raw;
                Assert(!HumankindArena.PlayerScope.SocietyVisibility.BoundNotice(v.Meta,n),
                    "An unresolved or unsafe description was accepted.");
            }
            n.Category="BankrupcyStarted";
            n.DataType="BankrupcyStartedNotificationData";
            n.StaticDescription="Visible bank notice";
            Assert(Render().Contains("Visible bank notice"),"Native mapper default was dropped.");
            n.Flags="Obsolete";
            Assert(!Render().Contains("Visible bank notice"),"Obsolete message still rendered.");
            n.Flags="None";n.Status="Dismissed";
            Assert(!Render().Contains("Visible bank notice"),"Dismissed message still rendered.");
            n.Status="Read";
            foreach (string category in new[]{"TradeLeechStillOnGoing","DroppableChestUnlocked","MapInvalid","Unregistered"})
            {
                n.Category=category;
                n.DataType=category+"NotificationData";
                Assert(!Render().Contains("Visible bank notice"),"Unverified template reached the player.");
            }
            n.Category="ConsulatAvailable";n.DataType="ConsulatAvailableNotificationData";
            n.StaticDescription=null;
            Assert(Render().Contains("ConsulatAvailable") && !Render().Contains("Consulate notice"),
                "Missing optional UI text invalidated a previously valid notification.");
        });

        Run("19 notification category, title and priority come from the received notice", () =>
        {
            var v=BuildBaseEra1View();
            v.Meta.EmpireIndex=0;
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.Turn=356;
            TurnNotificationDto Notice(int id,int seat,string? channel,string? heading) => new()
            {
                NotificationId=id, ViewerEmpireIndex=seat, ObservedAtTurn=356, FirstSeenTurn=356,
                IsNewThisTurn=true, DataType="DiplomaticStateChangedNotificationData",
                Category="DiplomaticStateChanged", Priority="Low", Status="Unread",
                Channel=channel, Summary=heading
            };
            var own=Notice(1,0,"NativeGroup","Native heading");
            v.EventsAndNotifications.RecentNotifications=[own,Notice(2,1,"OtherGroup","Other seat heading")];
            var render=()=>EnginePanelInspector.InspectPanel(v,"notifications",null);
            var panel=render();
            Assert(panel.Contains("NativeGroup / DiplomaticStateChanged | Low |") &&
                panel.Contains("Native heading") && !panel.Contains("Other seat heading") &&
                !panel.Contains("DiplomacyAndWorldNews"),"Forged group, priority or foreign title.");
            own.Channel=null;
            own.Summary=null;
            panel=render();
            Assert(panel.Contains("DiplomaticStateChanged | Low |") && !panel.Contains("Native heading") &&
                !panel.Contains("DiplomacyAndWorldNews"),"Missing mapper silently rewrote the event.");
        });
    }
}
