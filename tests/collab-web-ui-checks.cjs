'use strict';
// Exercise the shipped browser script with a small DOM/fetch fixture; no browser installs or real library data.
const vm=require('node:vm'),fs=require('node:fs'),crypto=require('node:crypto');
const elements=new Map();
class Element {
 constructor(tag,id){this.tag=tag;this.children=[];this.attributes={};this.style={};this.dataset={};this.classNames=new Set();this.classList={toggle:(n,on)=>{if(on)this.classNames.add(n);else this.classNames.delete(n);}};this.value='';this.hidden=false;this.listeners={};this.textContent='';if(id)this.id=id;}
 set id(value){this._id=value;elements.set(value,this);}get id(){return this._id;}
 append(...nodes){for(const node of nodes){if(node.parentElement)node.parentElement.children=node.parentElement.children.filter(n=>n!==node);node.parentElement=this;this.children.push(node);}}
 querySelectorAll(selector){const all=this.children.flatMap(n=>[n,...n.querySelectorAll(selector)]);return all.filter(n=>selector.includes('data-flag^')?n.dataset.flag?.startsWith('custom'):selector==='.tag-submenu'?n.className==='tag-submenu':false);}
 after(node){const parent=this.parentElement;if(parent){node.parentElement=parent;parent.children.splice(parent.children.indexOf(this)+1,0,node);}}
 remove(){if(this.parentElement)this.parentElement.children=this.parentElement.children.filter(n=>n!==this);}
 replaceChildren(...nodes){this.children=[];this.append(...nodes);if(this.tag==='select')this.value=nodes[0]?.value??'';}
 addEventListener(event,fn){this.listeners[event]=fn;}
 setAttribute(name,value){this.attributes[name]=value;}getAttribute(name){return this.attributes[name];}
 removeAttribute(name){delete this.attributes[name];}
 matches(){return false;}
 cloneNode(){const n=new Element(this.tag);Object.assign(n,{value:this.value,textContent:this.textContent});return n;}
}
const html=fs.readFileSync('src/Cratebase.Server/Web/index.html','utf8');
for(const match of html.matchAll(/<([a-z]+)[^>]*\bid="([^"]+)"[^>]*>/g))new Element(match[1],match[2]);
elements.get('browserMode').value='all';elements.get('quality').value='160';
const audio=elements.get('audio');Object.assign(audio,{pauseCount:0,paused:true,readyState:1,duration:180,currentTime:0,playbackRate:1});audio.pause=()=>{audio.paused=true;audio.pauseCount++;};audio.playCount=0;audio.play=async()=>{audio.playCount++;audio.paused=false;};
const track={id:1,title:'Test track',artist:'Test artist',format:'flac',durationMs:180000,club:true,extended:false,intro:false,banger:false,trash:false};
let roomAdds=0,lastTagSource=-1;
const tags={review:'Keep my comment',rating:4};let additions=0;
const catalogs=[{rootId:10,name:'Shared Techno',revision:'1',viewerId:'viewer',rights:{stream:true,editPlaylists:true,listenTogether:true},nodes:[{id:10,parentId:null,name:'Shared Techno',folder:true},{id:11,parentId:10,name:'Warmup',folder:false}]},{rootId:90,name:'Musik',revision:'1',viewerId:'viewer',rights:{stream:true,download:false},nodes:[{id:90,parentId:null,name:'Musik',folder:true},{id:91,parentId:90,name:'Hard Techno',folder:true}]}];
const savedPreferences=new Map();const localStorage={getItem:k=>savedPreferences.get(k)??null,setItem:(k,v)=>savedPreferences.set(k,v)};
const context=vm.createContext({requestAnimationFrame:()=>1,localStorage,sessionStorage:localStorage,console,URLSearchParams,performance,crypto:crypto.webcrypto,location:{hash:'',pathname:'/web/',search:''},history:{replaceState(){}},setInterval:()=>1,clearInterval(){},document:{querySelectorAll:selector=>[...elements.values()].flatMap(n=>n.querySelectorAll(selector)),getElementById:id=>elements.get(id),createElement:tag=>new Element(tag),createElementNS:(ns,tag)=>new Element(tag),createTextNode:text=>new Element('text')},fetch:async(path,options={})=>{
 const url=new URL(path,'http://localhost'),source=Number(url.searchParams.get('source')||0),endpoint=url.pathname.split('/').pop();let body={};
 if(url.pathname==='/web/session')body={sources:[{index:0,name:'Shared Techno',kind:'collection',rights:catalogs[0].rights},{index:1,name:'Musik',kind:'folder',rights:catalogs[1].rights}]};
 else if(endpoint==='presence')body=context.presenceFixture||[];
 else if(endpoint==='metadata')body=[{key:'bpm',label:'BPM',kind:1,operators:[{value:5,label:'mindestens'}]},{key:'format',label:'Format',kind:0,operators:[{value:2,label:'ist gleich'}]}];
 else if(endpoint==='catalog')body=catalogs[source];
 else if(endpoint==='tracks')body={tracks:[track],total:1};
 else if(endpoint==='reviews'){if(options.method==='POST'){lastTagSource=source;Object.assign(tags,JSON.parse(options.body));}body=url.searchParams.get('attribution')==='1'?{own:{...tags},others:{banger:'Other listener'},labels:{custom1:'Festival'}}:[{authorId:'viewer',author:'Friend',tags:{...tags}}];}
 else if(endpoint==='playlists'){additions++;body={ok:true};}
 else if(endpoint==='room-add'){const command=JSON.parse(options.body);if(command.fromSource!==1||command.roomSource!==0)throw Error('Wrong lobby source');roomAdds++;body={track,revision:2,playing:true,positionMs:0,queue:[],index:0};}
 else if(endpoint==='room')body={track,revision:1,playing:true,positionMs:0,queue:[],index:-1};
 return {ok:true,status:200,json:async()=>body};
}});
vm.runInContext(fs.readFileSync('src/Cratebase.Server/Web/app.js','utf8'),context);
const run=code=>vm.runInContext(code,context);
function check(value,message){if(!value)throw Error(message);console.log('PASS: '+message);}
(async()=>{
 await new Promise(resolve=>setImmediate(resolve));await run('start()');
 check(elements.get('quality').value==='320','Web audio defaults to 320 kbit/s');
 savedPreferences.set('cratebase-stream-quality','160');run('restoreStreamQuality()');check(elements.get('quality').value==='160','Explicit lower streaming quality survives reloading');
 savedPreferences.set('cratebase-stream-quality','invalid');run('restoreStreamQuality()');check(elements.get('quality').value==='320','Invalid saved quality falls back to 320 kbit/s');
 elements.get('quality').value='256';elements.get('quality').onchange();check(savedPreferences.get('cratebase-stream-quality')==='256','Quality selector persists the explicit user choice');
 savedPreferences.delete('cratebase-stream-quality');run('restoreStreamQuality()');

 check(run('following')===true,'Fresh browser starts in shared listening');
 savedPreferences.set('cratebase-session-mode','own');await run('start()');check(run('following')===false,'Explicit solo preference survives startup');savedPreferences.delete('cratebase-session-mode');await run('start()');
 check(elements.get('sources').children.map(n=>n.textContent).join('|').includes('Shared Techno'),'Collection names identify actual sources rather than invitation labels');
 check(elements.get('sortField').children.some(o=>o.value==='bpm')&&elements.get('searchField').children.some(o=>o.value==='format'),'Metadata search and sorting are populated from desktop field definitions');
 elements.get('queueUrl').value='https://www.youtube.com/watch?v=test';await run('pollRoom()');check(!elements.get('queueUrl').disabled&&elements.get('queueUrl').value.includes('youtube.com'),'YouTube links remain editable and survive room polling before download permission is enabled');
 check(run("compactSourceEntries([{index:0,name:'Shared Collection',identity:'same',rights:{stream:true}},{index:2,name:'Shared Collection',identity:'same',rights:{stream:true}}]).length")===1,'Duplicate grants for the same collection produce a single source choice');
 check(run("compactSourceEntries([{index:0,name:'Shared Collection',identity:'same',rights:{stream:true}},{index:2,name:'Shared Collection',identity:'same',rights:{stream:true,listenTogether:true}}])[0].index")===2,'The existing more complete grant retains hearing-room rights without merging permissions');
 check(run("compactSourceEntries([{index:0,name:'Same name',identity:'first',rights:{}},{index:2,name:'Same name',identity:'other',rights:{}}]).length")===2,'Different collections with equal names are never collapsed');
 check(run("compactSourceEntries([{index:0,name:'Shared',identity:'same',rights:{download:true}},{index:2,name:'Shared',identity:'same',rights:{editPlaylists:true}}]).every(s=>s.name.includes(' · '))"),'Incomparable grants remain separately and clearly labeled');
 await run('preview(items[0])');
 check(elements.get('playerFlags').children.filter(n=>n.tag==='button').map(n=>n.textContent).join(',')==='Club,Extended,Intro,OK,Chill,Trash,Melodic,Abriss,Banger,Kinky,Good Vibes,Depressed,Remixes/Bootleg,Party,Classic,Dark,Uplifting,Oldschool,Love,Funny','Player exposes compact Love and Funny controls and keeps subtypes out of the main grid');
 await run("togglePlayerFlag('Extended')");check(tags.extended===true&&tags.review==='Keep my comment'&&tags.rating===4,'Direct player tags preserve existing reviews and ratings');
 await run("togglePlayerFlag('Good Vibes')");await run("togglePlayerFlag('Remixes/Bootleg')");check(tags.goodvibes===true&&tags.remixbootleg===true,'Multi-word mood labels send their correct persistent tag keys');
 run("playerTags={love:true};playerOtherTags={banger:'Friend',love:'Friend'};drawPlayerFlags(playerTarget())");
 const buttons=elements.get('playerFlags').children.filter(n=>n.tag==='button');check(buttons.find(b=>b.dataset.flag==='banger').classNames.has('peer-tag')&&buttons.find(b=>b.dataset.flag==='banger').getAttribute('aria-pressed')==='false','Foreign tags are blue without being mistaken for own selections');
 check(buttons.find(b=>b.dataset.flag==='love').classNames.has('peer-tag')&&buttons.find(b=>b.dataset.flag==='love').getAttribute('aria-pressed')==='true','A tag selected by both retains own selection plus peer attribution');
 run("showTagMenu($('playerFlags').children.find(b=>b.dataset.flag==='love'),'love')");const loveMenu=elements.get('playerFlags').children.find(n=>n.className==='tag-submenu');check(loveMenu.children.some(n=>n.textContent==='Happy')&&loveMenu.children.some(n=>n.textContent==='Sad'),'Love exposes Happy/Sad through its compact submenu');await loveMenu.children.find(n=>n.textContent==='Sad').onclick();check(tags.love&&tags.sadlove&&!tags.happylove,'Choosing Sad persists Love plus one exclusive subtype');
 run("showTagMenu($('playerFlags').children.find(b=>b.dataset.flag==='remixbootleg'),'remixbootleg')");const remixMenu=elements.get('playerFlags').children.find(n=>n.className==='tag-submenu');check(remixMenu.children.some(n=>n.textContent==='Schlager / Ballermann'),'Remix submenu includes Schlager / Ballermann');await remixMenu.children.find(n=>n.textContent==='Schlager / Ballermann').onclick();check(tags.remixbootleg&&tags.remixschlager&&!tags.remixpop&&!tags.remixothers,'Schlager / Ballermann persists as the exclusive remix subtype');
 const pauses=audio.pauseCount;await run("edit({action:'add',id:11,trackIds:[1]})");check(additions===1&&!audio.paused&&audio.pauseCount===pauses,'Adding the playing track to a playlist does not interrupt private playback');
 await run('following=true;previewTrack=null;loadedTrack=null;pollRoom()');let playingSource=audio.src,roomPauses=audio.pauseCount;
 await run("following=true;room={...room,mix:{key:'prepared-transition'}};applyRoom(room,0)");check(audio.src.includes('room-mix/prepared-transition'),'A newly prepared mix replaces the plain stream even when the track ID stays the same');
 await run("room={...room,mix:null};applyRoom(room,0)");
 playingSource=audio.src;roomPauses=audio.pauseCount;elements.get('browserMode').value='folders';run('renderSources()');await run('loadSource()');
 check(!elements.get('roomPanel').hidden&&audio.src===playingSource&&audio.pauseCount===roomPauses,'Browsing a physical folder retains the selected listening lobby and audio source');
 check(run('canQueue()'),'Streaming-only folder can contribute without download or playlist-edit rights');await run("addRoomTrack(items[0],'enqueue')");check(roomAdds===1,'Folder tracks can be added to the pinned lobby queue');
 await run("togglePlayerFlag('Intro')");check(lastTagSource===0,'Player tags address the playing lobby even while browsing a different source');
 check(elements.get('sources').children.length===1&&elements.get('sources').children[0].textContent.includes('Musik'),'Music-folder mode lists only explicitly shared physical folders');
 check(elements.get('childNodes').children.some(n=>n.textContent.includes('Hard Techno')),'Folder browser exposes its direct subfolders');
 run('openNode(91)');await new Promise(resolve=>setImmediate(resolve));check(elements.get('breadcrumbs').children.map(n=>n.textContent).join('/')==='Musik/Hard Techno','Breadcrumbs retain the physical-folder hierarchy');
 check(elements.get('playerAddTrack').hidden,'Read-only physical-folder grants cannot expose playlist editing');
 await run('following=true;audio.readyState=4;audio.currentTime=10;lastRoomSample={position:10,playing:true,at:performance.now()};lastCorrection=performance.now();applyRoom({...room,positionMs:12000,playing:true},0)');
 check(audio.currentTime===10&&audio.playbackRate===1,'Normal polling jitter preserves playback position and pitch');
 await run('lastRoomSample={position:12,playing:true,at:performance.now()};applyRoom({...room,positionMs:90000,playing:true},0)');
 check(audio.currentTime===90,'An explicit shared seek still updates browser playback immediately');
 await run('audio.ended=true;audio.readyState=4;audio.currentTime=179;lastRoomSample={position:179,playing:true,at:performance.now()};room={...room,positionMs:179000,playing:true};');
 const endedPlays=audio.playCount;await run('applyRoom(room,0)');await run('applyRoom(room,0)');
 check(audio.playCount===endedPlays,'Polling a finished source never restarts the same song while the server catches up');
 await run('room={...room,queue:[{id:"new-occurrence",trackId:room.track.id}],index:0,positionMs:0};applyRoom(room,0)');
 check(audio.playCount>endedPlays,'A new queued occurrence still starts even when it deliberately references the same track');
 await run("room={...room,continuousAudioKey:'continuous-fixture',mix:null};applyRoom(room,0)");
 const radioSource=audio.src;audio.currentTime=5;
 await run("room={...room,track:{...room.track,id:2,title:'Next title'},positionMs:10000,queue:[{id:'second',trackId:2}],index:0,mix:{key:'next-render'}};applyRoom(room,0)");
 check(audio.src===radioSource&&audio.currentTime===5&&audio.src.includes('room-radio/continuous-fixture'),'A continuous stream retains its media input and playback clock across track and mix changes');
 await run("room={...room,continuousAudioKey:'after-manual-seek'};applyRoom(room,0)");
 check(audio.src.includes('room-radio/after-manual-seek'),'An explicit room discontinuity selects a fresh live input rather than seeking a radio stream');
 await run("room={...room,continuousAudioKey:null};loadedRadioKey=null;");
 await run(`ownDevices={selfId:'my-browser',selectedId:'desktop',devices:[{id:'desktop',name:'Desktop',volume:80,online:true}]};following=true;previewTrack=null;room={...room,hostPlayback:true,positionMs:45000,playing:true};applyRoom(room,0)`);
 check(run('following')&&audio.paused,'Desktop output keeps the browser in the shared session while muting only its local audio');
 check(elements.get('clock').textContent.startsWith('0:45'),'Desktop output still updates the browser timeline from the room clock');
 await run('ownDevices=null;following=true;loadedTrack=null;applyRoom(room,0)');check(!audio.paused,'Host output selection does not mute an unrelated listener on another browser');
 await run(`room={...room,queue:[{id:"past",title:"Already played"},{id:"current",title:"Current"},{id:"future",title:"Next"}],index:1};applyRoom(room,0)`);
 check(elements.get('queue').children.length===2&&elements.get('queue').children[0].textContent.includes('Current'),'Queue view shows current and upcoming entries rather than the completed listening history');
 check(run(`samePlayback({id:1,title:'Fight For Freedom (Original Mix)',artist:'Acor',durationMs:338000,bpm:155},{id:2,title:'Fight For Freedom (Original Mix)',artist:'ACOR',durationMs:338500,bpm:154.99})`),'Browser identifies adjacent copies despite different BPM values and IDs');
 check(!run(`samePlayback({id:1,title:'Track (Original Mix)',artist:'Acor',durationMs:338000},{id:2,title:'Track (Other Remix)',artist:'Acor',durationMs:338000})`),'Browser keeps distinct remix versions separate');
 context.sessionStorage={getItem:()=> 'fixture-listener',setItem(){}};
 vm.runInContext(fs.readFileSync('src/Cratebase.Server/Web/player-tools.js','utf8'),context);
 check(elements.get('listeningVisibility').value==='public','Fresh listener visibility defaults to public');
 const now=new Date().toISOString(),old=new Date(Date.now()-60000).toISOString();
 context.presenceFixture=[{name:'Audible',device:'desktop',session:'room',listening:true,lastSeenUtc:now},{name:'Controller',device:'browser',session:'room',listening:false,lastSeenUtc:now},{name:'Expired',device:'browser',session:'room',listening:true,lastSeenUtc:old}];
 await run("roomSource=0;$('app').hidden=false;heartbeat()");
 check(elements.get('listenerSummary').textContent.startsWith('1 hören mit · 2'),'Presence distinguishes audible endpoints from connected controllers');
 check(elements.get('listenerList').children.length===2&&!elements.get('listenerList').children.some(r=>r.textContent.includes('Expired')),'Expired endpoints do not remain in the participant list');
 check(elements.get('listenerList').children[1].textContent.includes('Im Raum · Audio hier aus'),'Silent room controller remains clearly labelled as a room participant');
 run("visualRoomClock=null;sampleRoomVisualClock({track:{id:99,durationMs:180000},positionMs:10000,playing:true},0,1000)");
 check(run('roomVisualPosition(1500)')===10500,'Visual playhead advances between server snapshots');
 run("sampleRoomVisualClock({track:{id:99,durationMs:180000},positionMs:11200,playing:true},0,2500)");
 check(run('roomVisualPosition(2500)')===11500,'Small server jitter does not snap the waveform cursor backward');
 check(run('roomVisualPosition(3500)')===12350,'Visual clock gradually absorbs polling correction while continuing forward');
 run("sampleRoomVisualClock({track:{id:99,durationMs:180000},positionMs:60000,playing:true},0,4000)");
 check(run('roomVisualPosition(4000)')===60000,'An intentional seek is reflected immediately');
 run("sampleRoomVisualClock({track:{id:99,durationMs:180000},positionMs:61000,playing:false},0,5000)");
 check(run('roomVisualPosition(9000)')===61000,'Paused visual clock remains stationary');
 run("visualRoomClock=null;sampleRoomVisualClock({track:{id:99,durationMs:180000},positionMs:10000,playing:true},0,0);sampleRoomVisualClock({track:{id:99,durationMs:180000},positionMs:9501,playing:true},0,2000)");
 check(run('roomVisualPosition(2100)>roomVisualPosition(2000)'),'Even the largest smoothed negative correction cannot run the marker backward');
 elements.get('playerWave').append(new Element('path'));const paintCount=elements.get('playerWave').children.length;audio.listeners.timeupdate();
 check(elements.get('playerWave').children.length===paintCount,'Audio time updates retain waveform geometry rather than rebuilding the SVG');
 await run("acceptedRoomSnapshots.clear();roomSource=0;following=true;room={track:{id:42,title:'New',durationMs:180000},revision:12,serverUtc:'2026-12-01T10:00:02Z',positionMs:9000,playing:false,queue:[],index:-1};applyRoom(room,0)");
 const pausesBefore=audio.pauseCount,sourceBefore=audio.src;
 await run("room={track:{id:41,title:'Old',durationMs:180000},revision:11,serverUtc:'2026-12-01T10:00:01Z',positionMs:1000,playing:true,queue:[],index:-1};applyRoom(room,0)");
 check(run('room.track.id')===42&&audio.src===sourceBefore&&audio.pauseCount===pausesBefore,'A delayed poll cannot undo a newer track command or restart the old audio');
 await run("applyRoom({...room,positionMs:500,revision:13,serverUtc:'2026-12-01T10:00:03Z'},0)");
 check(run('room.positionMs')===500,'A newer deliberate backward seek is still accepted');
 await run("applyRoom({...room,revision:1,serverUtc:'2026-12-01T10:00:04Z'},0)");
 check(run('room.revision')===1,'A newer server restart snapshot is accepted despite reset revision');
 const mixScript=fs.readFileSync('src/Cratebase.Server/Web/automix.js','utf8');const warpContext=vm.createContext({mixDirty:false,mixData:{plan:{tempo:1,markers:{incomingMs:1000},timingAnchors:[{sourceMs:0,targetMs:0},{sourceMs:500,targetMs:550},{sourceMs:1000,targetMs:1000}]}}});
 vm.runInContext(mixScript.slice(mixScript.indexOf('function mixWarpMs('),mixScript.indexOf('function mixDraw()')),warpContext);
 check(vm.runInContext("mixWarpMs('B',1500)===1550&&mixWarpMs('B',1550,true)===1500",warpContext),'Web elastic waveform positions and precise drag positions share inverse timing maps');

 run("following=true;ownDevices=null;room={track:{id:99,durationMs:180000},positionMs:60000,audioPositionMs:160000,hostPlayback:false};loadedRadioKey='radio';radioClockAnchor={positionMs:100000};audio.currentTime=55;audio.readyState=3");
 check(run('audibleRoomPosition()')===55000,'Buffered live cursor follows actual audio five seconds behind server');
 run('room={...room,track:{id:100,durationMs:180000},positionMs:20000,audioPositionMs:161000};audio.currentTime=56');
 check(run('audibleRoomPosition()')===15000,'Continuous audio anchor survives a track handoff without cursor jumping ahead');
 run("ownDevices={selectedId:'desktop',selfId:'browser',playbackTrackId:100,playbackPositionMs:12000,playbackPlaying:false};ownDeviceReceivedAt=performance.now()");
 check(run('audibleRoomPosition()')===12000,'Controller follows selected desktop audible clock instead of server');
 vm.runInContext(fs.readFileSync('src/Cratebase.Server/Web/live-waveforms.js','utf8'),context);
 run("livePlan={plan:{key:'actual',tempo:1,markers:{startMs:10000,tradeMs:20000,endMs:40000,incomingMs:500},timingAnchors:[{sourceMs:0,targetMs:0},{sourceMs:500,targetMs:550},{sourceMs:1000,targetMs:1000}]},durationA:180000,durationB:180000};liveOffset=5000;liveSpan=40000;liveDetails.A={wave:[[.9,.2,.1]],fromMs:5000,toMs:45000};liveDetails.B={wave:[[.1,.8,.3]],fromMs:0,toMs:45000};liveDraw()");
 check(elements.get('liveWaveA').children[0].attributes.d!==elements.get('liveWaveB').children[0].attributes.d,'Live A and B use distinct source waveforms');
 check(run('Math.abs(liveWarp(liveWarp(1000),true)-1000)<.0001'),'Live B waveform and viewport use inverse measured tempo mapping');
 run('livePlan={plan:null};liveDetails.A=liveDetails.B=null;trackTools=null;liveDraw()');
 check(elements.get('liveWaveB').children.length===1&&elements.get('liveWaveB').children.at(-1).attributes.visibility==='hidden','Next-pair analysis clears old B waveform and cursor');
 run("room={...room,mix:null};livePlan={plan:{key:'blocked',markers:{startMs:1000}}}");
 check(run("liveStatus({plan:livePlan.plan,status:'Autonom: ungeeigneter Mix wird ersetzt',active:null})").includes('ungeeigneter'),'Unscheduled rejected proposals never claim a prepared or active transition');
 check(run("liveStatus({plan:livePlan.plan,awaitingApproval:true})").includes('gesperrt'),'Explicit review remains visibly blocked in live player');
 run("room.mix={key:'blocked'};ownDevices=null;loadedRadioKey=null;loadedTrack=room.track.id;audio.currentTime=.5");
 check(run("liveStatus({plan:livePlan.plan})").includes('wartet'),'Scheduled future transition says waiting rather than already mixing');
 console.log('Collab web UI checks passed.');
})().catch(error=>{console.error(error);process.exitCode=1;});
