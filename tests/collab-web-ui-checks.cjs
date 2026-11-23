'use strict';
// Exercise the shipped browser script with a small DOM/fetch fixture; no browser installs or real library data.
const vm=require('node:vm'),fs=require('node:fs'),crypto=require('node:crypto');
const elements=new Map();
class Element {
 constructor(tag,id){this.tag=tag;this.children=[];this.attributes={};this.style={};this.value='';this.hidden=false;this.listeners={};this.textContent='';if(id)this.id=id;}
 set id(value){this._id=value;elements.set(value,this);}get id(){return this._id;}
 append(...nodes){this.children.push(...nodes);}
 replaceChildren(...nodes){this.children=nodes;if(this.tag==='select')this.value=nodes[0]?.value??'';}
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
const context=vm.createContext({console,URLSearchParams,performance,crypto:crypto.webcrypto,location:{hash:'',pathname:'/web/',search:''},history:{replaceState(){}},setInterval:()=>1,clearInterval(){},document:{getElementById:id=>elements.get(id),createElement:tag=>new Element(tag),createTextNode:text=>new Element('text')},fetch:async(path,options={})=>{
 const url=new URL(path,'http://localhost'),source=Number(url.searchParams.get('source')||0),endpoint=url.pathname.split('/').pop();let body={};
 if(url.pathname==='/web/session')body={sources:[{index:0,name:'Shared Techno',kind:'collection',rights:catalogs[0].rights},{index:1,name:'Musik',kind:'folder',rights:catalogs[1].rights}]};
 else if(endpoint==='metadata')body=[{key:'bpm',label:'BPM',kind:1,operators:[{value:5,label:'mindestens'}]},{key:'format',label:'Format',kind:0,operators:[{value:2,label:'ist gleich'}]}];
 else if(endpoint==='catalog')body=catalogs[source];
 else if(endpoint==='tracks')body={tracks:[track],total:1};
 else if(endpoint==='reviews'){if(options.method==='POST'){lastTagSource=source;Object.assign(tags,JSON.parse(options.body));}body=[{authorId:'viewer',author:'Friend',tags:{...tags}}];}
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
 check(elements.get('sources').children.map(n=>n.textContent).join('|').includes('Shared Techno'),'Collection names identify actual sources rather than invitation labels');
 check(elements.get('sortField').children.some(o=>o.value==='bpm')&&elements.get('searchField').children.some(o=>o.value==='format'),'Metadata search and sorting are populated from desktop field definitions');
 elements.get('queueUrl').value='https://www.youtube.com/watch?v=test';await run('pollRoom()');check(!elements.get('queueUrl').disabled&&elements.get('queueUrl').value.includes('youtube.com'),'YouTube links remain editable and survive room polling before download permission is enabled');
 check(run("compactSourceEntries([{index:0,name:'Shared Collection',identity:'same',rights:{stream:true}},{index:2,name:'Shared Collection',identity:'same',rights:{stream:true}}]).length")===1,'Duplicate grants for the same collection produce a single source choice');
 check(run("compactSourceEntries([{index:0,name:'Shared Collection',identity:'same',rights:{stream:true}},{index:2,name:'Shared Collection',identity:'same',rights:{stream:true,listenTogether:true}}])[0].index")===2,'The existing more complete grant retains hearing-room rights without merging permissions');
 check(run("compactSourceEntries([{index:0,name:'Same name',identity:'first',rights:{}},{index:2,name:'Same name',identity:'other',rights:{}}]).length")===2,'Different collections with equal names are never collapsed');
 check(run("compactSourceEntries([{index:0,name:'Shared',identity:'same',rights:{download:true}},{index:2,name:'Shared',identity:'same',rights:{editPlaylists:true}}]).every(s=>s.name.includes(' · '))"),'Incomparable grants remain separately and clearly labeled');
 await run('preview(items[0])');
 check(elements.get('playerFlags').children.map(n=>n.textContent).join(',')==='Club,Extended,Intro,OK,Chill,Trash,Melodic,Abriss,Banger,Kinky,Good Vibes,Depressed,Remixes/Bootleg,Party,Classic,Dark,Uplifting,Oldschool','Direct player exposes all eighteen tag buttons in the requested order');
 await run("togglePlayerFlag('Extended')");check(tags.extended===true&&tags.review==='Keep my comment'&&tags.rating===4,'Direct player tags preserve existing reviews and ratings');
 await run("togglePlayerFlag('Good Vibes')");await run("togglePlayerFlag('Remixes/Bootleg')");check(tags.goodvibes===true&&tags.remixbootleg===true,'Multi-word mood labels send their correct persistent tag keys');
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
 await run(`ownDevices={selfId:'my-browser',selectedId:'desktop',devices:[{id:'desktop',name:'Desktop',volume:80,online:true}]};following=true;previewTrack=null;room={...room,hostPlayback:true,positionMs:45000,playing:true};applyRoom(room,0)`);
 check(run('following')&&audio.paused,'Desktop output keeps the browser in the shared session while muting only its local audio');
 check(elements.get('clock').textContent.startsWith('0:45'),'Desktop output still updates the browser timeline from the room clock');
 await run('ownDevices=null;following=true;loadedTrack=null;applyRoom(room,0)');check(!audio.paused,'Host output selection does not mute an unrelated listener on another browser');
 await run(`room={...room,queue:[{id:"past",title:"Already played"},{id:"current",title:"Current"},{id:"future",title:"Next"}],index:1};applyRoom(room,0)`);
 check(elements.get('queue').children.length===2&&elements.get('queue').children[0].textContent.includes('Current'),'Queue view shows current and upcoming entries rather than the completed listening history');
 check(run(`samePlayback({id:1,title:'Fight For Freedom (Original Mix)',artist:'Acor',durationMs:338000,bpm:155},{id:2,title:'Fight For Freedom (Original Mix)',artist:'ACOR',durationMs:338500,bpm:154.99})`),'Browser identifies adjacent copies despite different BPM values and IDs');
 check(!run(`samePlayback({id:1,title:'Track (Original Mix)',artist:'Acor',durationMs:338000},{id:2,title:'Track (Other Remix)',artist:'Acor',durationMs:338000})`),'Browser keeps distinct remix versions separate');
 console.log('Collab web UI checks passed.');
})().catch(error=>{console.error(error);process.exitCode=1;});
