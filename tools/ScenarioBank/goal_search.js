// Pure, offline proposal search. Use one verified observation per candidate.
// Never borrow a resource count, contact, or roster from the following turn.
function proposeHandoffs(rows,goals,target,allowChanges){
    const results=[];
    if(!goals.length)return results;
    if(!Number.isInteger(target)||!isCount(target,1,2147483646))throw new Error("Enter a valid handoff turn.");
    const seats=new Set(goals.map(g=>g.Seat));
    if(seats.size!==goals.length)throw new Error("Combine all goals for each seat.");
    for(const r of rows){
        if(!r.Fingerprint||!Number.isInteger(r.SourceTurn)||!isCount(r.SourceTurn,1,2147483646))continue;
        const prior=[],opening=[],notes=[],elections=[];
        let valid=true;
        for(const g of goals){
            const p=r.Seats[g.Seat];
            if(!p?.Alive||p.Seat!==g.Seat){valid=false;break;}
            if((g.Era!=null&&p.Era!==g.Era)||(g.Culture&&p.Culture!==g.Culture)){
                const canAdvance=allowChanges===true&&Number.isInteger(p.Era)&&p.Era>=0&&isText(p.Culture)&&
                    Array.isArray(p.Choices)&&(g.Era==null||g.Era===p.Era+1);
                const alternatives=canAdvance?[...new Set(p.Choices)].filter(c=>isText(c)&&(!g.Culture||g.Culture===c)):[];
                if(!alternatives.length){valid=false;break;}
                elections.push({p,alternatives});
            }
            for(const [mode,rule] of [["MinimumAccess",g.MinimumAccess],["ExactAccess",g.ExactAccess]]){
                for(const [name,quantity] of Object.entries(rule||{})){
                    const known=p.Access?.[name];
                    if(!isText(name)||name.includes(",")||!Number.isInteger(known)||!isCount(known)||
                       !Number.isInteger(quantity)||!isCount(quantity)){
                        valid=false;break;
                    }
                    if(mode==="MinimumAccess"&&Object.hasOwn(g.ExactAccess||{},name)){
                        if(g.ExactAccess[name]<quantity){valid=false;break;}
                        continue;
                    }
                    if(mode==="ExactAccess"&&known>quantity){
                        if(allowChanges!==true){valid=false;break;}
                        // Each cut targets licenses already purchased by this
                        // seat. Never subtract a domestic deposit or an unknown.
                        const offers=(p.Reductions||[]).filter(([id,key,n,received])=>key===name&&id!==p.Seat&&
                            Number.isInteger(id)&&r.Seats[id]?.Alive&&r.Seats[id]?.Seat===id&&
                            Number.isSafeInteger(n)&&isCount(n,1)&&received===n)
                            .sort((a,b)=>b[2]-a[2]||a[0]-b[0]);
                        if(new Set(offers.map(x=>x[0])).size!==offers.length){valid=false;break;}
                        let missing=known-quantity;
                        for(const [partner,,owned] of offers){
                            const cut=Math.min(missing,owned),keep=owned-cut;
                            opening.push(reduceOrder(p.Seat,partner,name,owned,keep,owned));
                            notes.push({seat:p.Seat,partner,resource:name,cut,keep});
                            missing-=cut;
                            if(!missing)break;
                        }
                        if(missing>0){valid=false;break;}
                        continue;
                    }
                    let need=quantity-known;
                    if(need<=0)continue;
                    if(allowChanges!==true){valid=false;break;}
                    const routes=(p.Trade||[]).filter(([partner,key,n,,owned])=>key===name&&partner!==p.Seat&&
                        Number.isInteger(partner)&&r.Seats[partner]?.Alive&&r.Seats[partner]?.Seat===partner&&
                        Number.isSafeInteger(n)&&n>0&&Number.isSafeInteger(owned)&&owned>=0&&owned+n<=2147483647);
                    if(new Set(routes.map(x=>x[0])).size!==routes.length){valid=false;break;}
                    // Prefer fewer orders, then the smaller visible quote. Final fees
                    // and remaining licenses must be re-read from the running game.
                    const quote=x=>Number.isFinite(x[3])&&x[3]>=0?x[3]:Infinity;
                    routes.sort((a,b)=>Math.min(b[2],need)-Math.min(a[2],need)||quote(a)-quote(b)||a[0]-b[0]);
                    for(const [partner,,available,,owned] of routes){
                        const buy=Math.min(need,available);
                        opening.push(purchaseOrder(p.Seat,[partner,name,available,null,owned],buy));
                        notes.push({seat:p.Seat,partner,resource:name,buy});
                        need-=buy;
                        if(!need)break;
                    }
                    if(need>0){valid=false;break;}
                }
                if(!valid)break;
            }
            if(!valid)break;
        }
        if(!valid)continue;
        // A culture can be chosen by only one seat. Use an augmenting path for
        // scarce choices so an earlier flexible seat cannot block a specific goal.
        const holder=new Map();
        function assign(pick,visited){
            for(const c of pick.alternatives){
                if(visited.has(c))continue;
                visited.add(c);
                if(holder.has(c)&&!assign(holder.get(c),visited))continue;
                holder.set(c,pick);return true;
            }
            return false;
        }
        if(!elections.every(e=>assign(e,new Set())))continue;
        for(const [c,{p}] of holder){
            prior.push(cultureOrder(p,c,r.SourceTurn));
            notes.push({seat:p.Seat,from:p.Culture,culture:c,era:p.Era+1});
        }
        prior.sort((a,b)=>a.Seat-b.Seat);
        const turn=r.SourceTurn+(prior.length?1:0);
        if(turn>=2147483647)continue;
        validatePreparation(r,turn,prior,opening);
        results.push({row:r,turn,distance:Math.abs(turn-target),prior,opening,notes});
    }
    return results.sort((a,b)=>a.distance-b.distance||
        a.notes.length-b.notes.length||a.prior.length-b.prior.length||a.turn-b.turn);
}

function reduceOrder(seat,partner,resource,owned,keep,received){
    if(![seat,partner,keep,owned].every(Number.isSafeInteger)||seat<0||partner<0||keep<0||keep>=owned||!isCount(owned,1)||
        (received!=null&&(!Number.isSafeInteger(received)||received<0||received>owned))||
        !isText(resource)||resource.includes(",")||partner===seat)throw new Error("Choose a valid number of licenses to keep.");
    const args={op:"reduce",empireId:partner,resource,count:keep};
    return {Seat:seat,Tool:"trade_buy",ExpectedPurchased:owned,...(received==null?{}:{ExpectedReceived:received}),Args:args};
}

// Decimal arithmetic for operator estimates. Use the scale of the recorded
// numbers, even on old recordings that do not report the engine's storage scale.
function decimalParts(value){
    if(!Number.isFinite(value))return null;
    const [mantissa,exponent]=value.toString().split("e");
    const places=(mantissa.split(".")[1]?.length??0)-Number(exponent??0);
    const digits=BigInt(mantissa.replace(".",""));
    return {units:digits*10n**BigInt(Math.max(0,-places)),scale:10n**BigInt(Math.max(0,places))};
}
function toAmount(units,scale){
    const value=Number(String(units)+"e-"+(String(scale).length-1));
    const parts=decimalParts(value);
    return parts&&parts.units*scale===units*parts.scale?value:null;
}
function validStock(value,scale){
    const parts=decimalParts(value);
    if(!parts||value<=-2147483648||value>=2147483647)return false;
    if(scale==null)return true;
    if(!Number.isInteger(scale)||!isCount(scale,1))return false;
    const raw=parts.units*BigInt(scale);
    return raw%parts.scale===0n&&raw/parts.scale>-2147483648n&&raw/parts.scale<2147483647n;
}
// Never let a browser round an operator's input to a different exportable
// stock, especially around zero and the upper end of the native integer range.
function enteredAmount(raw){
    if(typeof raw!=="string")return null;
    const m=raw.match(/^(-?)(\d*)(?:\.(\d+))?(?:[eE]([+-]?\d+))?$/);
    if(!m||!m[2]&&!m[3])return null;
    const value=Number(raw);
    if(!Number.isFinite(value))return null;
    const digits=(m[2]+(m[3]??"")).replace(/^0+/,"");
    if(!digits)return 0;
    const places=(m[3]?.length??0)-Number(m[4]??0);
    if(!value||Math.abs(places)>raw.length+324)return null;
    const converted=decimalParts(value);
    const units=BigInt(m[1]+digits)*10n**BigInt(Math.max(0,-places));
    return converted.units*10n**BigInt(Math.max(0,places))===units*converted.scale?value:null;
}

// Estimate only the one-time purchase portion using the selected observation.
// Quotes for each supplier and the actual final inventory must be rechecked in game.
function tradeBudgets(row,orders,stocks=[]){
    const map=new Map();
    for(const step of orders){
        const a=step.Args||{},seat=step.Seat;
        if(step.Tool!=="trade_buy"||a.op!=="buy"||!row.Seats[seat])continue;
        const p=row.Seats[seat];
        const cash=stocks.find(s=>s.Seat===seat)?.Money??p.Money;
        const b=map.get(seat)??{seat,cash,units:0n,scale:1n,known:true,limited:false,orders:0,seen:new Set()};
        map.set(seat,b);b.orders++;
        if(!isText(a.resource)||!isCount(a.empireId,0,row.Seats.length-1)||+a.empireId===seat||
           !isCount(a.count,1)){b.known=false;continue;}
        const offers=(p.Trade||[]).filter(([other,k])=>k===a.resource&&other===+a.empireId);
        if(offers.length!==1){b.known=false;continue;}
        const [,,left,price,owned,afford,lock]=offers[0];
        const count=+a.count-owned;
        if(!Number.isInteger(owned)||!isCount(owned)||!Number.isInteger(left)||!isCount(left,1)||
            !Number.isSafeInteger(count)||count<=0||count>left||!Number.isFinite(price)||price<0||
            (step.ExpectedPurchased!=null&&step.ExpectedPurchased!==owned)){
            b.known=false;continue;
        }
        if(b.seen.has(offers[0])){b.known=false;continue;}
        b.seen.add(offers[0]);
        const unit=decimalParts(price),scale=b.scale>unit.scale?b.scale:unit.scale;
        b.units=b.units*(scale/b.scale)+unit.units*BigInt(count)*(scale/unit.scale);
        b.scale=scale;
        if((Number.isInteger(afford)&&afford<count)||(lock&&lock!=="None"))b.limited=true;
    }
    return Array.from(map.values(),({seen,units,scale,...b})=>{
        const total=b.known?toAmount(units,scale):null;
        const before=decimalParts(b.cash);
        const after=total!=null&&before?toAmount(before.units*scale-units*before.scale,before.scale*scale):null;
        return {...b,known:total!=null,total,after};
    }).sort((a,b)=>a.seat-b.seat);
}

function pairSuggestion(row,plan){
    if(plan.CheckpointTitle)return {text:"",note:"Clear the save name first. Paired runs do not create named saves."};
    const t="T"+String(plan.TargetTurn).padStart(3,"0");
    const cmd="scripts\\Run-Pair.cmd "+t+"-Baseline.json "+t+"-Experiment.json --live ";
    const otherTurns=plan.SourceTurn!==plan.TargetTurn;
    if(otherTurns||plan.BeforeHandoff?.length||plan.AtHandoff?.length)return {
        text:cmd+"--observe --out "+t+"-Observed",
        note:"The plan advances turns or runs setup actions. Review pair-001\\observed.json first. Replace --observe with the intended --expect fields, then use a new output folder. An observation alone cannot start a paid comparison."
    };
    const expected=[];
    for(const s of plan.Stocks||[])for(const key of ["Money","Influence"]){
        if(s[key]!=null&&s[key]!==row.Seats[s.Seat]?.[key])expected.push("E"+s.Seat+"."+key+"Stock");
    }
    return {text:cmd+expected.map(x=>"--expect "+x+" ").join("")+"--out "+t+"-Pair",
        note:expected.length?"Verify these balance changes · "+expected.join(", ")+". Any other change stops the run.":
            "No balance changes or actions are scheduled. Run twice to compare openings."};
}

// Mirrors PreparationOrder.Selection and the player tools. Runtime ownership,
// sight, prices and availability must still be checked against the target turn.
function isRecord(x){return !!x&&typeof x==="object"&&!Array.isArray(x);}
function isText(x){return typeof x==="string"&&x.length>0&&x===x.trim()&&!/[\x00-\x1f]/.test(x);}
function isCount(x,min=0,max=2147483647){
    return (typeof x==="number"||typeof x==="string"&&/^\d+$/.test(x))&&
        Number.isSafeInteger(+x)&&+x>=min&&+x<=max;
}
function isGameId(x){
    if(typeof x==="number")return Number.isSafeInteger(x)&&x>0;
    return typeof x==="string"&&/^\d{1,20}$/.test(x)&&BigInt(x)>0n&&BigInt(x)<=18446744073709551615n;
}
function isFlag(x){return x===true||x===false||x==="true"||x==="false";}
function isYes(x){return x===true||x==="true";}
function measured(x){
    if(!Number.isFinite(x))return "Unknown";
    const shown=x.toLocaleString("en-US",{maximumSignificantDigits:17});
    return Number(shown.replaceAll(",",""))===x?shown:String(x);
}
function displayQuote(price,currency){
    const unit=currency==="Money"?"Money":currency==="Influence"?"Influence":currency==="Population"?"Population":currency||"unit unknown";
    return measured(price)+" "+unit;
}
function operatorList(json,allowFractions=false){
    let parsed;
    try{parsed=JSON.parse(json);}catch{throw new Error("Check the JSON syntax.");}
    if(!Array.isArray(parsed))throw new Error("Enter a JSON array.");
    // JSON.parse discards repeated keys before a reviver runs. Check the original
    // object tokens too, including escaped names and case-only duplicates.
    const records=[];
    for(const [token,colon] of json.matchAll(/"(?:[^"\\]|\\.)*"(\s*:)?|[{}]|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?/g)){
        if(token==="{")records.push(new Set());
        else if(token==="}")records.pop();
        else if(colon){
            const key=JSON.parse(token.slice(0,-colon.length)).toLowerCase(),keys=records.at(-1);
            if(keys.has(key))throw new Error("Duplicate JSON field "+key);
            keys.add(key);
        }else if(token[0]!=='"'&&(allowFractions?enteredAmount(token)==null:
            !/^-?\d+$/.test(token)||!Number.isSafeInteger(Number(token))))
            throw new Error("Invalid or imprecise number. Use integers for action arguments and quote long IDs.");
    }
    return parsed;
}

function cultureOrder(p,choice,turn){
    if(!Number.isInteger(p?.Era)||p.Era<0||!isText(p.Culture)||!isText(choice)||
       !Array.isArray(p.Choices)||!p.Choices.includes(choice))throw new Error("Choose a culture or a continuation available to this seat on this turn.");
    return {Turn:turn,Seat:p.Seat,Tool:"advance_era",Args:choice===p.Culture?
        {transcend:true,defer:false}:{culture:choice,defer:false}};
}

function purchaseOrder(seat,offer,quantity){
    if(!Array.isArray(offer))throw new Error("Select a trade offer for this seat.");
    const [partner,resource,left,,owned]=offer;
    if(![seat,partner,quantity,left,owned].every(Number.isSafeInteger)||seat===partner||seat<0||partner<0||
       !isCount(owned)||!isCount(left,1)||quantity<=0||quantity>left||!isCount(owned+quantity,1)||
       !isText(resource)||resource.includes(","))throw new Error("Check the supplier, existing quantity and copies to add.");
    return {Seat:seat,Tool:"trade_buy",ExpectedPurchased:owned,Args:{op:"buy",empireId:partner,resource,count:owned+quantity}};
}

function validateTrade(step,count){
    const a=step.Args,has=k=>Object.hasOwn(a,k);
    const only=(...keys)=>Object.keys(a).length===2+keys.length&&keys.every(has);
    const one=isText(a.resource)&&!a.resource.includes(",")&&!/^(strategic|luxury)$/i.test(a.resource);
    if(!isCount(a.empireId,0,count-1)||+a.empireId===step.Seat)throw new Error("empireId must identify another seat.");
    const bought=step.ExpectedPurchased,received=step.ExpectedReceived;
    if(bought!=null&&(!Number.isInteger(bought)||!isCount(bought))||
       received!=null&&(!Number.isInteger(received)||bought==null||!isCount(received,0,bought)))
        throw new Error("Set ExpectedPurchased explicitly. ExpectedReceived must be between 0 and ExpectedPurchased.");
    if(a.op==="buy"){
        if(bought==null&&(only("category")&&/^(luxury|strategic)$/i.test(a.category)||
            one&&only("resource","buyAllAffordable")&&isYes(a.buyAllAffordable)))return;
        if(one&&only("resource","count")&&isCount(a.count,1)&&(bought==null||+a.count>bought))return;
        throw new Error("For one resource, set count to the new positive total or use buyAllAffordable. To buy a whole category, use category alone.");
    }
    if(a.op==="reduce"){
        if(one&&only("resource","count")&&isCount(a.count,0)&&(bought==null||+a.count<bought))return;
        throw new Error("Specify one resource and a smaller total count. Enter 0 to cancel all copies.");
    }
    throw new Error("Set the trade op to buy or reduce.");
}

function validateQueue(a,research){
    const allowed=(...keys)=>Object.keys(a).every(k=>k==="op"||!research&&k==="cityId"||keys.includes(k));
    const definition=x=>isText(x)&&!/[{}[\]",<>]/.test(x);
    const site=item=>!Object.hasOwn(item,"x")&&!Object.hasOwn(item,"y")||isCount(item.x)&&isCount(item.y);
    if(!research&&!isGameId(a.cityId))throw new Error("The construction queue requires a current cityId.");
    if(a.op==="remove"&&allowed("index")&&isCount(a.index)||
       a.op==="move"&&allowed("from","to")&&isCount(a.from)&&isCount(a.to)&&+a.from!==+a.to)return;
    if(!research&&definition(a.item)){
        if(a.op==="shared"&&allowed("item")||a.op==="start_shared"&&allowed("item","x","y")&&isCount(a.x)&&isCount(a.y))return;
    }
    if(a.op==="add"||a.op==="top"){
        if(research&&allowed("tech")&&definition(a.tech)||
           !research&&allowed("item","x","y")&&definition(a.item)&&site(a))return;
        const list=research?"techs":"items";
        if(a.op==="add"&&allowed(list)&&Object.hasOwn(a,list)){
            const rows=typeof a[list]==="string"?operatorList(a[list]):a[list];
            if(Array.isArray(rows)&&rows.length){
                if(research&&rows.every(definition)&&new Set(rows).size===rows.length)return;
                if(!research&&rows.every(item=>isRecord(item)&&Object.keys(item).every(k=>["item","x","y"].includes(k))&&
                    definition(item.item)&&site(item)&&(!Object.hasOwn(item,"x")||Number.isInteger(item.x)&&Number.isInteger(item.y)))){
                    const tiles=rows.filter(it=>it.x!=null).map(it=>it.x+","+it.y);
                    if(new Set(tiles).size===tiles.length)return;
                }
            }
        }
    }
    throw new Error("Check the queue op and its arguments. Only add accepts a nonempty array. move requires two different indices.");
}

function validatePreparationOrder(step,row,opening){
    if(!isRecord(step)||!isRecord(step.Args)||!isText(step.Tool)||
       !Object.keys(step).every(k=>["Seat","Tool","Turn","Args","ExpectedPurchased","ExpectedReceived"].includes(k)))
        throw new Error("Supply Seat, Tool and an Args object. Remove unrelated fields.");
    const seat=step.Seat,a=step.Args,p=row.Seats[seat],count=row.Seats.length;
    if(!Number.isInteger(seat)||!p||p.Seat!==seat||p.Alive!==true)throw new Error("Choose a living seat in this save.");
    if(Object.entries(a).some(([k,v])=>!isText(v)&&typeof v!=="boolean"&&!Number.isSafeInteger(v)&&
        !(Array.isArray(v)&&["items","techs"].includes(k))))
        throw new Error("Provide nonempty arguments. Quote long IDs and use integers for numbers.");
    if(step.Tool!=="trade_buy"&&(step.ExpectedPurchased!=null||step.ExpectedReceived!=null))
        throw new Error("Only trades accept purchase and delivery counts.");
    const has=k=>Object.hasOwn(a,k),keys=Object.keys(a);
    const exact=(...fields)=>keys.length===fields.length&&fields.every(has);
    const site=()=>isCount(a.x)&&isCount(a.y);
    const seller=()=>isCount(a.empireId,0,count-1)&&+a.empireId!==seat;
    const route=["maxTurns","forcedPenultimateTile","acceptFriendlyAtDestination","acceptHostileAtDestination",
        "oneStepBeforeDestinationMustBeStoppable","lastTransitionShouldNotEmbarkOrDisembark","acceptDirectTransition"];
    switch(step.Tool){
        case "advance_era":{
            if(opening||!isFlag(a.defer)||isYes(a.defer))throw new Error("Schedule era advancement before handoff and set defer=false to confirm it on that turn.");
            const select=exact("culture","defer")&&isText(a.culture),keep=exact("transcend","defer")&&isYes(a.transcend);
            if(!select&&!keep)throw new Error("Specify culture or set transcend=true to keep the current culture. Choose one.");
            if(step.Turn===row.SourceTurn){
                if(select&&p.Culture===a.culture)throw new Error("Set transcend=true to keep the current culture.");
                if(row.Fingerprint&&Array.isArray(p.Choices)&&!p.Choices.includes(keep?p.Culture:a.culture))
                    throw new Error("This culture is unavailable to the seat at load time. Check the options to advance or continue.");
            }
            return;
        }
        case "attack":
        case "move_army":{
            if(!opening||!isGameId(a.armyId)||!site())throw new Error("Only schedule moves or attacks at handoff. Supply armyId, x and y.");
            const fields=["armyId","x","y"];
            if(step.Tool==="attack"){
                if(!isGameId(a.targetId)||BigInt(a.targetId)===BigInt(a.armyId))
                    throw new Error("Choose a visible targetId different from the attacking army.");
                fields.push("targetId","mode");
                if(a.mode==="direct"){
                    if(!exact(...fields,"useInstantResolve")||!isFlag(a.useInstantResolve))
                        throw new Error("Set useInstantResolve to true or false for a direct attack. Omit route options.");
                    return;
                }
                if(a.mode!=="move")throw new Error("Set the attack mode to direct or move.");
            }
            if(!isCount(a.maxTurns,1)||!keys.every(k=>fields.includes(k)||route.includes(k))||
               has("forcedPenultimateTile")&&!isCount(a.forcedPenultimateTile)||
               route.slice(2).some(k=>has(k)&&!isFlag(a[k])))
                throw new Error("Movement requires a positive integer maxTurns and boolean route flags. Omit useInstantResolve.");
            return;
        }
        case "trade_buy":return validateTrade(step,count);
        case "develop_deposit":
            if(site()&&(a.op==="invest"&&exact("op","x","y")||
                a.op==="buyout"&&exact("op","x","y","cityId","item","currency")&&isGameId(a.cityId)&&
                isText(a.item)&&["Money","Influence","Population"].includes(a.currency)))return;
            throw new Error("Supply op, x and y. For invest, use only coordinates. For buyout, also supply cityId, item and currency.");
        case "research_queue":
        case "city_queue":return validateQueue(a,step.Tool==="research_queue");
        case "city_buyout":{
            if(!isGameId(a.cityId)||!["money","pop","influence"].includes(a.mode)||
                !keys.every(k=>["cityId","mode","available","item","index","x","y"].includes(k))||
                has("available")&&!isFlag(a.available)||has("index")&&!isCount(a.index)||
                has("item")&&!isText(a.item))break;
            if(isYes(a.available)?site()&&has("item")&&!has("index"):
                (has("item")||has("index"))&&(!(has("x")||has("y"))||site()&&has("item")))return;
            break;
        }
        case "city_workers":{
            const jobs=["food","industry","money","science"];
            if(isGameId(a.cityId)&&jobs.includes(a.job)&&/^-?\d+$/.test(a.delta)&&isCount(Math.abs(+a.delta),1)&&
                (exact("cityId","job","delta")||exact("cityId","job","delta","toJob")&&
                 +a.delta>0&&jobs.includes(a.toJob)&&a.job!==a.toJob))return;
            break;
        }
        case "change_unit_spawn_position":
            if(isGameId(a.cityId)&&/^(land|maritime|air|missile)$/i.test(a.spawnType)&&
                (exact("cityId","spawnType","x","y")&&site()||
                 exact("cityId","spawnType","tileIndex")&&isCount(a.tileIndex)))return;
            break;
        case "enact_civic":
            if(exact("civic","choice")&&isText(a.civic)&&isCount(a.choice))return;
            break;
        case "attach_outpost":
            if(exact("cityId","outpostId")&&isGameId(a.cityId)&&isGameId(a.outpostId)&&BigInt(a.cityId)!==BigInt(a.outpostId))return;
            break;
        case "upgrade_outpost":
            if(exact("outpostId")&&isGameId(a.outpostId))return;
            break;
        case "detach_territory":
            if(exact("cityId","territoryId")&&isGameId(a.cityId)&&isCount(a.territoryId))return;
            break;
        case "diplomacy":
            if(exact("action","empireId")&&seller()&&["DeclareFormalWar","DeclareSurpriseWar","ProposeAllianceTreaty",
                "ProposeEndWarTreaty","DeclareEndOfAlliance","ProposeEconomicalAgreement","ProposeMilitaryAgreement",
                "ProposeCulturalAgreement","ProposeInformationAgreement"].includes(a.action))return;
            break;
        case "army_upkeep":{
            const units=String(a.units).split(",").map(x=>x.trim());
            if(exact("armyId","op","units")&&isGameId(a.armyId)&&["heal","upgrade"].includes(a.op)&&
                units.every(isGameId)&&new Set(units.map(x=>BigInt(x))).size===units.length)return;
            break;
        }
        case "minor_action":{
            if(!isCount(a.minorId,0,255))break;
            const minor=(...names)=>exact("minorId","op",...names);
            const level=x=>/^(none|low|medium|high)$/i.test(x);
            if(a.op==="give_camp"&&minor("outpostId","armyId")&&isGameId(a.armyId)&&isGameId(a.outpostId)||
               a.op==="rent_army"&&minor("armyId")&&isGameId(a.armyId)||
               a.op==="patronize"&&minor("level","currency")&&level(a.level)&&/^(money|influence)$/i.test(a.currency)||
               a.op==="treaty"&&minor("treaty")&&["opencontact","tradingcharter","mercenarycharter","sciencecollaboration",
                   "profitsharing","privilegedcontract","culturalexchange","puppet","assimilate"].includes(String(a.treaty).toLowerCase()))return;
            break;
        }
        default:throw new Error("Unsupported setup tool "+step.Tool);
    }
    throw new Error("Check the required arguments and scope for "+step.Tool+".");
}

function validatePreparation(row,target,prior,opening){
    if(!Array.isArray(prior)||!Array.isArray(opening)||!Number.isInteger(target)||!isCount(target,row.SourceTurn))
        throw new Error("Check the handoff turn and setup action arrays.");
    let last=row.SourceTurn;
    const advances=new Set(),cultures=new Set();
    for(const [steps,late] of [[prior,false],[opening,true]])steps.forEach((step,i)=>{
        try{
            if(!isRecord(step))throw new Error("Each action must be an object.");
            if(late){
                if(Object.hasOwn(step,"Turn")&&step.Turn!==-1&&step.Turn!==target)throw new Error("The opening action must use the handoff turn.");
            }else{
                if(!Number.isInteger(step.Turn)||step.Turn<last||step.Turn>=target)
                    throw new Error("Sort earlier actions by turn. Schedule them from the load turn up to, but excluding, handoff.");
                last=step.Turn;
            }
            validatePreparationOrder(step,row,late);
            if(step.Tool==="advance_era"){
                const key=step.Turn+"."+step.Seat,culture=step.Args.culture&&step.Turn+"."+step.Args.culture;
                if(advances.has(key)||culture&&cultures.has(culture))throw new Error("A seat or culture appears twice in the same turn’s era changes.");
                advances.add(key);if(culture)cultures.add(culture);
            }
        }catch(error){throw new Error((late?"Handoff action":"Earlier action")+" "+(i+1)+". "+error.message);}
    });
}
