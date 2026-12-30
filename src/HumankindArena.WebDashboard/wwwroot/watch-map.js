"use strict";
(() => {
const H=Math.sqrt(3)/2, R=1/Math.sqrt(3), tau=2*Math.PI;
const vertex=Array.from({length:6},(_,n)=>[Math.cos((n-.5)*tau/6)*R, Math.sin((n-.5)*tau/6)*R]);
const directions=[
    [[1,0],[0,-1],[-1,-1],[-1,0],[-1,1],[0,1]],
    [[1,0],[1,-1],[0,-1],[-1,0],[0,1],[1,1]]
];
const colors={Ocean:"#246580",CoastalWater:"#49a1ac",Lake:"#499ca3",Forest:"#619373",
    WoodLand:"#90ab77",Prairie:"#bfc578",DryGrass:"#d3b678",Sterile:"#e0be88",
    StoneField:"#b0aa95",RockyField:"#a2937c",Mountain:"#9a998d",CityTerrain:"#d4bf9e"};
const mod=(a,b)=>(a%b+b)%b, clamp=(x,a,b)=>Math.min(b,Math.max(a,x));
function shade(code,f){
    const v=parseInt(code.slice(1),16);
    return "rgb("+[v>>16,(v>>8)&255,v&255].map(n=>clamp(Math.round(n*f),0,255)).join(",")+")";
}
function hex(c,x,y,w=1){
    c.beginPath();
    for(const [a,b] of vertex)c.lineTo(x+a*w,y+b*w);
    c.closePath();
}
function line(c,x,y,u,v,color,w){
    c.beginPath();c.moveTo(x,y);c.lineTo(u,v);c.strokeStyle=color;c.lineWidth=w;c.stroke();
}
function disc(c,x,y,s,fill,edge,width=1){
    c.beginPath();c.arc(x,y,s,0,tau);c.fillStyle=fill;c.fill();
    if(edge){c.strokeStyle=edge;c.lineWidth=width;c.stroke();}
}
function patch(c,points,color){
    c.beginPath();
    for(let i=0;i<points.length;i+=2)c.lineTo(points[i],points[i+1]);
    c.closePath();c.fillStyle=color;c.fill();
}
function tree(c,x,y,h){
    patch(c,[x,y-h,x-h*.55,y,x+h*.48,y],"#245f49b3");
    patch(c,[x-.01,y-h*.82,x-h*.50,y,x-.01,y],"#bed17b9c");
}
function mountain(c,x,y,h){
    const base=y+h*.42;
    patch(c,[x-h*.75,base,x-.04,base-h,x+h*.75,base],"#655e51b3");
    patch(c,[x-h*.75,base,x-.04,base-h,x+.05,base-h*.48,x-h*.12,base-h*.45,x-.04,base],"#ebdcbcce");
    patch(c,[x-h*.42,base-h*.48,x-.04,base-h,x+h*.32,base-h*.56,x,base-h*.69,x-h*.13,base-h*.51,x-h*.16,base-h*.65],"#fff8e2");
}
function buildings(c,x,y,v){
    for(let i=0;i<4;i++){
        const a=x+(i%2)*.19-.16,b=y+(i>1?.12:-.06),h=.06+.1*((v+i)%4)/3;
        c.fillStyle="#342d31a1";c.fillRect(a,b-h,.154,h+.06);
        c.fillStyle="#efe0b8";c.fillRect(a,b-h,.115,.064);
        c.fillStyle="#f2cb7f";c.fillRect(a,b-h+.064,.056,h*.65);
    }
}
function paintCell(c,z){
    const n=z.id, t=z.type, x=z.x, y=z.y, s=((n*73+Math.floor(n/3)*277)%239)/239;
    const tone=(z.elev==null?.91:z.water?.9+z.elev*.008:.91+Math.min(10,z.elev)*.018)+.1*s;
    const color=colors[t]||(z.water?"#478a9a":"#a6b787");
    hex(c,x,y,1.021);
    c.fillStyle=shade(color,tone);c.fill();
    if(z.water){
        if(s>.73){
            const h=s>.95?.14:.085;
            line(c,x-h,y-.04,x+.17,y-.04,"#e3fffe3f",.024);
            line(c,x-.23,y+.04,x+.05,y+.04,"#befff846",.022);
        }
    }else{
        if(t==="Mountain")mountain(c,x,y,.58);
        if(t==="WoodLand"||t==="Forest"){
            tree(c,x-.15,y+.02,.26);tree(c,x+.086,y+.13,.29);
            if(t==="Forest"){tree(c,x+.13,y-.14,.23);tree(c,x-.1,y+.30,.22);}
        }
        if(t==="DryGrass"||t==="Prairie"||t==="Sterile"){
            for(let k=0;k<3;k++){
                const px=x-.28+s*.20+.14*k,py=y+s*.31-.18+.051*(k%2);
                line(c,px,py,px+.042,py-.06,"#72664554",.033);
            }
        }
        if(t==="RockyField"||t==="StoneField"){
            patch(c,[x-.29,y+.11,x-.10,y-.12,x+.12,y+.11],"#51473c61");
            patch(c,[x+.02,y+.14,x+.17,y-.055,x+.32,y+.14],"#51473c61");
        }
    }
    if(z.district)buildings(c,x,y,n);
}
class Atlas {
    constructor(canvas,hooks){
        this.canvas=canvas;this.ctx=canvas.getContext("2d");
        this.hooks=hooks;
        this.base=document.createElement("canvas");
        this.layers={zones:true,names:true,forces:true,arena:true,goods:false,grid:false};
        this.pointers=new Map();
        this.bind();
        this.clear();
        new ResizeObserver(()=>this.resize()).observe(canvas.parentElement);
        this.resize();
    }
    release(){
        this.ctx.clearRect(0,0,this.canvas.width,this.canvas.height);
        this.base.width=this.base.height=0;
        this.zones=[];this.index=new Map();this.labels=[];
        this.data=null;this.pin=-1;this.hover=-1;
        this.active=null;
        this.pointers.clear();this.canvas.classList.remove("moving");
        this.hooks.tip(null);this.hooks.pick(null);
    }
    clear(){this.release();this.cam=null;this.home=true;}
    resize(){
        this.w=this.canvas.clientWidth;this.h=this.canvas.clientHeight;
        const d=this.dpr=Math.min(2,window.devicePixelRatio||1);
        this.canvas.width=Math.ceil(this.w*d);this.canvas.height=Math.ceil(this.h*d);
        if(this.data){
            this.bounds();
            if(this.home)this.fit();else this.draw();
        }
    }
    get pos(){return this.cam}
    bounds(){
        const margin=this.w<580?12:32;
        this.min=Math.max(.15,Math.min((this.w-margin)/(this.data.width+.78),
            (this.h-margin)/(this.data.height*H+1)));
    }
    xy(id){
        const w=this.data.width,r=Math.floor(id/w);
        return {x:id%w+(r&1)*.5+.5,y:(this.data.height-1-r)*H+R};
    }
    neighbor(id,side){
        const {width:w,height:h,wrap}=this.data,r=Math.floor(id/w);
        const [dx,dy]=directions[r&1][side];
        const row=r+dy,col=id%w+dx;
        if(row<0||row>=h||!wrap&&(col<0||col>=w))return -1;
        return row*w+mod(col,w);
    }
    load(data,reset){
        const previous=this.data,oldPin=this.pin;
        if(!previous||previous.scope!==data.scope||previous.width!==data.width||previous.height!==data.height)reset=true;
        if(reset)this.clear();
        this.data=data;
        this.bounds();
        this.index.clear();
        for(const [id,t,elev,seat,flags,zone,structure,deposit] of data.tiles){
            const z={id,...this.xy(id),seat,elev,zone,water:!!(flags&1),river:!!(flags&2),fog:!!(flags&4),
                type:(data.terrain[t]||"").replace(/^TerrainType_/,""),district:data.labels[structure],
                deposit:data.labels[deposit],forces:[]};
            this.index.set(id,z);
        }
        for(const z of this.index.values())z.near=vertex.map((_,i)=>this.index.get(this.neighbor(z.id,i)));
        for(const city of data.cities){const z=this.index.get(city.at);if(z&&!z.fog)z.city=city;}
        for(const a of data.forces){const z=this.index.get(a.at);if(z&&!z.fog)z.forces.push(a);}
        for(const battle of data.battles){
            for(const id of battle.arena||[]){
                const z=this.index.get(id);
                if(z&&!z.fog&&!z.sight)z.arena=battle;
            }
            for(const point of battle.points||[]){
                const z=this.index.get(point.at);
                if(z&&!z.fog&&!z.sight)z.point=point;
            }
            for(const unit of battle.units){
                // An actual tactical contact outside strategic sight carries no extra terrain.
                if(!this.index.has(unit.at))this.index.set(unit.at,{id:unit.at,...this.xy(unit.at),forces:[],sight:true});
                const cell=this.index.get(unit.at);
                (cell.units??=[]).push(unit);
                cell.unit??=unit;
            }
            const site=this.index.get(battle.at);
            if(site&&(!site.fog||site.units?.length))site.battle=battle;
            for(const wall of battle.walls){const z=this.index.get(wall.at);if(z&&!z.fog)z.wall=wall;}
        }
        this.bake();
        this.pin=reset?-1:oldPin;
        this.hover=-1;this.hooks.tip(null);
        if(this.pin>=0)this.pick(this.pin);
        if(reset){
            this.fit();
            const live=data.tiles.filter(x=>!(x[4]&4));
            if(data.scope!=="god" && live.length && live.length<data.width*data.height*.03){
                const here=data.forces.find(f=>"e"+f.seat===data.scope)?.at ?? live[Math.floor(live.length/2)][0];
                this.focus(here,Math.min(this.w/12,this.h/9,65));
            }
        }else this.draw();
    }
    bake(){
        const {width:w,height:h}=this.data;
        // Keep the composited terrain under 32 MiB even on a large world.
        const scale=this.texScale=Math.max(2,Math.min(44,Math.floor(Math.sqrt(8e6/((w+3)*(h*H+3))))));
        this.base.width=Math.ceil((w+3)*scale);this.base.height=Math.ceil((h*H+3)*scale);
        const c=this.base.getContext("2d");
        c.setTransform(scale,0,0,scale,scale,scale);
        c.lineCap="round";c.lineJoin="round";
        this.zones=[];
        const cells=Array.from(this.index.values()).filter(z=>!z.sight);
        this.paintGround(c,cells,true);
    }
    paintGround(c,cells,markEdges){
        for(const z of cells)paintCell(c,z);
        for(const z of cells){
            const {x,y,seat,near}=z;
            let wet=false;
            for(let i=0;i<6;i++){
                const nb=near[i],a=vertex[i],b=vertex[(i+1)%6],
                    edge=[x+a[0],y+a[1],x+b[0],y+b[1]];
                if(!z.water && nb?.water)line(c,...edge,"#f6e2b9ca",.070);
                if(!z.water&&nb&&!nb.water&&nb.elev!=null&&z.elev!=null&&nb.elev<z.elev-1)line(c,...edge,"#5a4f3970",.062);
                if(z.river&&(nb?.river||nb?.water)){
                    wet=true;
                    const u=(edge[0]+edge[2])*.5,v=(edge[1]+edge[3])*.5;
                    line(c,x,y,u,v,"#276884",.089);line(c,x,y,u,v,"#7ed3de",.044);
                }
                if(markEdges&&this.layers.zones&&seat>=0&&nb?.seat!==seat)this.zones.push([seat,...edge]);
            }
            if(!wet&&z.river)disc(c,x,y,.075,"#69c8d7");
            if(z.fog){
                hex(c,x,y,1.02);c.fillStyle="rgba(13,32,47,.78)";c.fill();
            }else if(this.layers.zones&&seat>=0){
                hex(c,x,y,1.008);
                c.fillStyle=this.hooks.color(seat)+(z.water?"57":"60");c.fill();
            }
            if(this.layers.grid){
                hex(c,x,y);c.strokeStyle="#071d2d4d";c.lineWidth=.034;c.stroke();
            }
        }
    }
    fit(){
        if(!this.data)return;
        this.home=true;
        this.cam={x:this.data.width*.5+.25,y:((this.data.height-1)*H+2*R)*.5,k:this.min};
        this.draw();
    }
    focus(id,size=54){
        if(!this.index.has(id))return;
        this.cam={...this.xy(id),k:Math.max(size,this.min)};
        this.home=false;this.draw();
    }
    battle(b){
        if(!b||!this.index.has(b.at))return;
        const pts=[...(b.units.length?b.units:b.walls),...(b.points||[])].map(z=>this.xy(z.at));
        const center=this.xy(b.at),world=this.data.width;
        let minX=0,maxX=0,minY=0,maxY=0;
        for(const p of pts){
            let x=p.x-center.x,y=p.y-center.y;
            if(this.data.wrap)x=mod(x+world/2,world)-world/2;
            minX=Math.min(minX,x);maxX=Math.max(maxX,x);minY=Math.min(minY,y);maxY=Math.max(maxY,y);
        }
        this.cam={x:center.x+(minX+maxX)/2,y:center.y+(minY+maxY)/2,
            k:clamp(Math.min(this.w/(maxX-minX+5),this.h/(maxY-minY+3.2)),this.min,92)};
        this.home=false;this.draw();
    }
    change(key,yes){
        this.layers[key]=yes;
        if(this.data&&["zones","grid"].includes(key))this.bake();
        this.draw();
    }
    zoom(f,x=this.w/2,y=this.h/2){
        if(!this.cam)return;
        const {k}=this.cam,scale=clamp(k*f,this.min,Math.max(this.min*3,115));
        if(scale<=this.min*1.003)return this.fit();
        this.cam.x+=(x-this.w/2)*(1/k-1/scale);this.cam.y+=(y-this.h/2)*(1/k-1/scale);
        this.cam.k=scale;this.home=false;this.draw();
    }
    draw(){
        if(this.queued)return;
        this.queued=requestAnimationFrame(()=>{this.queued=0;this.paint();});
    }
    paint(){
        const c=this.ctx,s=this.dpr;
        c.setTransform(s,0,0,s,0,0);c.clearRect(0,0,this.w+1,this.h+1);
        if(!this.data||!this.cam)return;
        const {width:W,height:h,wrap}=this.data,k=this.cam.k;
        this.cam.x=wrap?mod(this.cam.x,W):clamp(this.cam.x,0,W);
        this.cam.y=clamp(this.cam.y,.1,h*H);
        const tx=this.w/2-this.cam.x*k,ty=this.h/2-this.cam.y*k;
        const repeat=!this.home&&wrap;
        const centers=[tx];
        if(repeat&&tx>-.8*k)centers.push(tx-W*k);
        if(repeat&&tx+(W+.4)*k<this.w)centers.push(tx+W*k);
        c.imageSmoothingEnabled=true;c.imageSmoothingQuality="medium";
        c.lineCap="round";c.lineJoin="round";
        // The overview uses a bounded texture. When magnified, render just the visible
        // hexes at device resolution, without adding any cells to the selected seat's view.
        const detail=k*s>this.texScale*1.14&&(this.w/k+4)*(this.h/k+4)<1900;
        for(const x of centers){
            if(!detail){
                c.drawImage(this.base,x-k,ty-k,this.base.width*k/this.texScale,this.base.height*k/this.texScale);
                continue;
            }
            const subset=[];
            for(const z of this.index.values()){
                if(z.sight)continue;
                const u=x+z.x*k,v=ty+z.y*k;
                if(u>=-k&&v>=-k&&u<=this.w+k&&v<=this.h+k)subset.push(z);
            }
            c.save();c.translate(x,ty);c.scale(k,k);
            this.paintGround(c,subset,false);
            c.restore();
        }
        const cells=[];
        for(const ox of centers){
            for(const [seat,x,y,u,v] of this.zones){
                const x0=ox+x*k,y0=ty+y*k,x1=ox+u*k,y1=ty+v*k;
                if(x0<-k||x0>this.w+k||y0<-k||y0>this.h+k)continue;
                const color=this.hooks.color(seat);
                const w=clamp(k*.092,1.6,4.5);
                line(c,x0,y0,x1,y1,"#112b36dc",w+1.6);
                line(c,x0,y0,x1,y1,color,w);
            }
            for(const z of this.index.values()){
                const x=ox+z.x*k,y=ty+z.y*k;
                if(x<-k||x>this.w+k||y<-k||y>this.h+k)continue;
                if(!z.sight&&k>30){
                    hex(c,x,y,k);
                    c.strokeStyle="#04162344";c.lineWidth=1;c.stroke();
                }
                if(z.id===this.pin||z.id===this.hover){
                    hex(c,x,y,k*.94);c.fillStyle="#fff4cc30";c.fill();
                    c.strokeStyle=z.id===this.pin?"#ffda80":"#fcfff7cc";c.lineWidth=2;c.stroke();
                }
                if(this.layers.goods&&z.deposit){
                    const d=clamp(k*.27,3.4,10);
                    patch(c,[x,y-d,x+d,y,x,y+d,x-d,y],"#ffe39a");
                    c.strokeStyle="#182536";c.lineWidth=1.3;c.stroke();
                }
                if(this.layers.arena && z.arena && k>=11){
                    c.save();
                    for(let i=0;i<6;i++)if(z.near[i]?.arena!==z.arena){
                        const a=vertex[i],b=vertex[(i+1)%6],u=x+a[0]*k,v=y+a[1]*k;
                        const vx=x+b[0]*k,vy=y+b[1]*k;
                        line(c,u,v,vx,vy,"#162334bb",3.9);
                        c.setLineDash([5,3]);line(c,u,v,vx,vy,"#ffefbe",1.8);c.setLineDash([]);
                    }
                    c.restore();
                }
                if(z.city||z.unit||z.forces.length||z.battle||z.wall||z.point)cells.push({x,y,z});
            }
        }
        const tactical=k>=26 && this.data.battles.some(b=>b.units.length||b.walls.length);
        this.labels=[];
        if(tactical)for(const {z,x,y} of cells)if(z.wall)this.walls(c,z,x,y,k);
        for(const {z,x,y} of cells){
            if(z.unit&&tactical||z.fog)continue;
            if(this.layers.forces&&z.forces.some(f=>f.operation)){
                const ray=clamp(k*.47,6,17);
                disc(c,x,y,ray,"#f3ce7930","#ffe5a4",1.45);
            }
            if(z.city){
                const radius=clamp(k*.29,4.5,8);
                disc(c,x,y,radius+1.8,"#142532","#faf2d9",1.2);
                disc(c,x,y,radius-.2,this.hooks.color(z.city.seat));
                if(z.city.occupied||z.city.besieged){
                    const halo=radius+3.7;
                    c.save();
                    c.beginPath();c.arc(x,y,halo,0,tau);
                    c.strokeStyle="#1c2733";c.lineWidth=3.4;c.stroke();
                    c.strokeStyle=z.city.besieged?"#ff8062":"#f7c167";c.lineWidth=2;
                    c.setLineDash([halo*tau/12,halo*tau/24]);c.stroke();
                    c.restore();
                    if(z.city.occupied&&Number.isInteger(z.city.original)&&z.city.original>=0&&z.city.original!==z.city.seat){
                        c.beginPath();c.arc(x,y,radius-.2,tau*.125,tau*.625);c.closePath();
                        c.fillStyle=this.hooks.color(z.city.original);c.fill();
                        line(c,x-radius*.68,y-radius*.68,x+radius*.68,y+radius*.68,"#142532",1);
                    }
                }
                if(z.city.capital)disc(c,x,y,radius*.42,"#fff9dd");
            }else if(this.layers.forces&&z.forces.length&&!z.battle&&(!tactical||!z.wall)){
                const a=z.forces[0],d=clamp(k*.28,3,11);
                c.beginPath();
                if(a.kind==="air")patch(c,[x,y-d,x+d,y+d,x,y+d*.4,x-d,y+d],this.hooks.color(a.seat));
                else patch(c,[x-d,y-d,x+d,y-d,x+d,y+d*.5,x,y+d*1.18,x-d,y+d*.5],this.hooks.color(a.seat));
                c.lineWidth=k>22?1.7:1.1;c.strokeStyle="#061824";c.stroke();
                if(d>8&&a.kind!=="air"&&a.count!=null){
                    c.font="600 11px system-ui";c.fillStyle="#fff";c.textAlign="center";
                    c.strokeStyle="#14243194";c.lineWidth=2;c.strokeText(a.count,x,y+3);
                    c.fillText(a.count,x,y+3);
                }
            }
        }
        if(tactical)for(const {z,x,y} of cells)if(z.unit)this.token(c,z,x,y,k);
        for(const {z,x,y} of cells)if(z.battle&&(!tactical||!z.unit)){
            disc(c,x,y,16,"#271812b0","#ffcc7b",1);
            disc(c,x,y,12,"#b94f38","#ffe5a9",1.4);
            line(c,x-5,y-6,x+5,y+6,"#fff2d5",2);
            line(c,x-5,y+6,x+5,y-6,"#fff2d5",2);
            line(c,x+1,y+6,x+5,y+2,"#fff2d5",1.2);
            line(c,x-1,y+6,x-5,y+2,"#fff2d5",1.2);
            this.labels.push([x-17,y-17,x+17,y+17]);
        }
        if(this.layers.arena&&k>=12)for(const {z,x,y} of cells)if(z.point){
            const size=clamp(k*.28,6,15),tx=x+size*.25,ty=y-(z.unit||z.battle?clamp(k*.39,12,24):size*.05);
            line(c,tx,ty+2,tx,ty-size*1.1,"#0a1926",3.5);
            line(c,tx,ty+2,tx,ty-size*1.1,"#fff6dc",1.5);
            patch(c,[tx,ty-size,tx+size*1.14,ty-size*.73,tx,ty-size*.28],
                z.point.holder>=0?this.hooks.color(z.point.holder):"#9ba8b3");
            c.strokeStyle="#fff4c5";c.lineWidth=1.45;c.stroke();
            this.labels.push([tx-2,ty-size-2,tx+size*1.2,ty+2]);
        }
        if(this.layers.names&&!tactical){
            cells.filter(a=>a.z.city).sort((a,b)=>+b.z.city.capital-+a.z.city.capital).forEach(({x,y,z})=>{
                const a=z.city;
                if(!a.name||k<8&&!a.capital)return;
                const size=clamp(k*.67,10,13);
                c.font=(a.capital?"620 ":"500 ")+size+"px system-ui,sans-serif";
                const caption=(a.capital?"★  ":"")+a.name;
                const width=Math.min(175,c.measureText(caption).width+14),height=size+8;
                const u=x-width/2,v=y-(z.battle?21:a.occupied||a.besieged?15:10)-height;
                if(u<0||v<0||u+width>this.w||this.labels.some(([l,t,r,b])=>u<r+3&&v<b+3&&u+width>l-3&&v+height>t-2))return;
                this.labels.push([u,v,u+width,v+height]);
                c.beginPath();c.roundRect(u,v,width,height,4);c.fillStyle="#0d202eee";c.fill();
                c.strokeStyle=this.hooks.color(a.seat);c.lineWidth=1;c.stroke();
                c.fillStyle=a.capital?"#ffe7b4":"#f5f9f5";c.textAlign="center";c.fillText(caption,x,v+size+2,width-8);
            });
        }
    }
    walls(c,z,x,y,k){
        const wall=z.wall,ratio=wall.health,known=Number.isFinite(ratio);
        hex(c,x,y,k*.89);
        c.strokeStyle=!known?"#899ca4":ratio<1?"#992e19":"#1b304bba";c.lineWidth=3.6;c.stroke();
        c.strokeStyle=!known?"#899ca4":ratio<1?"#ff8b5c":"#fff2c6";c.setLineDash([k*.058,k*.06]);
        c.lineWidth=2.4;c.stroke();c.setLineDash([]);
        if(k>37&&!z.unit){
            c.fillStyle="#152737db";
            const w=Math.min(k*.65,42);
            c.fillRect(x-w/2,y-8,w,16);
            c.font="600 10px monospace";c.textAlign="center";
            c.fillStyle=known&&ratio<1?"#ffae86":"#fff1d9";c.fillText(known?Math.round(100*ratio)+"%":"—",x,y+3);
        }
    }
    token(c,z,x,y,k){
        const u=z.unit,r=Math.min(k*.34,25),name=this.hooks.unit(u.unit);
        disc(c,x,y,r+1.4,"#0c1923","#f9ebc4",1.4);
        disc(c,x,y,r-.65,this.hooks.color(u.seat));
        c.fillStyle="#162534a8";c.beginPath();c.arc(x,y,r-.5,0,tau);c.fill();
        const label=z.units?.length>1?z.units.length+" units":k<44?"E"+u.seat:name;
        c.font="600 "+clamp(k*.186,8,12)+"px system-ui,sans-serif";
        c.textAlign="center";c.fillStyle="#fff";c.fillText(label,x,y+3,r*1.72);
        if(u.health!=null&&z.units.length===1){
            const w=r*1.65;line(c,x-w/2,y+r,x+w/2,y+r,"#07151f",5);
            line(c,x-w/2,y+r,x-w/2+w*u.health,y+r,u.health>.6?"#7dffbe":"#ffad76",2.8);
        }
    }
    hit(x,y){
        if(!this.data||!this.cam)return -1;
        const {width:w,height:h,wrap}=this.data,k=this.cam.k;
        const px=(x-this.w/2)/k+this.cam.x,py=(y-this.h/2)/k+this.cam.y;
        const r0=h-1-Math.round((py-R)/H);
        let best=-1,dist=.337;
        for(let r=Math.max(0,r0-1);r<=Math.min(h-1,r0+1);r++){
            const d=px-.5-(r&1)*.5,u=Math.round(d);
            if((!wrap||this.home)&&(u<0||u>=w))continue;
            const x0=Math.abs(d-u),y0=Math.abs(py-((h-1-r)*H+R));
            const v=x0*x0+y0*y0;
            if(x0<=.5&&y0<=R*(1-x0)&&v<dist){best=r*w+mod(u,w);dist=v;}
        }
        return this.index.has(best)?best:-1;
    }
    pick(id){
        this.pin=this.index.has(id)?id:-1;
        this.hooks.pick(this.index.get(this.pin)||null);this.hooks.tip(null);this.draw();
    }
    bind(){
        const el=this.canvas,at=e=>{
            const rect=el.getBoundingClientRect();return [e.clientX-rect.left,e.clientY-rect.top];
        };
        const gap=()=>{
            const [p,q]=this.pointers.values();return [Math.hypot(p[0]-q[0],p[1]-q[1]),(p[0]+q[0])/2,(p[1]+q[1])/2];
        };
        el.addEventListener("wheel",e=>{
            if(!this.cam)return;
            e.preventDefault();this.hooks.tip(null);
            this.zoom(Math.exp(clamp(-e.deltaY*(e.deltaMode===1?.09:.002),-.5,.5)),...at(e));
        },{passive:false});
        el.addEventListener("pointerdown",e=>{
            if(!this.cam||e.button!==0)return;
            el.setPointerCapture(e.pointerId);
            this.pointers.set(e.pointerId,at(e));
            this.hooks.tip(null);this.hover=-1;
            this.drag=this.pointers.size===1?at(e):null;
            el.classList.add("moving");
        });
        el.addEventListener("pointermove",e=>{
            if(!this.cam)return;
            const a=at(e),p=this.pointers.get(e.pointerId);
            if(!p){
                if(e.pointerType==="touch"||this.pointers.size)return;
                this.hover=this.hit(...a);this.hooks.tip(this.index.get(this.hover)||null,...a);this.draw();return;
            }
            if(this.pointers.size===2){
                const [old]=gap();this.pointers.set(e.pointerId,a);
                const [dist,x,y]=gap();
                if(old>2&&dist>2)this.zoom(dist/old,x,y);
                return;
            }
            if(this.drag&&Math.hypot(a[0]-this.drag[0],a[1]-this.drag[1])<4)return;
            this.drag=null;this.pointers.set(e.pointerId,a);
            this.cam.x-=(a[0]-p[0])/this.cam.k;this.cam.y-=(a[1]-p[1])/this.cam.k;
            this.home=false;this.draw();
        });
        const end=e=>{
            if(!this.pointers.has(e.pointerId))return;
            if(e.type==="pointerup"&&this.drag)this.pick(this.hit(...at(e)));
            this.pointers.delete(e.pointerId);this.drag=null;
            if(!this.pointers.size)el.classList.remove("moving");
        };
        for(const kind of ["pointerup","pointercancel","lostpointercapture"])el.addEventListener(kind,end);
        el.addEventListener("pointerleave",()=>{this.hover=-1;this.hooks.tip(null);this.draw();});
    }
}
window.WatchAtlas=Atlas;
})();
