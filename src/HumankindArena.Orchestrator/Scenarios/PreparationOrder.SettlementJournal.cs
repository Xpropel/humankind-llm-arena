using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// All captures and receipts stay in the operator's disposable preparation.
// No identity, target, balance or receipt is added to any player's view.
internal sealed partial class PreparationOrder
{
    internal sealed partial class PreparedOffers
    {
        internal sealed record SettlementPair(SettlementStep Step,GameOverviewDto Frame,
            EmpireCompleteHumanView Actor,EmpireCompleteHumanView Peer);

        internal Task<SettlementPair?> SettlementInputAsync(PreparationOrder order,BridgeApiClient bridge,CancellationToken ct)
        {
            if (order.Tool!="surrender_terms")return Task.FromResult<SettlementPair?>(null);
            return Read();
            async Task<SettlementPair?> Read() => await CaptureSettlementAsync(order.ReadSettlement(count)??throw Disputed(),bridge,ct);
        }

        private async Task<SettlementPair> CaptureSettlementAsync(SettlementStep step,BridgeApiClient bridge,CancellationToken ct)
        {
            var (frame,group)=await PlayerFrameBatch.CaptureAsync(bridge,game.ReadTurn(),[step.Seat,step.Peer],ct,
                requireCompleteLivingViews:true);
            var pair=new SettlementPair(step,frame,group[step.Seat],group[step.Peer]);
            RequireSameSettlement(pair);
            ScenarioRunner.RequireBarrier(await bridge.GetTurnBarrierStatusAsync(ct),frame,
                Enumerable.Range(0,count).ToArray());
            PlayerViewBoundary.Check(pair.Actor,step.Seat,game.GameId,game.Turn);
            PlayerViewBoundary.Check(pair.Peer,step.Peer,game.GameId,game.Turn);
            return pair;
        }

        private void RequireSameSettlement(SettlementPair pair)
        {
            var f=pair.Frame;var s=pair.Step;
            if (f.CapturedAtUtc==default || !f.IsInGame || f.GameId!=game.GameId || f.LoadId!=game.LoadId ||
                f.SandboxFrame is not >=0 || f.Turn!=game.Turn || f.PluginVersion!=game.PluginVersion ||
                f.CurrentSandboxState!="SandboxState_TurnMain" || f.Session?.PreparationState!="Held" ||
                f.Session.PreparationTurn!=game.Turn || f.Session.PreparationId!=game.Session?.PreparationId ||
                !ExperimentFiles.ValidId(f.Session.PreparationId) || pair.Actor?.Meta?.EmpireIndex!=s.Seat ||
                pair.Peer?.Meta?.EmpireIndex!=s.Peer || pair.Actor.Meta.BridgeVersion!=f.PluginVersion ||
                pair.Peer.Meta.BridgeVersion!=f.PluginVersion || !DemandIdentity.ActiveList(pair.Actor.Meta) ||
                !PlayerFrameBatch.SameCapture(f,[s.Seat,s.Peer],[pair.Actor,pair.Peer]))throw Disputed();
        }

        private static string ScopeHash(string text) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        private string ReceiptScope(string run,string id) =>
            ScopeHash(string.Join("\n",game.GameId,game.LoadId,id,run,game.PluginVersion));

        // Project only quantities needed for this price check. The raw claim IDs,
        // private offers and signatures, grievance names and other partners stay out.
        private static object Snapshot(SettlementState state,SettlementPair pair)
        {
            var step=pair.Step;var s=state.Current;var p=s?.Price;
            var debtor=step.Seat==step.Loser ? pair.Actor : pair.Peer;
            var victor=step.Seat==step.Winner ? pair.Actor : pair.Peer;
            var active=TermsFor(debtor,step.Winner).SingleOrDefault() ?? TermsFor(victor,step.Loser).SingleOrDefault();
            return new
            {
                Frame=state.ActorFrame,pair.Frame.CapturedAtUtc,
                WinnerMoneyExact=state.Won,LoserMoneyExact=state.Lost,
                WarInitiator=state.War?.Initiator,WarStart=state.War?.Start,
                DraftDigest=s==null?null:ScopeHash(s.LoserId),
                LoserReviewDigest=s==null?null:ScopeHash(s.LoserReview),
                WinnerReviewDigest=s?.WinnerReview==null?null:ScopeHash(s.WinnerReview),
                Quote=p==null?null:new
                {
                    p.Claims,p.Reparations,p.IncludesReparations,p.Count,p.Unit,p.Cost,p.WarScore,p.ClaimsCost,
                    Items=(active?.DemandTerms??new()).Where(d=>d.Included).Select(d=>new{
                        d.NumberOfGrievances,d.MoneyPerGrievanceExact,d.WarCostPerGrievanceExact}).ToArray()
                }
            };
        }

        internal sealed class SettlementJournal : IDisposable
        {
            private readonly FileStream target;
            internal readonly SettlementCheck Check;
            internal readonly string Id,Run,Scope;
            private readonly object initial;
            internal SettlementJournal(string path,SettlementCheck check,string id,string run,string scope,object input)
            {
                Check=check;Scope=scope;Id=id;Run=run;initial=input;
                // Reserve before dispatch. An interrupted or rejected step cannot look complete.
                target=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            }
            internal bool Empty=>target.Length==0;
            internal void Seal(int turn,string release,int returnedFrame,object after)
            {
                if (!Empty)throw Disputed();
                var s=Check.Step;
                var receipt=new
                {
                    Schema=1,Scope,Turn=turn,Release=release,Check.Call,s.Seat,s.Peer,s.Op,s.Submit,s.Winner,s.Loser,
                    ExpectedClaimMoney=s.Claims,ExpectedReparations=s.Reparations,
                    ReviewDigest=Check.Review==null?null:ScopeHash(Check.Review),
                    Before=initial,ReturnedFrame=returnedFrame,After=after
                };
                JsonSerializer.Serialize(target,receipt);
                target.Flush(true);
            }
            public void Dispose()=>target.Dispose();
        }

        internal SettlementJournal ReserveSettlement(SettlementCheck check,SettlementPair pair,string folder,string id,int round)
        {
            RequireSameSettlement(pair);
            var run=new DirectoryInfo(folder);
            if (round<1 || check.Call!="operator-"+round.ToString(CultureInfo.InvariantCulture) ||
                !run.Exists || run.Parent?.Name!=id || id!=pair.Frame.Session.PreparationId ||
                pair.Step!=check.Step || ReadSettlementState(pair.Step,pair.Actor,pair.Peer)!=check.Before)
                throw Disputed();
            string path=Path.Combine(folder,"settlement-"+round.ToString("D4",CultureInfo.InvariantCulture)+".json");
            return new(path,check,id,run.Name,ReceiptScope(run.Name,id),Snapshot(check.Before,pair));
        }

        internal void RecordSettlement(SettlementJournal ledger,SettlementCheck check,SettlementPair pair,
            EmpireCompleteHumanView returned,GameActionCommandDto cmd,GameActionResultDto ticket)
        {
            RequireSameSettlement(pair);
            var s=check.Step;
            if (!ledger.Empty || ledger.Check!=check || pair.Step!=s || ledger.Id!=game.Session?.PreparationId ||
                ledger.Scope!=ReceiptScope(ledger.Run,ledger.Id) || !PlayerViewBoundary.SameFrameScope(pair.Actor,returned) ||
                returned.Meta.SandboxFrame<=check.Before.ActorFrame || returned.Meta.SandboxFrame>pair.Frame.SandboxFrame ||
                returned.Meta.BridgeVersion!=pair.Frame.PluginVersion || !PlayerViewBoundary.OwnNegotiations(returned) ||
                ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType || ticket.OrderResponse!="Valid" ||
                ticket.PostOrderResponse!="Valid")throw Disputed();
            var observed=Embassy(returned,s.Seat,s.Peer);var current=Embassy(pair.Actor,s.Seat,s.Peer);
            if (observed.DiplomaticState!=current.DiplomaticState || observed.IsAtWar!=current.IsAtWar ||
                observed.Conflict?.DemandSourcesRead!=true || returned.Economy?.MoneyStockExact!=pair.Actor.Economy?.MoneyStockExact ||
                !TermsFor(returned,s.Peer).Select(SurrenderBinding.Review)
                    .SequenceEqual(TermsFor(pair.Actor,s.Peer).Select(SurrenderBinding.Review)))throw Disputed();
            ConfirmSettlement(check,pair.Actor,pair.Peer,cmd,ticket);
            var after=ReadSettlementState(s,pair.Actor,pair.Peer);
            ledger.Seal(game.ReadTurn(),pair.Frame.PluginVersion,returned.Meta.SandboxFrame,Snapshot(after,pair));
        }
    }
}
