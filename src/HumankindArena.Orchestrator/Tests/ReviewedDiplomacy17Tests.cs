using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunReviewedDiplomacy17Tests(Action<string,Action> Run)
    {
        RunTradeCategory19Tests(Run);
        Run("Market visibility follows the supplied native mask, independent of order legality",()=>
        {
            ulong high=1UL<<53;
            Assert(!TradeBinding.VisibleInMarket(0,null),"Missing market metadata exposed cached offers.");
            Assert(!TradeBinding.VisibleInMarket(high|1,high|2),"A hidden partner exposed old prices.");
            Assert(TradeBinding.VisibleInMarket(1,high|2) && TradeBinding.VisibleInMarket(high,0),
                "A different rule disabled a visible offer.");
            Assert(!TradeBinding.MatchesReview(null!,new Dictionary<string,string>(),"expired"),
                "A vanished partner accepted a previous review.");
        });
        Run("A default self slot cannot shadow the real E0 partner during a license reduction",()=>
        {
            (int Peer,int? Quantity)[] rows=[(0,13),default,(2,3),(3,2)];
            bool Partner(int i,int j,out (int Peer,int? Quantity) row)=>
                TradeBinding.TryPartner(rows,i,j,x=>x.Peer,out row);
            Assert(Partner(1,0,out var e0) && e0.Quantity==13 &&
                Partner(1,2,out var e2) && e2.Quantity==3,"The unfilled self slot broke another empire's trade.");
            Assert(!Partner(1,1,out _) && !Partner(-1,2,out _) && !Partner(1,4,out _),"Invalid identity.");
            rows[0]=(2,99);rows[3]=(0,13);
            Assert(!Partner(1,0,out _) && !Partner(1,3,out _),"An out-of-slot partner replaced the selected one.");
        });
        Run("A buy-all review expires when its visible category changes without a change in upkeep",()=>
        {
            static TradedResourceOfferDto Offer(string name,bool strategic=false)=>new()
            {
                ResourceName=name,ResourceType=name,IsStrategic=strategic,
                AvailableCount=1,AffordableCount=1,MoneyCost=0,MoneyCostExact=0,
                IncreaseTradeFailures="None",DecreaseTradeFailures="None"
            };
            var shown=new TradePartnerStateDto{Offers={Offer("Luxury01"),Offer("Luxury02")},BuyAllLuxuriesUpkeepExact=0};
            var live=new TradePartnerStateDto{Offers={Offer("Luxury02"),Offer("Luxury01")},BuyAllLuxuriesUpkeepExact=0};
            var p=new Dictionary<string,string>{{"otherEmpireIndex","2"},{"buyAllCategory","Luxury"}};
            string review=TradeBinding.Review(shown,p);
            bool Current()=>TradeBinding.MatchesReview(live,p,review);
            Assert(Current(),"A harmless reorder invalidated the review.");
            live.Offers.Add(Offer("Strategic01",true));
            Assert(Current(),"A different category changed this order.");
            live.Offers.Add(Offer("Luxury03"));
            Assert(!Current(),"A newly available luxury was silently added.");
            live.Offers.RemoveAt(3);live.Offers.RemoveAt(1);
            Assert(!Current(),"A missing luxury was silently removed.");
            live.Offers.Clear();
            Assert(!Current() && !TradeBinding.MatchesReview(live,p,""),"An empty category matched a review.");
        });

        Run("An individual license review follows its selected resource, price and counterpart",()=>
        {
            var offer=new TradedResourceOfferDto{ResourceType="Luxury01",MoneyCostExact=20000.001m,MoneyCost=20000};
            var live=new TradePartnerStateDto{Offers={offer}};
            var args=new Dictionary<string,string>{{"otherEmpireIndex","2"},{"resourceType","Luxury01"},{"count","2"}};
            var review=TradeBinding.Review(live,args);
            bool Current()=>TradeBinding.MatchesReview(live,args,review);
            live.Offers.Add(new(){ResourceType="Luxury02"});
            Assert(Current(),"Another listing invalidated an isolated resource order.");
            offer.MoneyCostExact=20000.002m;
            Assert(!Current(),"The old price survived an exact amount change.");
            offer.MoneyCostExact=20000.001m;args["otherEmpireIndex"]="1";
            Assert(!Current(),"A different partner received the selected license.");
            args["otherEmpireIndex"]="2";args["count"]="3";
            Assert(!Current(),"A larger count used the old quote.");
        });

        Run("A same-price minor treaty cannot replace a different charter or use an unreadable group",()=>
        {
            static MinorFactionRelationDto Row(params string[] active)=>new()
            {
                MinorEmpireIndex=4,EnactedTreatiesKnown=true,EnactedTreatiesCount=active.Length,
                EnactedTreaties=active.ToList(),EnactTreatyCostsExact={131m},
                PatronageGroups={new(){Level=0,Treaties={"OpenContact"}},
                    new(){Level=1,Treaties={"TradingCharter","MercenaryCharter","OtherCharter"}}}
            };
            var shown=Row("TradingCharter");
            var live=Row("OpenContact","TradingCharter");
            const string name="MercenaryCharter";
            string reviewed=shown.ReplacedBy(name);
            bool Current()=>shown.SameReplacement(live,name,reviewed);
            Assert(Current(),"An unrelated treaty changed the reviewed replacement.");
            live=Row("OtherCharter");
            Assert(shown.TreatyInfluenceCostExact(0)==live.TreatyInfluenceCostExact(0) && !Current(),
                "A different same-price replacement passed.");
            live=Row("TradingCharter","OtherCharter");
            Assert(!Current(),"An ambiguous replacement passed.");
            live=Row("TradingCharter");live.PatronageGroups.Clear();
            Assert(!Current(),"The old group was used when live membership was missing.");
            live=Row("TradingCharter");live.EnactedTreatiesKnown=false;
            Assert(!Current(),"Missing active treaty state was treated as verified.");
            live=Row("TradingCharter");live.MinorEmpireIndex=7;
            Assert(!Current(),"Another minor reused the reviewed charter.");
            shown=Row();live=Row();reviewed="";
            Assert(Current(),"An observed empty group was treated as unknown.");
            live=Row("TradingCharter");
            Assert(!Current(),"An unexpected replacement was accepted.");
        });
    }
}
