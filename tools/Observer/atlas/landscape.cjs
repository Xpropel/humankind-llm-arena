'use strict';
const zlib=require('node:zlib');

// Produce a pair of static PNGs from the numeric survey. No input files or paths.
module.exports=function renderLandscape(atlas){
const {w:W,h:H,cells:C,types,stagger,rivers,ridges}=atlas;
const S=32,h=Math.sqrt(.75),R=1/Math.sqrt(3),height=(H-1)*h+2*R;
const A=Math.round((W+.5)*S),B=Math.round(height*S),N=A*B;
if(N>20000000)throw new Error('image size');
const clamp=(v,a=0,b=1)=>v<a?a:v>b?b:v,smooth=v=>v*v*(3-2*v),ramp=(x,a,b)=>smooth(clamp((x-a)/(b-a)));
const index=(x,y)=>y*A+x;
const point=i=>[S*(i%W+.5+(((i/W|0)&1)^stagger)*.5),S*((H-1-(i/W|0))*h+R)];
// The projection stays fixed as a tile changes. Keep vegetation local to a
// single cell so it cannot move a tree, river or shadow on the other coast.
const layout=Math.imul(W,73856093)^Math.imul(H,19349663)^Math.imul(stagger,83492791);
function streamFor(layer,cell=0){
 let state=(layout^layer^Math.imul(cell+1,0x9e3779b1))||1;
 return ()=>{state^=state<<13;state^=state>>>17;state^=state<<5;return(state>>>0)/4294967296};
}
const rand=streamFor(0x318ab155);
const noiseGrid=Float32Array.from({length:512*512},()=>rand()*2-1);
function noise(x,y){
 const ix=Math.floor(x),iy=Math.floor(y),fx=smooth(x-ix),fy=smooth(y-iy);
 const row=(iy&511)<<9,row2=((iy+1)&511)<<9,j=ix&511,k=(ix+1)&511;
 return (noiseGrid[row+j]*(1-fx)+noiseGrid[row+k]*fx)*(1-fy)+(noiseGrid[row2+j]*(1-fx)+noiseGrid[row2+k]*fx)*fy;
}
const hex=x=>[x>>16,x>>8&255,x&255],mix=(u,v,p)=>u.map((x,i)=>x+(v[i]-x)*p);
const grass=[0xabb4a1,0x85a555,0x81a67d,0xabb958,0x80ac48,0xc6b464,0x9eae62,0xc4905f,0xdfb86d,0x91a775].map(hex);
const wood=[0x647e71,0x366337,0x315d4b,0x4c7333,0x23623c,0x6c8135,0x497344,0x947244,0xa29137,0x466b42].map(hex);
const M=C.length;
// Bathymetry is interpolated for the background only. Tile identity stays native.
let depth=C.map(t=>t[3]?Math.min(t[2],3):3.8);
for(let s=0;s<4;s++){
 const d=depth;
 depth=C.map((t,i)=>t[3]?.28*depth[i]+.72*t[6].reduce((sum,j)=>sum+d[j],0)/Math.max(t[6].length,1):3.8);
}
const palette=C.map((t,i)=>{
 const [zone,k,level,water,river,b]=t, name=types[k],f=rand(),arctic=b===0;
 let land=grass[b],mount=0;
 if(name==='Forest')land=wood[b];
 else if(name==='WoodLand')land=mix(wood[b],land,.28);
 else if(name==='DryGrass')land=mix(land,hex(0xc0ac59),b===0?.08:b===2?.16:.5);
 else if(name==='RockyField')land=mix(land,hex(0x9f8766),.62);
 else if(name==='Sterile')land=mix(land,hex(arctic?0xc4c3b0:0xd6ae79),.72);
 else if(name==='StoneField')land=mix(land,hex(0xaa916d),.54);
 else if(name==='Mountain'||name==='MountainSnow'){mount=name==='MountainSnow'?1.25:1;land=mix(land,hex(0x9a9182),.78)}
 if(water)land=hex(level<=1?0x0a3657:level===2?0x13597d:0x24899c);
 return [...land.map(v=>v+(f-.5)*14),water?depth[i]:level,1-water,mount,arctic?1:b===2?.36:0];
});
const p=Float32Array.from(palette.flat()),relief=new Float32Array(N),shore=new Float32Array(N),peak=new Float32Array(N),texture=new Uint8ClampedArray(3*N);
function rgb(at,r,g,b){const o=at*3;texture[o]=r;texture[o+1]=g;texture[o+2]=b}
function tint(at,col,a){grad(at,...col,a)}
function grad(at,r,g,b,a){const o=at*3,f=1-a;texture[o]=texture[o]*f+r*a;texture[o+1]=texture[o+1]*f+g*a;texture[o+2]=texture[o+2]*f+b*a}
function weighted(key,ia,ib,ic,id,a,b,c,d){return p[ia+key]*a+p[ib+key]*b+p[ic+key]*c+p[id+key]*d}

function projection(){
 for(let py=0;py<B;py++){
  const y=(py+.5)/S;
  for(let px=0;px<A;px++){
   const i=index(px,py),x=(px+.5)/S;
   const slow=noise(x*.64+5,y*.64),chunk=noise(x*1.58,y*1.58+13),f3=noise(x*3.45+3,y*3.45+1),f4=noise(x*7.9,y*7.9),f5=noise(x*16.3,y*16.3);
   const dx=.147*chunk+.085*f3+.033*f4+.014*f5;
   const dy=.16*noise(x*1.37-85,y*1.37)+.078*noise(x*3.62+4,y*3.62)+.035*noise(x*8.1+5,y*8.1-4)+.014*noise(x*16.3+8,y*16.3+11);
   const fr=clamp(H-1-(y-R+dy)/h,0,H-1.000001),r0=fr|0,r1=r0+1;
   const sx0=clamp(x-.5+dx-((r0&1)^stagger)*.5,0,W-1.000001),sx1=clamp(x-.5+dx-((r1&1)^stagger)*.5,0,W-1.000001);
   const ia=(r0*W+(sx0|0))*7,ib=ia+7,ic=(r1*W+(sx1|0))*7,id=ic+7;
   const sy=smooth(fr-r0),f0=smooth(sx0-(sx0|0)),f1=smooth(sx1-(sx1|0));
   const a=(1-sy)*(1-f0),b=(1-sy)*f0,c=sy*(1-f1),d=sy*f1;
   const l=weighted(4,ia,ib,ic,id,a,b,c,d),mt=weighted(5,ia,ib,ic,id,a,b,c,d),cold=weighted(6,ia,ib,ic,id,a,b,c,d);
   const e=weighted(3,ia,ib,ic,id,a,b,c,d);
   const fb=slow*.54+chunk*.32+f3*.25+f4*.14+f5*.065,dark=rand()-.5;
   shore[i]=l;peak[i]=mt;
   if(l<.48){
     const sh=clamp(.85*ramp(e+fb*.22,1.15,4)+l*.8);
     const streak=noise(x*5+fb*2,y*27+x*.6)*2.4+dark*3;
     const shoals=sh*sh*(.94+.11*f3+.06*f4);
     const fractal=slow*3+chunk*1.6+f3*1.4+streak,wave=Math.sin((py+f4*.36+2*chunk)*2.6);
     const blend=ramp(e+.23*fb+noise(x*.16,y*.14)*.18,1,2.7);
     rgb(i,7+blend*8+53*shoals+fractal,39+blend*39+91*shoals+fractal+wave,69+blend*45+62*shoals+fractal+wave);
     if(l>.21){
      const coast=clamp((l-.21)*3.7);
      grad(i,111+fb*8,207+fb*17,197+fb*16,coast*.68);
      const surf=ramp(l+.025*f5,.414,.495);
      if(surf>0)grad(i,239,252,228,surf*.95);else if(l>.248&&l<.283)grad(i,180,236,221,.12+.12*f4);
     }
     relief[i]=0;continue;
   }
   const rough=.14+.055*e+mt*1.45;
   const crag=Math.abs(noise(x*2.14+f3*.36,y*2.14+chunk*.42))*.57+Math.abs(noise(x*5.3+f4*.4,y*5.3))*.25+Math.abs(f4)*.13+Math.abs(f5)*.055;
   const hill=fb*.26+(.38-crag)*(.16+rough*.35)+f4*.025+f5*.014;
   const alt=Math.max(.018,(e-3.9)*.115+hill*rough+mt*.96+.15);
   relief[i]=alt*ramp(l,.39,.86)+dark*.014;
   const u=weighted(0,ia,ib,ic,id,a,b,c,d),v=weighted(1,ia,ib,ic,id,a,b,c,d),w=weighted(2,ia,ib,ic,id,a,b,c,d);
   const grain=12*slow+10*chunk+6*f3+4*f4+4*f5+dark*16;
   const season=noise(x*.18,y*.18)*14;
   rgb(i,u+grain+season,v+grain+4.4*slow,w+grain*.82-season*.2);
   if(l<.88)grad(i,214+grain,189+grain*.7,126+grain*.8,clamp((.86-l)*3.25)*.95);
   const cliff=ramp(mt+crag*.18,.25,.82);
   if(cliff>0)grad(i,143+grain,139+grain,122+grain,cliff*.66);
   const snow=ramp(alt+mt*.4+fb*.22+cold*1.22,1.73,2.18);
   if(snow>0)grad(i,224+fb*8,232+fb*9,229+fb*11,snow);
  }
 }

 for(let y=3;y<B-3;y++)for(let x=3;x<A-3;x++){
   const i=y*A+x,o=i*3;if(shore[i]<.48)continue;
   const nx=(relief[i+2]-relief[i-2])*.72+(relief[i+1]-relief[i-1])*.28;
   const ny=(relief[i+2*A]-relief[i-2*A])*.72+(relief[i+A]-relief[i-A])*.28;
   let z=relief[i],shadow=0;
   for(let k=3;k<29;k+=4){
     if(x<k||y<k)break;
     const delta=relief[i-k*(A+1)]-z-k*.025;
     if(delta>shadow)shadow=delta;
   }
   const sl=Math.hypot(nx,ny),light=clamp((nx*.67+ny*.75)*1.52/(.57+sl),-.53,.47);
   const diffuse=clamp(1+light*(.78+peak[i]*.58)-Math.min(.36,shadow*.47)-clamp(sl-.22)*.13,.43,1.53),f=clamp(1-diffuse)*.32;
   texture[o]=texture[o]*diffuse+6*f;
   texture[o+1]=texture[o+1]*diffuse+23*f;
   texture[o+2]=texture[o+2]*diffuse+48*f;
 }
}
function dab(cx,cy,w,k,col,alpha){
 const x0=Math.max(0,Math.floor(cx-w)),x1=Math.min(A-1,Math.ceil(cx+w));
 const y0=Math.max(0,Math.floor(cy-k)),y1=Math.min(B-1,Math.ceil(cy+k));
 for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++){
  const u=(x-cx)/w,v=(y-cy)/k,d=u*u+v*v;
  if(d<1)tint(y*A+x,col,alpha*Math.min(1,(1-d)*1.7));
 }
}
const ink=hex(0x192d27),lightRock=hex(0xd8c5a2);
function ridgelines(){
 for(const [i,...adj] of ridges)for(const n of adj){
   const [x,y]=point(i),[u,v]=point(n),dx=(u-x)/S,dy=(v-y)/S;
   if(Math.abs(dx)>1.2||Math.abs(dy)>1.2||C[n][3]||C[i][3]||C[i][2]<C[n][2])continue;
   const cx=(x+u)*.5,cy=(y+v)*.5;
   const bright=dx+dy<-.1;
   for(let k=-9;k<10;k++){
    const r=noise(cx*.5,k*.32+cy)*1.6,xx=cx-dy*k+dx*r,yy=cy+dx*k+dy*r;
    dab(xx+dx,yy+dy,2,2,ink,.24);
    dab(xx-dx,yy-dy,1.3,1.3,lightRock,bright?.47:.19);
   }
 }
}
function vegetation(){
 const trees=[];
 for(let i=0;i<M;i++){
   const t=C[i];if(t[3])continue;
   const rand=streamFor(0x7a61d06b,i);
   const type=types[t[1]],forest=type==='Forest',bi=t[5],count=forest?45:type==='WoodLand'?23:type==='Prairie'?5:type==='StoneField'||type==='RockyField'?7:type==='DryGrass'?3:0;
   const [cx,cy]=point(i);
   for(let k=0;k<count;k++){
    const a=rand()*6.28,len=Math.sqrt(rand())*S*.61;
    let x=cx+len*Math.cos(a),y=cy+len*Math.sin(a);
    if(x<4||x>A-4||y<5||y>B-4||shore[(y|0)*A+(x|0)]<.86)continue;
    if(!forest && (type==='RockyField'||type==='StoneField')&&rand()>.19){
     const r=rand()*1.8+.5;dab(x+.6*r,y+.45*r,r*1.4,r,ink,.54);dab(x,y,r,r*.72,lightRock,.82);continue;
    }
    if(!forest&&noise(x*.12,y*.12)<-.25)continue;
    const c=wood[bi],v=rand()*34-8,sz=(forest||type==='WoodLand'?1.4+rand()*2.4:1.1+rand()*1.6);
    const crown=c.map(q=>clamp(q+v,0,255));trees.push({x,y,s:sz,c:crown,fir:bi===2||bi===0});
   }
 }
 trees.sort((a,b)=>a.y-b.y);
 for(const {x,y,s,c,fir} of trees){
   dab(x+s*.76,y+s*.45,s*1.65,s*.85,ink,.60);
   if(fir){
    for(let k=0;k<3;k++){
     let r=s*(1-.21*k);dab(x,y-k*s*.58,r,r*.82,c,.95);
     dab(x-r*.25,y-k*s*.58-r*.26,r*.48,r*.6,[c[0]+26,c[1]+33,c[2]+11],.72);
    }
   }else{
     dab(x,y-s*.35,s*1.16,s*1.03,ink,.68);dab(x-.14*s,y-.67*s,s,s*.84,c,1);
     dab(x-.41*s,y-.92*s,s*.61,s*.45,[c[0]+45,c[1]+53,c[2]+21],.75);
   }
 }
}

function hydrology(){
 const rand=streamFor(0x2e14c61d);
 const down=new Map(rivers.map(v=>[v[0],v[1]])), upstream=new Map(), loads=new Uint16Array(M);
 for(const [i,j] of down){
  if(!upstream.has(j))upstream.set(j,[]);upstream.get(j).push(i);
  const seen=new Set();
  for(let n=i;down.has(n)&&!seen.has(n);n=down.get(n)){seen.add(n);loads[n]++}
 }
 const loc=C.map((_,i)=>{let [x,y]=point(i);return [x+(rand()-.5)*9,y+(rand()-.5)*9]});
 let stream=[];
 for(const [i,j] of down){
  const [x,y]=loc[i],[u,v]=loc[j],dx=u-x,dy=v-y;
  if(Math.abs(dx)>S*1.8||Math.abs(dy)>S*1.8)continue;
  let [px,py]=loc[upstream.get(i)?.[0]??i],[fx,fy]=loc[down.get(j)??j];
  // A predecessor across the seam cannot define a curve through the whole image.
  if(Math.abs(px-x)>S*1.8){px=x;py=y}
  if(Math.abs(fx-u)>S*1.8){fx=u;fy=v}
  const w=1.05+.36*Math.sqrt(loads[i]),k=loads[j]?1.05+.36*Math.sqrt(loads[j]):w*1.3;
  const cx=x+(u-px)*.18,cy=y+(v-py)*.18,bx=u-(fx-x)*.18,by=v-(fy-y)*.18;
  const curve=(streamFor(0x6e51a912,i)()-.5)*6;
  for(let q=0;q<=54;q++){
   let t=q/54,o=1-t;
   const offset=Math.sin(t*Math.PI)*(Math.sin(t*Math.PI*2)*curve+noise(t*4.1,i)*1.65);
   const xx=o*o*o*x+3*o*o*t*cx+3*o*t*t*bx+t*t*t*u-dy*offset/S;
   const yy=o*o*o*y+3*o*o*t*cy+3*o*t*t*by+t*t*t*v+dx*offset/S;
   if(xx<0||yy<0||xx>=A||yy>=B||shore[(yy|0)*A+(xx|0)]<.28)continue;
   stream.push([xx,yy,o*w+t*k]);
  }
 }
 for(const [width,color,opacity,offset] of [[2.8,0x397852,.11,.7],[1.58,0x223e49,.47,.35],[1.14,0x347c93,.94,0],[.64,0x74c2ca,.85,-.2]]){
   const c=hex(color);for(const [x,y,w] of stream)dab(x+offset,y+offset,w*width,w*width,c,opacity);
 }
}
const table=Array.from({length:256},(_,i)=>{for(let j=0;j<8;j++)i=i&1?0xedb88320^(i>>>1):i>>>1;return i>>>0});
function chunk(label,d){
 const c=Buffer.alloc(12+d.length);c.writeUInt32BE(d.length);c.write(label,4);d.copy(c,8);let crc=-1;
 for(let i=4;i<c.length-4;i++)crc=table[(crc^c[i])&255]^(crc>>>8);
 c.writeUInt32BE((crc^-1)>>>0,c.length-4);return c;
}
function encode(step){
 const w=Math.floor(A/step),h=Math.floor(B/step),buf=Buffer.alloc((w*3+1)*h),hdr=Buffer.alloc(13);
 hdr.writeUInt32BE(w);hdr.writeUInt32BE(h,4);hdr[8]=8;hdr[9]=2;
 let j=0;
 for(let y=0;y<h;y++){
  buf[j++]=1;
  let prior=[0,0,0];
  for(let x=0;x<w;x++)for(let k=0;k<3;k++){
   let v=0;
   for(let b=0;b<step;b++)for(let a=0;a<step;a++)v+=texture[((y*step+b)*A+x*step+a)*3+k];
   v=Math.round(v/(step*step));buf[j++]=v-prior[k];prior[k]=v;
  }
 }
 const png=Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',hdr),chunk('IDAT',zlib.deflateSync(buf,{level:4})),chunk('IEND',Buffer.alloc(0))]);
 return png;
}
projection();ridgelines();vegetation();hydrology();
return {'relief.png':encode(1),'preview.png':encode(4)};
};
