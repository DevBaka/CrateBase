'use strict';
const vm=require('node:vm'),fs=require('node:fs');
const nodes=new Map(),storage=new Map(),posts=[],timers=new Map();let timerId=0,fail=false;
class Node{constructor(){this.children=[];this.value='';this.disabled=false;this.textContent='';}set id(id){nodes.set(id,this);}append(...children){this.children.push(...children);}replaceChildren(...children){this.children=children;}setAttribute(){}addEventListener(){}checkValidity(){return this.type!=='number'||this.value===''||Number.isFinite(Number(this.value))&&Number(this.value)>=Number(this.min)&&Number(this.value)<=Number(this.max);}}
const html=fs.readFileSync('src/Cratebase.Server/Web/index.html','utf8');for(const m of html.matchAll(/\bid="([^"]+)"/g))nodes.set(m[1],new Node());
let selected={id:1,durationMs:10000},source=0,editable=true;
const context=vm.createContext({console,Map,Date,Number,Object,Math,performance,roomReceivedAt:performance.now(),sessionStorage:{getItem:k=>storage.get(k),setItem:(k,v)=>storage.set(k,v)},localStorage:{getItem:()=>null,setItem(){}},operationId:()=> 'client-id',$:id=>nodes.get(id),el:()=>new Node(),action:(id,fn)=>nodes.get(id).onclick=fn,document:{createElementNS:()=>new Node()},audio:{currentTime:0,addEventListener(){}},following:false,previewTrack:null,room:null,roomSource:-1,playerSource:()=>source,playerTarget:()=>selected,location:{},message(){},time:()=>'',url:()=>'',command:async()=>{},request:async()=>{},setInterval(){},clearTimeout:id=>timers.delete(id),setTimeout:fn=>{timers.set(++timerId,fn);return timerId;},apiFor:async(index,path,method,body)=>{if(method==='POST'){if(fail)throw Error('Offline');posts.push({index,path,body});return {};}return {track:{...selected,genre:'Techno',rating:3,bpm:128},editable,cues:[],wave:null,pending:false};}});
vm.runInContext(fs.readFileSync('src/Cratebase.Server/Web/player-tools.js','utf8'),context);
const run=s=>vm.runInContext(s,context),tick=()=>new Promise(r=>setImmediate(r));
function check(value,text){if(!value)throw Error(text);console.log('PASS: '+text);}
(async()=>{
 await run('refreshTrackTools()');check(nodes.get('meta-genre').value==='Techno'&&!nodes.get('meta-genre').disabled,'Inline metadata initializes from the current track');
 nodes.get('meta-genre').value='Hard Techno';nodes.get('meta-genre').oninput();check(posts.length===0,'Typing is debounced before autosave');
 selected={id:2,durationMs:10000};source=1;await run('refreshTrackTools(true)');await tick();
 check(posts[0].index===0&&posts[0].path==='track-tools?track=1'&&posts[0].body.metadata.genre==='Hard Techno','Track changes flush edits to their captured original track and source');
 check(nodes.get('meta-genre').value==='Techno','New track fields do not inherit the previous draft');
 nodes.get('meta-comment2').value='Basswechsel';nodes.get('meta-comment2').oninput();for(const fn of [...timers.values()])fn();timers.clear();await tick();
 check(posts.at(-1).index===1&&posts.at(-1).body.metadata.comment2==='Basswechsel'&&Object.keys(posts.at(-1).body.metadata).length===1,'Autosave sends only the changed field and preserves unrelated metadata');
 fail=true;nodes.get('meta-comment').value='Unsaved';nodes.get('meta-comment').oninput();nodes.get('meta-comment').onblur();await tick();check(nodes.get('metadataStatus').textContent.includes('Nicht gespeichert'),'Failed saves remain visible');
 fail=false;nodes.get('meta-comment').onblur();await tick();check(posts.at(-1).body.metadata.comment==='Unsaved'&&nodes.get('metadataStatus').textContent==='Gespeichert.','A failed draft can be retried without losing the text');
 selected={id:3,durationMs:10000};editable=false;await run('refreshTrackTools(true)');check(nodes.get('meta-bpm').disabled&&nodes.get('metadataStatus').textContent.includes('Nur lesen'),'Read-only invitations cannot edit inline metadata');
 run('following=true;room={positionMs:30000,playing:true,track:{durationMs:100000}};roomReceivedAt=performance.now()-1500;audio.currentTime=2');
 check(run('toolPosition()')>=31500&&run('toolPosition()')<32500,'Waveform marker advances from the authoritative room clock even when browser audio is paused');
 check(html.indexOf('id="playerWave"')>html.indexOf('id="playerTimeline"')&&html.indexOf('id="trackMetadata"')>html.indexOf('id="playerWave"')&&html.indexOf('id="trackMetadata"')<html.indexOf('id="queueUrl"'),'Waveform replaces the timeline and metadata precedes the download-link field');
})().catch(e=>{console.error(e);process.exitCode=1;});
