'use strict';
const vm=require('node:vm'),fs=require('node:fs');const nodes=new Map();
class Node{constructor(){this.children=[];this.dataset={};this.style={};this.listeners={};this.value=0;}setAttribute(k,v){this[k]=v;}append(...v){this.children.push(...v);}replaceChildren(...v){this.children=v;}addEventListener(k,v){this.listeners[k]=v;}pause(){this.paused=true;}async play(){this.paused=false;}showModal(){this.open=true;}close(){this.open=false;this.listeners.close?.();}getBoundingClientRect(){return {left:0,width:1000};}}
for(const m of fs.readFileSync('src/Cratebase.Server/Web/index.html','utf8').matchAll(/\bid="([^"]+)"/g))nodes.set(m[1],new Node());
let polls=0;const context=vm.createContext({console,Math,Number,$:id=>nodes.get(id),document:{createElementNS:()=>new Node()},action:(id,f)=>nodes.get(id).onclick=f,roomSource:0,room:{track:{bpm:120}},following:true,audio:{paused:false,src:'room.mp3',volume:.8,pause(){this.paused=true;},async play(){this.paused=false;}},pollRoom:async()=>polls++,apiFor:async()=>{},command:async()=>{},url:x=>x,message(){},setInterval(){}});
vm.runInContext(fs.readFileSync('src/Cratebase.Server/Web/automix.js','utf8'),context);const run=s=>vm.runInContext(s,context);function check(v,s){if(!v)throw Error(s);console.log('PASS: '+s);}
(async()=>{
 run("mixData={plan:{key:'mix',trackId:1,nextTrackId:2,bpmA:120,bpmB:120,gridAMs:137,gridBMs:223,tempo:1,markers:{startMs:10000,tradeMs:15000,endMs:20000,incomingMs:5000}},durationA:180000,durationB:180000,waveA:[[.3,.2,.1]],waveB:[[.2,.1,.3]]};mixDraft={...mixData.plan.markers};mixZoom=8;mixDraw()");
 check(run("mixSnap(1100,'A')")===1137&&run("mixSnap(1100,'B')")===1223,'Each lane snaps to its own analyzed beat origin');check(run("mixSnap(1100,'A',true)")===1100,'Shift keeps marker placement free');
 check(nodes.get('mixOverviewA').children.length>2&&nodes.get('mixOverviewB').children.length>2,'Overview waveforms expose both full tracks and the zoom viewport');
 nodes.get('mixOverviewA').onclick({currentTarget:nodes.get('mixOverviewA'),clientX:800});check(run('mixOffset')>100000,'Overview click moves the detailed waveform to the selected area');
 await nodes.get('previewMix').onclick();check(run('following')===false&&run('audio.paused'),'Transition preview pauses local room audio without changing the shared room');await nodes.get('stopMixPreview').onclick();check(run('following')&&polls===1,'Stopping preview returns to shared-room playback');
 run("following=false;audio.paused=false;mixReturn=null");await nodes.get('previewMix').onclick();await nodes.get('stopMixPreview').onclick();check(!run('audio.paused')&&!run('following'),'Private playback also resumes after transition preview');
})().catch(e=>{console.error(e);process.exitCode=1;});
