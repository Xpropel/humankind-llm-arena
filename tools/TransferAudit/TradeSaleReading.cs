using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Read only the reverse license for codes already displayed on this
    // player's market. No foreign balance, resource stock or unlisted codes.
    void VerifyDisplayedSales(J sample,J tool,BuyerSheet shown,J own,J ownLink,int scale)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),f=tool.P("Delivery").I("InputFrame"),peer=shown.Seller;
        void Report(string marker,string status)=>CheckValue("TradeSaleToModel",t,e,r,f,marker,"equal",
            status=="Match"?"equal":status=="Mismatch"?"different":"",status);
        if(shown.Items.Length==0)return;
        if(peer==e || peer<0 || e<0 || scale<1 || !PublishedAt(own.I("Frame"),f) || own.I("Seat")!=e ||
           ownLink.I("Buyer")!=e || ownLink.I("Seller")!=peer || own.I("BuyerReadback")!=1 ||
           sample.List("Seats").Where(j=>j.I("Seat")==peer).ToArray() is not [var counterparty]){
            Report("Account","NoSameFramePartner");return;
        }
        var other=counterparty.P("Simulation");
        if(other.I("Seat")!=peer || other.I("Frame")!=own.I("Frame") || other.I("BuyerReadback")!=1 ||
           other.List("BuyerLedger").Where(j=>j.I("Seller")==e).ToArray() is not [var reverse] ||
           reverse.I("Buyer")!=peer || !HasRows(reverse,"Items")){
            Report("Account","NoReverseLedger");return;
        }
        foreach(var item in shown.Items){
            if(ownLink.List("Items").Where(x=>x.S("Code")==item.Resource).ToArray() is not [var local] ||
               reverse.List("Items").Where(x=>x.S("Code")==item.Resource).ToArray() is not [var entry] ||
               string.IsNullOrWhiteSpace(local.S("Name")) || entry.S("Name")!=local.S("Name") ||
               NativeDecimal(entry.P("Licensed"),scale) is not decimal licensed ||
               licensed<0 || decimal.Truncate(licensed)!=licensed){
                Report(item.Resource,"NoCommonLicenseReading");continue;
            }
            Report(item.Resource,item.Sold==licensed?"Match":"Mismatch");
        }
    }

    void SaleDisplayControls(Action<bool,string> check)
    {
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        var shown=new BuyerSheet(3,16,0,[new("Resource15",0,null,2)],"Active");
        J tool=Data(new {Turn=7,EmpireIndex=2,Round=1,Delivery=new{InputFrame=375}});
        J own=Data(new{Seat=2,Frame=376,BuyerReadback=1});
        J link=Data(new{Buyer=2,Seller=3,Items=new[]{new{Code="Resource15",Name="Silk",Licensed=0}}});
        string Review(int buy=2000,int owner=3,int frame=376,int version=1,int seller=2,string code="Resource15",
            string name="Silk",bool doubled=false,bool repeated=false){
            var match=new{Code=code,Name=name,Licensed=buy};
            var other=new{Code="Resource25",Name="Unlisted",Licensed=99000};
            var items=doubled?new[]{match,match,other}:[match,other];
            var sim=new{Seat=owner,Frame=frame,BuyerReadback=version,BuyerLedger=new[]{new{Buyer=owner,Seller=seller,Items=items}}};
            var peer=new{Seat=3,Simulation=sim};
            J sample=Data(new{Seats=repeated?new[]{peer,peer}:[peer]});
            int start=checks.Count;
            VerifyDisplayedSales(sample,tool,shown,own,link,1000);
            var result=checks.Skip(start).ToArray();
            checks.RemoveRange(start,checks.Count-start);
            return result is [{Stage:"TradeSaleToModel"} row] && row.Key!="Resource25"?row.Status:"scope";
        }
        check(Review()=="Match","171.sold-not-bought");
        check(Review(0)=="Mismatch" && Review(1000)=="Mismatch","171.sales-difference");
        check(Review(2001)=="NoCommonLicenseReading" && Review(-1)=="NoCommonLicenseReading","171.scale");
        check(Review(doubled:true)=="NoCommonLicenseReading" && Review(code:"Resource11")=="NoCommonLicenseReading" &&
            Review(name:"Other")=="NoCommonLicenseReading","171.source");
        check(Review(owner:2)=="NoReverseLedger" && Review(seller:1)=="NoReverseLedger" &&
            Review(version:0)=="NoReverseLedger" && Review(frame:377)=="NoReverseLedger","171.scope");
        check(Review(repeated:true)=="NoSameFramePartner","171.duplicate");
    }
}
