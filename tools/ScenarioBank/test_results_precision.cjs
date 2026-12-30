"use strict";
// Exercise the report's own rendering, filtering and download callbacks using synthetic data only.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const template = fs.readFileSync(path.join(__dirname,"results.html"),"utf8");
const source = template.match(/<script>\s*("use strict";[\s\S]*?)<\/script>/);
assert(source, "missing report script");
const render = new Function("document","Option","Blob","URL","setTimeout",source[1]);

function open(items, metrics={Money:"Treasury"}) {
  const fields = new Map();
  let csv, download;
  function element() {
    return {
      style:{}, children:[], value:"",
      append(...nodes) { this.children.push(...nodes); },
      add(option) { if (!this.children.length) this.value=option.value; this.append(option); },
      replaceChildren(...nodes) { this.children=nodes; },
      setAttribute(key,value) { this[key]=value; },
      click() { download=this.download; }
    };
  }
  const at = id => {
    if (!fields.has(id)) fields.set(id,element());
    return fields.get(id);
  };
  at("payload").textContent=JSON.stringify({items,metrics,watch:null});
  class Option { constructor(label,value) { this.textContent=label; this.value=String(value); } }
  class Blob { constructor(parts) { csv=parts.join(""); } }
  render({getElementById:at,createElement:element}, Option, Blob,
    {createObjectURL:()=>"blob:synthetic",revokeObjectURL:()=>{}}, fn=>fn());
  return {
    at,
    filter() { at("changed").checked=true; at("changed").onchange(); return at("rows").children.length; },
    csv() {
      assert(!at("csv").disabled);
      at("csv").onclick();
      assert.equal(download,"T1-T2-results.csv");
      assert(csv.startsWith("\ufeffSeat,Field,Metric,"));
      return csv.split("\r\n").slice(1);
    }
  };
}

function study(pairs,changes) {
  return {title:"Synthetic",start:1,end:2,arms:pairs.map(()=>({seats:[],counts:{}})),
    data:{0:{Money:pairs}},deltas:{0:{Money:changes}}};
}
const paired=()=>study([[0.1,0.3],[0.1,0.30001]],["0.2","0.20001","0.00001","0.00001"]);
const sample=paired();
sample.data[1]={Money:[[0.1,0.1],[0.1,0.0999999]]};
sample.deltas[1]={Money:["0","-0.0000001","-0.0000001","-0.0000001"]};
const screen=open([sample]);
const cells=()=>screen.at("rows").children[0].children.slice(1).map(x=>x.textContent);
assert.deepEqual(cells(),["0.1","0.3","+0.2","0.1","0.30001","+0.20001","+0.00001","+0.00001"]);
assert.equal(screen.at("graph").children[1].children[0].children[2].textContent,"Change +0.20001");
assert.deepEqual(screen.at("contrast").children.map(x=>x.children[0].textContent),["+0.00001","+0.00001"]);
screen.at("seat").children[1].onclick();
assert.deepEqual(cells(),["0.1","0.1","0","0.1","0.0999999","-0.0000001","-0.0000001","-0.0000001"]);
assert.equal(screen.filter(),1);
assert.deepEqual(screen.csv(),[
  "E0,Money,Treasury,0.1,0.3,0.2,0.1,0.30001,0.20001,0.00001,0.00001",
  "E1,Money,Treasury,0.1,0.1,0,0.1,0.0999999,-0.0000001,-0.0000001,-0.0000001"
]);

const zero=open([study([[0,0]],["0"])]);
assert.equal(zero.filter(),0);
assert.deepEqual(zero.csv(),["E0,Money,Treasury,0,0,0"]);
const absent=open([study([[null,0],[null,0]],[null,null,"0",null])]);
assert.equal(absent.at("rows").children[0].children[1].textContent,"—");
assert.equal(absent.filter(),0);
assert.deepEqual(absent.csv(),["E0,Money,Treasury,,0,,,0,,0,"]);
assert.equal(open([study([[1,1.00001]],["0.00001"])]).filter(),1);
assert.equal(open([study([[0,0],[0.00001,0.00001]],["0","0","0.00001","0"])]).filter(),1);
assert.equal(open([study([[1,1],[1,1],[1,1.00001]],["0","0","0.00001"])]).filter(),1);
assert.equal(open([study([[1,1],[2,2],[2,2]],["0","0","0"])]).filter(),1);
const quote=open([study([[1000,999.99]],["-0.01"])],{Money:'=SUM(2,3)'});
assert.deepEqual(quote.csv(),['E0,Money,"\'=SUM(2,3)",1000,999.99,-0.01']);
for (const prefix of ["+","-","@","\t","\r"]) {
  assert(open([paired()],{Money:prefix+"function"}).csv()[0].includes("'"+prefix+"function"));
}

for (const corrupt of [
  x=>delete x.deltas, x=>delete x.data[0].Money, x=>x.data[0].Money[0].pop(),
  x=>x.data[0].Money[0][1]="0.3", x=>x.deltas[0].Money.pop(),
  x=>x.deltas[0].Money[0]=null, x=>x.deltas[0].Money[1]="-0.20001",
  x=>x.deltas[0].Money[2]="0", x=>x.deltas[0].Money[3]="0", x=>x.deltas[0].Money[0]=0.2,
  x=>x.deltas[0].Money[0]="-1+2", x=>x.deltas[0].Money[1]="=SUM(2,3)"
]) {
  const item=paired();
  corrupt(item);
  const rejected=open([paired(),item]);
  assert.equal(rejected.at("csv").disabled,true);
  assert.equal(rejected.at("rows").children.length,0);
  assert.match(rejected.at("name").textContent,/invalid report/);
}
console.log("Scenario results preserve decimal changes, gaps, missing values, zeroes and safe CSV fields.");
