'use strict';
let loadedRadioKey=null,radioRetryAfter=0,radioClockId=null,radioClockAnchor=null,radioClockBusy=false;
async function refreshRadioClock(){if(!radioClockId||radioClockAnchor||radioClockBusy)return;const id=radioClockId,index=roomSource;radioClockBusy=true;try{const data=await apiFor(index,`room-radio-clock?clock=${id}`);if(id===radioClockId&&index===roomSource&&Number.isFinite(data.positionMs)&&data.session===room?.continuousAudioKey)radioClockAnchor=data;}catch{}finally{radioClockBusy=false;}}
function audibleRoomPosition(){if(!outputHere()&&ownDevices?.selectedId==='desktop'&&ownDevices.playbackTrackId===room?.track?.id&&Number.isFinite(ownDevices.playbackPositionMs))return ownDevices.playbackPositionMs+(ownDevices.playbackPlaying?Math.max(0,performance.now()-ownDeviceReceivedAt):0);if(outputHere()&&audio.readyState>=2){if(loadedRadioKey&&radioClockAnchor&&Number.isFinite(room?.audioPositionMs))return Math.max(0,room.positionMs+radioClockAnchor.positionMs+audio.currentTime*1000-room.audioPositionMs);if(!loadedRadioKey&&loadedTrack===room?.track?.id)return audio.currentTime*1000;}return roomVisualPosition();}
async function applyContinuousRoom(state){
 if(!state.continuousAudioKey)return false;
 if(performance.now()<radioRetryAfter)return true;
 setAudio(state.track.id,0,roomSource);refreshRadioClock();loadedTrack=state.track.id;loadedMix=state.mix?.key||null;loadedRoomEntry=state.queue?.[state.index]?.id??null;
 lastRoomSample={position:state.positionMs/1000,playing:state.playing,at:performance.now()};
 if(state.playing){try{await audio.play();$('playbackHint').textContent='Durchgehender Hörraum-Stream · kein Datei-Neustart zwischen den Titeln.';}catch{$('playbackHint').textContent='Bitte „Hier mithören“ anklicken, um Audio im Browser zu erlauben.';}}else audio.pause();
 return true;
}
const $=id=>document.getElementById(id), audio=$('audio');
let roomReceivedAt=0;
const acceptedRoomSnapshots=new Map();
function acceptRoomSnapshot(state){
 const stamp=Date.parse(state.serverUtc),previous=acceptedRoomSnapshots.get(roomSource);
 if(Number.isFinite(stamp)&&previous&&(stamp<previous.stamp||stamp===previous.stamp&&state.revision<previous.state.revision)){room=previous.state;return false;}
 if(Number.isFinite(stamp))acceptedRoomSnapshots.set(roomSource,{stamp,state});
 room=state;return true;
}
// Visual clock only: polling jitter must never seek or alter the audio transport.
let visualRoomClock=null;
function roomVisualPosition(now=performance.now()){
 if(!visualRoomClock)return room?.positionMs||0;
 const c=visualRoomClock,elapsed=Math.max(0,now-c.at);
 return Math.max(0,Math.min(c.duration,c.position+(c.playing?elapsed:0)+c.correction*Math.min(1,elapsed/c.settleMs)));
}
function sampleRoomVisualClock(state,latency=0,now=performance.now()){
 const identity=`${roomSource}:${state.track?.id}:${state.queue?.[state.index]?.id??''}`;
 const target=Math.max(0,(state.positionMs||0)+(state.playing?latency*1000:0));
 const previous=roomVisualPosition(now),same=visualRoomClock?.identity===identity&&visualRoomClock.playing===state.playing;
 const smooth=same&&state.playing&&Math.abs(target-previous)<2500;
 visualRoomClock={identity,position:smooth?previous:target,correction:smooth?target-previous:0,at:now,settleMs:Math.max(2000,Math.abs(target-previous)*2),playing:state.playing,duration:state.track?.durationMs||0};
}
function outputHere(){return typeof deviceOutputHere==='function'?deviceOutputHere():!room?.hostPlayback;}
let source=0,catalog=null,node=null,offset=0,total=0,items=[],room=null,selected=null,ownTags={},following=true,loadedTrack=null,roomBusy=false,timer=null,search='';
const flags=['Club','Extended','Intro','OK','Chill','Trash','Melodic','Abriss','Banger','Kinky','Good Vibes','Depressed','Remixes/Bootleg','Party','Classic','Dark','Uplifting','Oldschool','Love','Sad Love','Funny','Custom1','Custom2','Custom3','Custom4','Custom5','Custom6','Happy Love','Remixrap','Remixmetal','Remixpop','Remixothers','Remixschlager'];
const playerFlagOrder=flags.filter(f=>!['Sad Love','Happy Love','Remixrap','Remixmetal','Remixpop','Remixothers','Remixschlager'].includes(f));
const flagKey=label=>label==='Remixes/Bootleg'?'remixbootleg':label.replaceAll(' ','').toLowerCase();
let sessionSources=[],previewTrack=null,playerIdentity='',playerEpoch=0,playerTags={},playerOtherTags={},customTagNames={},playerTagsAt=0,playerTagBusy=false,sourceEpoch=0,tracksEpoch=0;
let roomSource=-1,roomCatalog=null,previewSource=-1,previewCatalog=null;
let metadata=[],filterEditors=[],appliedFilters=[];
let privateQueue=[],privateIndex=-1,privateContext=null;
let loadedMix=null,loadedRoomEntry=null,lastRoomSample=null,lastCorrection=0;
const expandedNodes=new Set();
function restoreStreamQuality(){let saved=null;try{saved=localStorage.getItem('cratebase-stream-quality');}catch{}$('quality').value=['96','160','256','320'].includes(saved)?saved:'320';}
restoreStreamQuality();
function operationId(){const bytes=crypto.getRandomValues(new Uint8Array(16));bytes[6]=(bytes[6]&15)|64;bytes[8]=(bytes[8]&63)|128;const hex=[...bytes].map(n=>n.toString(16).padStart(2,'0')).join('');return `${hex.slice(0,8)}-${hex.slice(8,12)}-${hex.slice(12,16)}-${hex.slice(16,20)}-${hex.slice(20)}`;}
function message(s){$('message').textContent=s||'';if($('mixEditor')?.open)$('mixStatus').textContent=s||'';if($('trackTools')?.open)$('trackToolStatus').textContent=s||'';if($('listeningHistoryDialog')?.open)$('historyStatus').textContent=s||'';}
function el(tag,text){const n=document.createElement(tag);if(text!==undefined)n.textContent=text;return n;}
function time(ms){const s=Math.max(0,Math.floor(ms/1000));return `${Math.floor(s/60)}:${String(s%60).padStart(2,'0')}`;}
function url(path,index=source){return `/web/api/${path}${path.includes('?')?'&':'?'}source=${index}`;}
async function request(path,method='GET',body,headers={}){const response=await fetch(path,{method,credentials:'same-origin',cache:'no-store',headers:{...(method==='POST'?{'Content-Type':'application/json','X-Cratebase-Web':'1'}:{}),...headers},body:body===undefined?undefined:JSON.stringify(body)});if(!response.ok){if(response.status===401)loggedOut();let error;try{error=(await response.json()).error;}catch{}throw new Error(error||`Anfrage fehlgeschlagen (${response.status}). ${response.status===409?'Stand wurde geändert; bitte erneut versuchen.':''}`);}return response.status===204?null:response.json();}
const apiFor=(index,path,method='GET',body,headers)=>request(url(path,index),method,body,headers);
const api=(path,method='GET',body,headers)=>request(url(path),method,body,headers);
function action(id,fn){$(id).addEventListener('click',()=>Promise.resolve().then(fn).catch(e=>message(e.message)));}
function loggedOut(){if(typeof linkPoll!=='undefined')clearInterval(linkPoll);clearInterval(timer);timer=null;audio.pause();audio.removeAttribute('src');following=false;loadedTrack=null;previewTrack=null;previewSource=-1;room=null;visualRoomClock=null;acceptedRoomSnapshots.clear();roomSource=-1;roomCatalog=null;playerIdentity='';playerEpoch++;$('login').hidden=false;$('app').hidden=true;$('logout').hidden=true;}
function visibleSources(){const mode=$('browserMode').value;return sessionSources.filter(s=>mode==='all'||(mode==='folders'?s.kind==='folder':s.kind!=='folder'));}
function renderSources(){const available=visibleSources();$('sources').replaceChildren(...available.map(s=>{const o=el('option',`${s.kind==='folder'?'Ordner':'Collection'} · ${s.name}`);o.value=s.index;return o;}));if(!available.some(s=>Number(s.index)===source))source=available.length?Number(available[0].index):-1;$('sources').value=source;return available;}
function compactSourceEntries(entries){
 const rights=['stream','download','editPlaylists','listenTogether','applyLibraryTags','queueLinks'];
 const covers=(a,b)=>rights.every(key=>!b.rights?.[key]||a.rights?.[key]);
 const remaining=entries.filter(e=>!entries.some(other=>other.index!==e.index&&other.identity===e.identity&&covers(other,e)&&(!covers(e,other)||Number(other.index)<Number(e.index))));
 remaining.sort((a,b)=>Math.min(...entries.filter(e=>e.identity===a.identity).map(e=>Number(e.index)))-Math.min(...entries.filter(e=>e.identity===b.identity).map(e=>Number(e.index))));
 return remaining.map(e=>remaining.filter(other=>other.identity===e.identity).length>1?{...e,name:e.name+' · '+rights.filter(key=>e.rights?.[key]).map(key=>({stream:'Stream',download:'Dateien',editPlaylists:'Playlists',listenTogether:'Hörraum',applyLibraryTags:'Tags',queueLinks:'Links'}[key])).join(', ')}:e);
}
async function distinctSessionSources(entries){
 const resolved=await Promise.all(entries.map(async e=>{const c=await apiFor(e.index,'catalog');return {...e,rights:c.rights??e.rights,identity:c.rootId==null?'index:'+e.index:JSON.stringify([c.hostId??'',c.rootId,e.kind])};}));
 return compactSourceEntries(resolved);
}
async function start(){following=localStorage.getItem('cratebase-session-mode')!=='own';const session=await request('/web/session');sessionSources=await distinctSessionSources(session.sources);source=Number(sessionSources[0].index);renderSources();$('searchScope').replaceChildren(option('current','Aktuelle Quelle'),...sessionSources.filter(s=>s.kind==='folder').map(s=>option(String(s.index),'Ordner · '+s.name)));await loadMetadata();const rooms=sessionSources.filter(s=>s.rights?.listenTogether&&s.rights?.stream);$('roomSource').replaceChildren(...rooms.map(s=>{const o=el('option',s.name);o.value=s.index;return o;}));roomSource=rooms.length?Number(rooms[0].index):-1;roomCatalog=roomSource>=0?await apiFor(roomSource,'catalog'):null;$('roomPanel').hidden=roomSource<0;$('app').classList.toggle('noListeningRoom',roomSource<0);if(roomSource<0&&$('roomTagging'))document.querySelector('.library').append($('roomTagging'));else if($('roomTagging'))$('roomPanel').append($('roomTagging'));$('login').hidden=true;$('app').hidden=false;$('logout').hidden=false;await loadSource();clearInterval(timer);timer=setInterval(()=>pollRoom().catch(e=>message(e.message)),1500);}
async function loadSource(){const epoch=++sourceEpoch;selected=null;$('flags').replaceChildren();$('reviews').replaceChildren();$('selectedTitle').textContent='Track über „Bewerten“ auswählen';
 if(source<0){catalog=null;$('tracks').replaceChildren();$('nodes').replaceChildren();$('breadcrumbs').replaceChildren();$('childNodes').replaceChildren();$('count').textContent='';$('title').textContent='Keine Quelle freigegeben';$('rights').textContent='';$('more').hidden=true;$('editPlaylist').hidden=true;$('browserHint').textContent='In dieser Einladung ist keine passende Quelle freigegeben. Der Besitzer kann Musikordner, Traktor Collection oder weitere Collections zur Einladung hinzufügen. Danach den neuen Link annehmen.';return;}
 const result=await api('catalog');if(epoch!==sourceEpoch)return;catalog=result;if(source===roomSource)roomCatalog=result;node=catalog.rootId;expandedNodes.clear();expandedNodes.add(node);const r=catalog.rights;const kind=sessionSources.find(s=>Number(s.index)===source)?.kind;
 $('browserHint').textContent=kind==='folder'?'Freigegebener Musikordner mit Unterordnern. Es werden die in Cratebase erfassten Tracks angezeigt.':'Collection mit Gruppen und Playlisten. Musikordner sind über „Musikordner“ erreichbar, sofern in deiner Einladung freigegeben.';
 $('rights').textContent=['Ansehen',r.stream?'Streamen':null,r.download?'Dateien übernehmen':null,r.editPlaylists?'Playlisten bearbeiten':null,r.listenTogether?'Hörraum steuern':null].filter(Boolean).join(' · ');$('playerPanel').hidden=false;$('editPlaylist').hidden=!r.editPlaylists;$('addToPlaylist').hidden=!r.editPlaylists;$('playerDestinations').hidden=!r.editPlaylists;$('playerAddTrack').hidden=!r.editPlaylists;
 const options=catalog.nodes.filter(n=>!n.folder).map(n=>{const o=el('option',n.name);o.value=n.id;return o;});$('destinations').replaceChildren(...options);$('playerDestinations').replaceChildren(...options.map(o=>o.cloneNode(true)));renderNodes();await updatePlayerTags(true);await loadTracks(true);await pollRoom();}
function openNode(id){node=id;renderNodes();loadTracks(true).catch(e=>message(e.message));}
function renderNodes(){if(!catalog)return;const children=new Map(),byId=new Map(catalog.nodes.map(n=>[n.id,n]));for(const n of catalog.nodes){const parent=n.parentId??'root';if(!children.has(parent))children.set(parent,[]);children.get(parent).push(n);}
 const ancestry=[],visited=new Set();for(let n=byId.get(node);n&&!visited.has(n.id);n=byId.get(n.parentId)){visited.add(n.id);ancestry.unshift(n);if(n.parentId!==null)expandedNodes.add(n.parentId);}
 const nav=$('nodes');nav.replaceChildren();const drawn=new Set();function branch(n,depth){if(drawn.has(n.id)||depth>32)return el('span','');drawn.add(n.id);if(!n.folder){const b=el('button','≡ '+n.name);b.className=n.id===node?'active':'';b.onclick=()=>openNode(n.id);return b;}
 const details=el('details'),summary=el('summary'),label=el('span','📁 '+n.name),open=el('button','Öffnen');open.className=n.id===node?'active':'';open.onclick=e=>{e.preventDefault();e.stopPropagation();openNode(n.id);};summary.append(label,open);details.append(summary);details.open=expandedNodes.has(n.id);const content=el('div');content.className='children';details.append(content);let built=false;function populate(){if(built)return;built=true;for(const child of children.get(n.id)||[])content.append(branch(child,depth+1));}if(details.open)populate();details.addEventListener('toggle',()=>{if(details.open){expandedNodes.add(n.id);populate();}else expandedNodes.delete(n.id);});return details;}
 const roots=catalog.nodes.filter(n=>n.parentId===null||!byId.has(n.parentId));for(const root of roots)nav.append(branch(root,0));
 $('breadcrumbs').replaceChildren(...ancestry.map(n=>{const b=el('button',n.name);b.onclick=()=>openNode(n.id);return b;}));$('childNodes').replaceChildren(...(children.get(node)||[]).map(n=>{const b=el('button',`${n.folder?'📁':'≡'} ${n.name}`);b.onclick=()=>openNode(n.id);return b;}));}
async function loadTracks(reset){if(!catalog)return;const epoch=++tracksEpoch,wantedSource=source,wantedNode=node;if(reset){offset=0;items=[];$('tracks').replaceChildren();}const page=await api(`tracks?node=${encodeURIComponent(node)}&offset=${offset}&search=${encodeURIComponent(search)}&options=${encodeURIComponent(browserOptions())}`);if(epoch!==tracksEpoch||source!==wantedSource||node!==wantedNode)return;total=page.total;items.push(...page.tracks);offset+=page.tracks.length;$('title').textContent=catalog.nodes.find(n=>n.id===node)?.name||catalog.name;$('count').textContent=`${items.length} von ${total} Tracks`;for(const t of page.tracks)renderTrack(t);$('more').hidden=offset>=total;}
function renderTrack(t){const row=el('tr'),title=el('td',t.title);title.append(el('small',`${t.artist} · ${t.format.toUpperCase()}${t.bitrateKbps?' · '+t.bitrateKbps+' kbit/s':''}${t.missing?' · Datei fehlt':''}`));const metadata=el('td',`${t.bpm==null?'—':Number(t.bpm.toFixed(1))} / ${t.musicalKey??'—'}`),tags=el('td',`${t.genre||'—'} · ${flags.filter(f=>t[flagKey(f)]).join(', ')}`),buttons=el('td');const button=(text,fn,disabled=false)=>{const b=el('button',text);b.disabled=disabled;if(disabled&&text.includes('Warteschlange'))b.title='Eine Lobby mit Hörraum-Recht und eine Quelle mit Streamingrecht werden benötigt.';b.onclick=()=>Promise.resolve().then(fn).catch(e=>message(e.message));buttons.append(b);};button('Vorhören',()=>preview(t),!catalog.rights.stream||t.missing);button('Im Raum spielen',()=>addRoomTrack(t,'play'),!canQueue()||t.missing);button('+ Warteschlange',()=>addRoomTrack(t,'enqueue'),!canQueue()||t.missing);button('Bewerten',()=>reviews(t));if(catalog.rights.download){const a=el('a','Datei übernehmen');a.href=url(`file/${t.id}`);a.download=`${t.artist} - ${t.title}.${t.format}`;buttons.append(a);}row.append(title,metadata,tags,buttons);$('tracks').append(row);}
async function command(action,extra={}){if(roomSource<0)throw new Error('Keine Lobby freigegeben.');if(!room)room=await apiFor(roomSource,'room');try{room=await apiFor(roomSource,'room','POST',{action,revision:room.revision,operation:operationId(),clientId:typeof presenceId!=='undefined'?presenceId:null,actorName:$('listeningVisibility').value==='public'?($('listenerName').value.trim()||'Gast'):'Privater Hörer',...extra});}catch(e){await pollRoom();throw e;}await applyRoom(room,0);}
async function pollRoom(){if(roomSource<0||roomBusy||$('app').hidden)return;roomBusy=true;const stamp=performance.now(),currentSource=roomSource;try{const result=await apiFor(currentSource,'room');if(roomSource!==currentSource)return;room=result;await applyRoom(result,(performance.now()-stamp)/2000);}finally{roomBusy=false;}}
async function applyRoom(state,latency){if(!acceptRoomSnapshot(state))return;roomReceivedAt=performance.now();sampleRoomVisualClock(state,latency);if(typeof updateDeviceChoices==='function')updateDeviceChoices();$('listeningSession').value=following?'room':'own';$('roomMixStatus').textContent=state.mixStatus||'';$('playbackMode').value=state.playbackMode||'order';$('excludeParts').checked=state.shufflePreferences?.excludeAcapellaInstrumental!==false;$('mixStyle').value=state.mixStyle||'off';if(typeof updateDeviceChoices!=='function'){$('outputDevice').value=state.hostPlayback?'desktop':'browser';$('outputDevice').disabled=!state.hostPlaybackAvailable;}$('outputDevice').title=state.hostPlaybackAvailable?'':'In der Desktop-App unter Server die Hörraum-Wiedergabe erlauben.';$('linkQueue').hidden=false;$('queueLink').disabled=!state.linkDownloadsAvailable;$('queueUrl').disabled=false;if(!state.linkDownloadsAvailable)$('linkStatus').textContent='Zum Laden: Desktop → Server & Weboberfläche → Link-Downloads erlauben; zusätzlich bei der Einladung freigeben.';else if($('linkStatus').textContent.startsWith('Zum Laden:'))$('linkStatus').textContent='';$('queueLink').title=state.linkDownloadsAvailable?'':'Link-Downloads im Desktop-Server und für diese Einladung freigeben.';if(following&&!outputHere()){audio.pause();$('playbackHint').textContent='Wiedergabe über die Desktop-App des Hosts. Browser steuert den Hörraum.';}$('nowPlaying').textContent=state.track?`${state.track.artist} – ${state.track.title} · ${state.playing?'spielt':'pausiert'} · geändert von ${state.changedBy||'Teilnehmer'}`:'Noch kein Track im Raum';if(following||!previewTrack){const displayPosition=audibleRoomPosition();$('seek').value=state.track?.durationMs?Math.min(1000,displayPosition/state.track.durationMs*1000):0;$('clock').textContent=`${time(displayPosition)} / ${time(state.track?.durationMs||0)}`;}$('queue').replaceChildren(...(state.track?state.queue.slice(Math.max(0,state.index)):[]).map((q,i)=>{const li=el('li',`${q.artist} – ${q.title} (${q.addedBy})`);if(i===0)li.className='current';const remove=el('button','Entfernen');remove.onclick=()=>command('remove',{entryId:q.id}).catch(e=>message(e.message));li.append(remove);return li;}));updatePlayerTags().catch(e=>message(e.message));if(!following||!outputHere())return;if(!state.track){audio.pause();return;}if(await applyContinuousRoom(state))return;const expected=Math.max(0,state.positionMs/1000+(state.playing?latency:0));const entryIdentity=state.queue?.[state.index]?.id??null;let restartedSource=false;let intentionalSeek=false;if(loadedTrack!==state.track.id||loadedMix!==(state.mix?.key||null)||loadedRoomEntry!==entryIdentity){restartedSource=true;loadedRoomEntry=entryIdentity;setAudio(state.track.id,expected,roomSource);loadedTrack=state.track.id;loadedMix=state.mix?.key||null;}else if(audio.readyState>=3&&lastRoomSample){const elapsed=(performance.now()-lastRoomSample.at)/1000;const explicitJump=Math.abs(state.positionMs/1000-(lastRoomSample.position+(lastRoomSample.playing?elapsed:0)))>2.5;const drift=Math.abs(audio.currentTime-expected);intentionalSeek=explicitJump;if((!audio.ended||explicitJump)&&(explicitJump||drift>8&&performance.now()-lastCorrection>30000)&&drift>1.5){audio.currentTime=Math.min(expected,Math.max(0,audio.duration-.1));lastCorrection=performance.now();}}audio.playbackRate=1;lastRoomSample={position:state.positionMs/1000,playing:state.playing,at:performance.now()};if(state.playing){if(audio.ended&&!restartedSource&&!intentionalSeek){$('playbackHint').textContent='Titel beendet · warte auf den nächsten Titel im Hörraum.';return;}try{await audio.play();$('playbackHint').textContent='Du hörst den gemeinsamen Raum. Der Browser gleicht seine Position regelmäßig ab.';}catch{$('playbackHint').textContent='Bitte „Hier mithören“ anklicken, um Audio im Browser zu erlauben.';}}else audio.pause();}
function setAudio(id,seconds=0,index=following?roomSource:previewSource){audio.playbackRate=1;if(following&&room?.continuousAudioKey&&id===room.track?.id){const identity=index+"|"+room.continuousAudioKey+"|"+$('quality').value;if(loadedRadioKey!==identity){loadedRadioKey=identity;radioClockId=operationId();radioClockAnchor=null;audio.onloadedmetadata=null;audio.src=url(`room-radio/${room.continuousAudioKey}?bitrate=${$('quality').value}&clock=${radioClockId}&presence=${typeof presenceId!=='undefined'?presenceId:''}`,index);}return;}loadedRadioKey=null;radioClockId=null;radioClockAnchor=null;audio.src=url(`${following&&room?.mix&&id===room?.track?.id?'room-mix/'+room.mix.key:'stream/'+id}?bitrate=${$('quality').value}`,index);audio.onloadedmetadata=()=>{if(Number.isFinite(audio.duration))audio.currentTime=Math.min(seconds,Math.max(0,audio.duration-.1));};}
async function preview(t){privateQueue=items.slice();privateIndex=privateQueue.findIndex(x=>x.id===t.id);privateContext={source,node,search,options:browserOptions()};following=false;previewTrack=t;previewSource=source;previewCatalog=catalog;loadedTrack=t.id;await updatePlayerTags();setAudio(t.id);await audio.play();$('playbackHint').textContent=`Privates Vorhören: ${t.artist} – ${t.title}. „Hier mithören“ kehrt in den Raum zurück.`;}
async function reviews(t){selected=t;const rows=await api(`reviews?track=${t.id}`);ownTags=rows.find(r=>r.authorId===catalog.viewerId)?.tags||{};$('reviewLibrarySync').hidden=!catalog.rights.applyLibraryTags;$('selectedTitle').textContent=`${t.artist} – ${t.title}`;$('flags').replaceChildren(...flags.map(f=>{const label=el('label'),input=el('input');input.type='checkbox';input.id=`tag${f}`;input.checked=ownTags[flagKey(f)]??t[flagKey(f)];label.append(input,document.createTextNode(' '+f));return label;}));$('rating').value=ownTags.rating??t.rating??0;$('review').value=ownTags.review||'';$('reviews').replaceChildren(...rows.map(r=>el('p',`${r.author} · ${r.tags.rating??0} Sterne · ${r.tags.review||'Keine Notiz'} · ${flags.filter(f=>r.tags[flagKey(f)]).join(', ')}`)));$('reviewPanel').open=true;}
function playerSource(){return following||!previewTrack?roomSource:previewSource;}
function playerCatalog(){return following||!previewTrack?roomCatalog:previewCatalog;}
function playerTarget(){return following?room?.track:previewTrack??room?.track;}
function drawPlayerFlags(track){if(typeof refreshTrackTools==='function')refreshTrackTools().catch(e=>message(e.message));$('librarySync').hidden=false;$('syncLibraryTags').disabled=!playerCatalog()?.rights.applyLibraryTags;$('librarySync').title=playerCatalog()?.rights.applyLibraryTags?'':'In der Desktop-App für diese Einladung das Recht zur Tag-Übernahme erlauben.';$('playerTitle').textContent=track?`${track.artist} – ${track.title}`:'Noch kein Track zum Markieren';$('playerFlags').replaceChildren(...playerFlagOrder.map(flag=>{const key=flagKey(flag),custom=key.startsWith('custom');const button=el('button',custom?(customTagNames[key]||`Eigener Tag ${key.slice(-1)}`):flag);button.disabled=!track||playerTagBusy;button.setAttribute('aria-pressed',String(Boolean(playerTags[key])));button.classList.toggle('peer-tag',Boolean(playerOtherTags[key]));button.title=playerOtherTags[key]?`Markiert von: ${playerOtherTags[key]}`:'Von dir markiert';button.dataset.flag=key;button.onclick=()=>{if(key==='love'||key==='remixbootleg')showTagMenu(button,key);else togglePlayerFlag(flag).catch(e=>message(e.message));};if(custom)button.oncontextmenu=e=>{e.preventDefault();renameCustomTag(key).catch(e=>message(e.message));};return button;}));organizeCustomTags();$('playerAddTrack').disabled=!track||playerSource()!==source||!$('playerDestinations').value;}
async function updatePlayerTags(force=false){const track=playerTarget(),identity=track?`${playerSource()}:${track.id}`:'';if(!force&&identity===playerIdentity&&Date.now()-playerTagsAt<5000)return;const changed=identity!==playerIdentity;if(!changed&&!force&&document.querySelectorAll(".tag-submenu").length)return;playerIdentity=identity;const epoch=++playerEpoch;if(changed){playerTags={};playerOtherTags={};drawPlayerFlags(track);}if(!track)return;const attribution=await apiFor(playerSource(),`reviews?track=${track.id}&attribution=1`);if(epoch!==playerEpoch||identity!==playerIdentity)return;playerTags=attribution.own||{};playerOtherTags=attribution.others||{};customTagNames=attribution.labels||{};playerTagsAt=Date.now();drawPlayerFlags(track);}
async function togglePlayerFlag(flag){const track=playerTarget();if(!track||playerTagBusy)return;const currentSource=playerSource();playerTagBusy=true;drawPlayerFlags(track);try{await apiFor(currentSource,`reviews?track=${track.id}${$('syncLibraryTags').checked&&playerCatalog()?.rights.applyLibraryTags?'&library=true':''}`,'POST',{[flagKey(flag)]:!playerTags[flagKey(flag)]});if(playerSource()===currentSource){await updatePlayerTags(true);if(source===currentSource&&selected?.id===track.id)await reviews(selected);}message(`${flag} gespeichert.`);}finally{playerTagBusy=false;drawPlayerFlags(playerTarget());}}
action('playerAddTrack',async()=>{const track=playerTarget();if(!track||playerSource()!==source||!$('playerDestinations').value)throw new Error('Track und Zielplaylist auswählen.');await edit({action:'add',id:Number($('playerDestinations').value),trackIds:[track.id]});message('Player-Track zur gemeinsamen Playlist hinzugefügt.');});
$('loginForm').addEventListener('submit',async e=>{e.preventDefault();try{await request('/web/login','POST',{invitation:$('invitation').value.trim()});$('invitation').value='';await start();message('Verbunden.');}catch(error){message(error.message);}});
$('browserMode').onchange=()=>{renderSources();loadSource().catch(e=>message(e.message));};
$('sources').onchange=()=>{source=Number($('sources').value);search='';$('search').value='';loadSource().catch(e=>message(e.message));};
$('searchForm').addEventListener('submit',e=>{e.preventDefault();search=$('search').value;if($('searchScope').value!=='current'&&Number($('searchScope').value)!==source){source=Number($('searchScope').value);$('browserMode').value='all';renderSources();loadSource().catch(error=>message(error.message));}else loadTracks(true).catch(error=>message(error.message));});
action('more',()=>loadTracks(false));action('refresh',loadSource);action('logout',async()=>{await request('/web/logout','POST',{});loggedOut();});
action('listen',async()=>{if(typeof selectThisOutput==='function'&&await selectThisOutput())return;following=true;previewTrack=null;loadedTrack=null;await pollRoom();});action('pause',()=>following?command(room?.playing?'pause':'resume'):(audio.paused?audio.play():audio.pause()));action('next',()=>following?command('next'):privateStep(1));action('previous',()=>following?command('previous'):privateStep(-1));
$('seek').onchange=()=>{if(following&&room?.track)command('seek',{positionMs:Number($('seek').value)/1000*room.track.durationMs}).catch(e=>message(e.message));else if(Number.isFinite(audio.duration))audio.currentTime=Number($('seek').value)/1000*audio.duration;};
const browserVolumeKey='cratebase-browser-volume';
function savedBrowserVolume(){try{const saved=localStorage.getItem(browserVolumeKey);if(saved!==null&&saved.trim()!==''){const value=Number(saved);if(Number.isFinite(value)&&value>=0&&value<=100)return value;}}catch{}return 80;}
function saveBrowserVolume(){try{localStorage.setItem(browserVolumeKey,String(Math.round(audio.volume*100)));}catch{}}
function setBrowserVolume(value){if(!Number.isFinite(value))return;audio.volume=Math.max(0,Math.min(100,value))/100;saveBrowserVolume();}
audio.volume=savedBrowserVolume()/100;$('volume').value=Math.round(audio.volume*100);
audio.addEventListener('volumechange',saveBrowserVolume);
$('quality').onchange=()=>{try{localStorage.setItem('cratebase-stream-quality',$('quality').value);}catch{}const position=audio.currentTime,playing=!audio.paused;if(loadedTrack){setAudio(loadedTrack,position);if(playing)audio.play().catch(e=>message(e.message));}};
audio.onended=()=>{if(loadedRadioKey){loadedRadioKey=null;radioRetryAfter=performance.now()+500;}if(following)pollRoom().catch(e=>message(e.message));else privateStep(1).catch(e=>message(e.message));};audio.onerror=()=>{if(loadedRadioKey){loadedRadioKey=null;radioRetryAfter=performance.now()+2000;}if(audio.getAttribute('src'))message('Audio nicht erreichbar. Rechte, Datei oder Server-Encoder prüfen.');};
action('saveReview',async()=>{if(!selected)throw new Error('Bitte einen Track auswählen.');const tags={rating:Number($('rating').value),review:$('review').value};for(const f of flags)tags[flagKey(f)]=$(`tag${f}`).checked;await api(`reviews?track=${selected.id}${$('reviewSyncTags').checked&&catalog.rights.applyLibraryTags?'&library=true':''}`,'POST',tags);await reviews(selected);message('Deine Bewertung ist für Teilnehmer dieser Freigabe sichtbar.');});
async function edit(payload){const currentSource=source,currentNode=node;catalog=await api('catalog');if(source!==currentSource)return;await api('playlists','POST',payload,{'If-Match':catalog.revision,'X-Cratebase-Operation':operationId()});if(source!==currentSource)return;catalog=await api('catalog');node=catalog.nodes.some(n=>n.id===currentNode)?currentNode:catalog.rootId;const options=catalog.nodes.filter(n=>!n.folder).map(n=>{const o=el('option',n.name);o.value=n.id;return o;});$('destinations').replaceChildren(...options);$('playerDestinations').replaceChildren(...options.map(o=>o.cloneNode(true)));renderNodes();await loadTracks(true);}
action('createPlaylist',async()=>{const name=$('playlistName').value.trim();if(!name)throw new Error('Playlistnamen eingeben.');const parent=catalog.nodes.find(n=>n.id===node);await edit({action:'create',parentId:parent?.folder?node:parent?.parentId??catalog.rootId,name,folder:false});$('playlistName').value='';});
action('addTrack',async()=>{if(!selected)throw new Error('Bitte zuerst einen Track auswählen.');await edit({action:'add',id:Number($('destinations').value),trackIds:[selected.id]});message('Track zur gemeinsamen Playlist hinzugefügt.');});
action('loadFeed',async()=>{$('feed').replaceChildren(...(await api('feed')).map(f=>el('p',`${new Date(f.atUtc).toLocaleString()} · ${f.author} · ${f.title||''} · ${f.text}`)));});
function canQueue(){return roomSource>=0&&catalog?.rights.stream&&roomCatalog?.rights.listenTogether&&roomCatalog?.rights.stream;}
async function addRoomTrack(track,action){if(!canQueue())throw new Error('Zum gemeinsamen Abspielen muss eine Lobby mit Hörraum-Recht freigegeben sein.');const target=roomSource;if(!room)await pollRoom();const result=await apiFor(target,'room-add','POST',{fromSource:source,roomSource:target,trackId:track.id,node,search,options:browserOptions(),action,revision:room.revision,operation:operationId(),clientId:typeof presenceId!=='undefined'?presenceId:null,actorName:$('listeningVisibility').value==='public'?($('listenerName').value.trim()||'Gast'):'Privater Hörer'});if(roomSource===target){room=result;if(action==='play'){following=true;previewTrack=null;loadedTrack=null;}await applyRoom(result,0);}message(action==='enqueue'?'Track zur aktuellen Lobby-Warteschlange hinzugefügt.':'Track spielt in der aktuellen Lobby.');}
$('roomSource').onchange=async()=>{try{roomSource=Number($('roomSource').value);room=null;loadedTrack=null;roomCatalog=await apiFor(roomSource,'catalog');await pollRoom();await loadTracks(true);}catch(e){message(e.message);}};
action('localToggle',async()=>{if(audio.paused)await audio.play();else audio.pause();});
const hash=new URLSearchParams(location.hash.slice(1));if(hash.has('join')){$('invitation').value=hash.get('join');history.replaceState(null,'',location.pathname+location.search);}


$('playbackMode').onchange=()=>command('mode',{playbackMode:$('playbackMode').value}).catch(e=>message(e.message));

function option(value,label){const o=el('option',label);o.value=value;return o;}
function browserOptions(){return JSON.stringify({sort:$('sortField').value||'default',descending:$('sortDirection').value==='desc',searchField:$('searchField').value||'all',filters:appliedFilters});}
async function loadMetadata(){metadata=await api('metadata');$('searchField').replaceChildren(option('all','Allen Metadaten'),...metadata.map(f=>option(f.key,f.label)));$('sortField').replaceChildren(option('default','Quellen-Reihenfolge'),...metadata.map(f=>option(f.key,f.label)));}
function addFilter(){if(filterEditors.length>=24)return;const row=el('div'),field=el('select'),op=el('select'),value=el('input'),remove=el('button','×');field.setAttribute('aria-label','Filterfeld');op.setAttribute('aria-label','Vergleich');value.setAttribute('aria-label','Filterwert');field.replaceChildren(...metadata.map(f=>option(f.key,f.label)));field.value=metadata.some(f=>f.key==='bpm')?'bpm':metadata[0]?.key;const editor={row,field,op,value};function update(){const info=metadata.find(f=>f.key===field.value);op.replaceChildren(...(info?.operators||[]).map(o=>option(o.value,o.label)));value.placeholder=info?.kind===3?'Ja / Nein':info?.kind===2?'2026-11-16':'Wert';value.type='text';}field.onchange=update;op.onchange=()=>value.hidden=Number(op.value)>=8;update();remove.setAttribute('aria-label','Filter entfernen');remove.onclick=()=>{filterEditors=filterEditors.filter(e=>e!==editor);$('filterRows').replaceChildren(...filterEditors.map(e=>e.row));};row.append(field,op,value,remove);filterEditors.push(editor);$('filterRows').append(row);}
action('toggleFilters',()=>{$('filterPanel').hidden=!$('filterPanel').hidden;});action('newFilter',addFilter);
action('applyFilters',async()=>{appliedFilters=filterEditors.map(e=>({field:e.field.value,operator:Number(e.op.value),value:e.value.value}));await loadTracks(true);$('toggleFilters').textContent=`Filter (${appliedFilters.length})`;});
action('clearFilters',async()=>{filterEditors=[];appliedFilters=[];$('filterRows').replaceChildren();$('toggleFilters').textContent='Filter';await loadTracks(true);});
$('sortField').onchange=()=>loadTracks(true).catch(e=>message(e.message));$('sortDirection').onchange=$('sortField').onchange;$('searchField').onchange=$('sortField').onchange;

start().catch(e=>{if(!String(e.message).includes('401'))message(e.message);});

$('mixStyle').onchange=()=>command('automix',{mixStyle:$('mixStyle').value,...($('mixStyle').value!=='off'?{playbackMode:'dj'}:{})}).catch(e=>message(e.message));

$('outputDevice').onchange=async()=>{try{const desktop=$('outputDevice').value==='desktop';if(desktop){following=true;previewTrack=null;audio.pause();}await command('output',{outputDevice:desktop?'desktop':'browser'});}catch(e){message(e.message);}};

let linkPoll=null;
action('queueLink',async()=>{if(roomSource<0)throw new Error('Zuerst Lobby auswählen.');const target=roomSource;const result=await apiFor(target,'room-link','POST',{url:$('queueUrl').value.trim(),playlist:$('linkPlaylist').checked,maxItems:Number($('linkPlaylistLimit').value)||50});$('linkStatus').textContent=result.state;$('playDownloadedLink').hidden=true;clearInterval(linkPoll);linkPoll=setInterval(async()=>{try{const job=await apiFor(target,'room-link');$('linkStatus').textContent=job.state+(job.title?' · '+job.title:'')+(job.errors?.length?' · '+job.errors.join(' | '):'');if(!job.running){clearInterval(linkPoll);await pollRoom();if(job.trackId&&job.readyToPlay!==false){const completedSource=target,completedTrack=job.trackId;const play=$('playDownloadedLink');play.hidden=false;play.onclick=async()=>{try{if(roomSource!==completedSource)throw new Error('Zuerst die ursprüngliche Lobby auswählen.');await command('play',{trackId:completedTrack});following=true;previewTrack=null;loadedTrack=null;await pollRoom();}catch(e){message(e.message);}};$('linkStatus').textContent=job.state.startsWith('Download fehlgeschlagen:')?job.state+(job.title?' · '+job.title:''):(room?.track?.id===job.trackId?'Spielt im Raum':room?.queue?.some((e,i)=>i>room.index&&e.trackId===job.trackId)?job.state+' · wartet nach den vorigen Titeln':'Heruntergeladen · zum Starten „Jetzt im Raum abspielen“ wählen')+(job.title?' · '+job.title:'');}}}catch(e){clearInterval(linkPoll);message(e.message);}},1500);});
action('cancelLink',()=>apiFor(roomSource,'room-link','POST',{cancel:true}));

try{const sync=localStorage.getItem('cratebase-library-tags')==='true';$('syncLibraryTags').checked=sync;$('reviewSyncTags').checked=sync;}catch{}
for(const id of ['syncLibraryTags','reviewSyncTags'])$(id).onchange=()=>{const checked=$(id).checked;$('syncLibraryTags').checked=checked;$('reviewSyncTags').checked=checked;try{localStorage.setItem('cratebase-library-tags',String(checked));}catch{}};

function samePlayback(a,b){
 if(!a||!b)return false;if(a.id>0&&a.id===b.id)return true;if(a.contentHash&&b.contentHash&&a.contentHash.toLowerCase()===b.contentHash.toLowerCase())return true;
 const normalize=s=>String(s||'').normalize('NFKC').trim().replace(/\.(mp3|flac|wav|aiff?|m4a|aac|ogg|opus)$/i,'').replace(/\s+/g,' ').toLowerCase();
 const artist=normalize(a.artist||a.displayArtist),title=normalize(a.title||a.displayTitle);
 return Boolean(artist&&!['unknown','unknown artist','unbekannt'].includes(artist)&&title&&artist===normalize(b.artist||b.displayArtist)&&title===normalize(b.title||b.displayTitle)&&a.durationMs>0&&b.durationMs>0&&Math.abs(a.durationMs-b.durationMs)<=2000);
}
async function privateStep(direction){
 if(!privateContext)return;
 let wanted=privateIndex+direction;
 while(wanted>=0){
  if(wanted>=privateQueue.length){const page=await apiFor(privateContext.source,`tracks?node=${privateContext.node}&offset=${privateQueue.length}&search=${encodeURIComponent(privateContext.search)}&options=${encodeURIComponent(privateContext.options)}`);if(!page.tracks.length)return;privateQueue.push(...page.tracks);}
  const track=privateQueue[wanted];if(!track)return;
  if(samePlayback(previewTrack,track)){wanted+=direction;continue;}
  privateIndex=wanted;following=false;previewTrack=track;previewSource=privateContext.source;loadedTrack=track.id;await updatePlayerTags(true);setAudio(track.id,0,previewSource);await audio.play();return;
 }
}
$('listeningSession').onchange=async()=>{try{localStorage.setItem('cratebase-session-mode',$('listeningSession').value);if($('listeningSession').value==='room'){following=true;previewTrack=null;loadedTrack=null;await pollRoom();}else{if(ownDevices)await request('/web/devices/release','POST',{});following=false;audio.pause();previewTrack=null;loadedTrack=null;message('Eigene Session · Quelle auswählen und privat vorhören. Der Raum läuft für andere weiter.');}if(typeof heartbeat==='function')await heartbeat();}catch(e){message(e.message);}};

audio.ontimeupdate=()=>{if(!following&&Number.isFinite(audio.duration)){$('seek').value=audio.duration?audio.currentTime/audio.duration*1000:0;$('clock').textContent=time(audio.currentTime*1000)+' / '+time(audio.duration*1000);}};

// Output membership belongs to the paired owner, independently of public listener presence.
let ownDeviceReceivedAt=0;
let ownDevices=null,devicePolling=false,devicePairAttempted=false,lastOutputRevision=-1,lastVolumeRevision=-1;
function deviceOutputHere(){return ownDevices?ownDevices.selectedId===ownDevices.selfId:true;}
function updateDeviceChoices(){
 if(!ownDevices){$('outputDevice').replaceChildren(option('browser','Dieses Gerät · Browser'));$('outputDevice').disabled=false;return;}
 const select=$('outputDevice'),choices=ownDevices.devices;
 select.replaceChildren(...choices.map(d=>{const o=option(d.id,d.name+(d.online?'':' · offline'));o.disabled=!d.online;return o;}));select.value=ownDevices.selectedId||ownDevices.selfId;select.disabled=false;
 const device=choices.find(d=>d.id===select.value);if(device&&!$('volume').matches(':active'))$('volume').value=device.id===ownDevices.selfId?Math.round(audio.volume*100):device.volume;
 $('deviceStatus').textContent='Mit eigenen Geräten verbunden';
}
async function applyOwnDevices(state){ownDeviceReceivedAt=performance.now();
 if(ownDevices?.epoch!==state.epoch){lastOutputRevision=-1;lastVolumeRevision=-1;}ownDevices=state;
 if(state.desiredVolume!=null&&lastVolumeRevision<state.volumeRevision){lastVolumeRevision=state.volumeRevision;audio.volume=state.desiredVolume/100;}
 if(state.revision>lastOutputRevision){lastOutputRevision=state.revision;
  if(state.selectedId===state.selfId&&state.roomRoot){
   if(roomCatalog?.rootId!==state.roomRoot){for(const entry of sessionSources.filter(s=>s.rights?.listenTogether&&s.rights?.stream)){const c=await apiFor(entry.index,'catalog');if(c.rootId===state.roomRoot){roomSource=Number(entry.index);roomCatalog=c;$('roomSource').value=roomSource;break;}}}
   if(roomCatalog?.rootId!==state.roomRoot){audio.pause();message('Für diesen Raum fehlt diesem Browser noch eine Einladung.');}
   else{following=true;previewTrack=null;loadedTrack=null;await pollRoom();}
  }else if(state.selectedId&&following)audio.pause();
 }
 updateDeviceChoices();
}
async function pollDevices(){if(devicePolling||$('app').hidden)return;devicePolling=true;try{const result=await request('/web/devices/register','POST',{id:'browser',name:'Browser · '+(navigator.platform||'Web'),kind:'browser',volume:Math.round(audio.volume*100)});devicePairAttempted=true;await applyOwnDevices(result);}catch(e){if(ownDevices){ownDevices=null;updateDeviceChoices();}if(devicePairAttempted)$('deviceStatus').textContent='Geräteverbindung nicht erreichbar';}finally{devicePolling=false;}}
async function selectThisOutput(){if(!ownDevices)return false;await request('/web/devices/select','POST',{id:ownDevices.selfId,root:roomCatalog.rootId});await pollDevices();return true;}
action('pairDevices',async()=>{await request('/web/devices/pair','POST',{code:$('devicePairCode').value.trim()});$('devicePairCode').value='';await pollDevices();});
$('outputDevice').onchange=async()=>{try{
 if(ownDevices){await request('/web/devices/select','POST',{id:$('outputDevice').value,root:roomCatalog.rootId});following=true;previewTrack=null;await pollDevices();}
 else{following=true;previewTrack=null;await pollRoom();}
}catch(e){message(e.message);}};
let volumeTimer;
$('volume').oninput=()=>{const value=Number($('volume').value);if(!ownDevices){setBrowserVolume(value);return;}const id=$('outputDevice').value;if(id===ownDevices.selfId)setBrowserVolume(value);clearTimeout(volumeTimer);volumeTimer=setTimeout(()=>request('/web/devices/volume','POST',{id,volume:value}).catch(e=>message(e.message)),120);};
setInterval(pollDevices,2000);

let sourceRefreshBusy=false,announcedSourcesSignature='';
setInterval(async()=>{
 if($('app').hidden||sourceRefreshBusy)return;sourceRefreshBusy=true;
 try{const latest=await request('/web/session');const signature=JSON.stringify(latest.sources.map(s=>[s.index,s.name,s.kind]));if(signature!==announcedSourcesSignature){announcedSourcesSignature=signature;
  const previous=source;sessionSources=await distinctSessionSources(latest.sources);renderSources();$('searchScope').replaceChildren(option('current','Aktuelle Quelle'),...sessionSources.filter(s=>s.kind==='folder').map(s=>option(String(s.index),'Ordner · '+s.name)));
  if(source!==previous)await loadSource();
 }}catch(e){message(e.message);}finally{sourceRefreshBusy=false;}
},10000);



async function renameCustomTag(key){const name=prompt("Name für diesen Tag (max. 32 Zeichen)",customTagNames[key]||`Eigener Tag ${key.slice(-1)}`);if(name===null)return;await apiFor(playerSource(),"reviews?labels=1","POST",{key,name});await updatePlayerTags(true);}

function organizeCustomTags(){
 const buttons=[...$('playerFlags').querySelectorAll('button[data-flag^="custom"]')];if(!buttons.length)return;
 const details=el('details');details.className='custom-tags';details.open=sessionStorage.getItem('custom-tags-open')==='1';details.ontoggle=()=>sessionStorage.setItem('custom-tags-open',details.open?'1':'0');details.append(el('summary','Eigene Tags'));
 const grid=el('div');grid.className='custom-tag-grid';grid.append(...buttons);details.append(grid);
 const edit=el('button','Tag-Namen bearbeiten …');edit.onclick=()=>{const key=prompt('Welchen Tag umbenennen? Nummer 1–6','1');if(key&&/^[1-6]$/.test(key))renameCustomTag('custom'+key).catch(e=>message(e.message));};details.append(edit);$('playerFlags').append(details);
}
function showTagMenu(button,field){
 document.querySelectorAll('.tag-submenu').forEach(e=>e.remove());const panel=el('div');panel.className='tag-submenu';
 const variants=field==='love'?[['happylove','Happy'],['sadlove','Sad']]:[['remixrap','Rap'],['remixmetal','Metal'],['remixpop','Pop'],['remixschlager','Schlager / Ballermann'],['remixothers','Others']];
 for(const [key,label] of [['','Ohne Untertyp'],...variants,['remove','Markierung entfernen']]){const choice=el('button',label);choice.onclick=async()=>{panel.remove();const track=playerTarget();if(!track)return;const patch={[field]:key!=='remove'};variants.forEach(([f])=>patch[f]=f===key);try{await apiFor(playerSource(),`reviews?track=${track.id}${$('syncLibraryTags').checked&&playerCatalog()?.rights.applyLibraryTags?'&library=true':''}`,'POST',patch);await updatePlayerTags(true);}catch(e){message(e.message);}};panel.append(choice);}
 button.after(panel);
}

// Keep library navigation usable without changing the playback/audio elements.
(()=>{
 const app=document.getElementById('app'),room=document.getElementById('roomPanel');
 const read=(key,fallback)=>{try{return localStorage.getItem('cratebase-layout-'+key)??fallback;}catch{return fallback;}};
 const save=(key,value)=>{try{localStorage.setItem('cratebase-layout-'+key,value);}catch{}};
 const details=(id,title,children)=>{const d=document.createElement('details');d.id=id;d.className='compactSection';const summary=document.createElement('summary');summary.textContent=title;d.append(summary);for(const child of children)if(child)d.append(child);d.open=read(id,'false')==='true';d.addEventListener('toggle',()=>save(id,String(d.open)));return d;};
 const transport=room.querySelector('.toolbar'),advanced=document.createElement('div');advanced.className='roomAdvanced';
 for(const id of ['playbackMode','mixStyle','outputDevice','myDevices','listeningSession','listeningVisibility','quality']){const el=document.getElementById(id);advanced.append(el.closest('label')??el);}
 for(const id of ['listeningHistory','editMix'])advanced.append(document.getElementById(id));
 const lobby=document.getElementById('roomSource').closest('label');advanced.prepend(lobby);
 const extras=room.querySelector('.roomExtras');advanced.append(extras);
 const controls=details('roomSettings','Session, Geräte & DJ-Einstellungen',[advanced]);
 const metadata=details('roomTagging','Tags & Metadaten',[document.getElementById('playerPanel'),document.getElementById('inlineMetadata')]);
 const links=details('roomLinks','Links laden & Warteschlange',[room.querySelector('.roomFooter')]);
 const live=details('roomTransition','DJ-Waveforms & Übergang',[document.getElementById('liveTransitionWaves')]);
 const bar=document.createElement('div');bar.className='playerLayoutBar';
 const toggle=document.createElement('button');toggle.type='button';toggle.textContent='Player einklappen';
 const apply=collapsed=>{app.classList.toggle('playerCollapsed',collapsed);toggle.textContent=collapsed?'Player ausklappen':'Player einklappen';toggle.setAttribute('aria-expanded',String(!collapsed));save('playerCollapsed',String(collapsed));};
 toggle.onclick=()=>apply(!app.classList.contains('playerCollapsed'));bar.append(toggle);
 const height=document.createElement('input');height.type='range';height.min='130';height.max='540';height.step='10';height.value=read('playerHeight','180');height.setAttribute('aria-label','Playerhöhe');
 const resize=()=>{app.style.setProperty('--player-height',Math.max(130,Math.min(540,Number(height.value)||180))+'px');save('playerHeight',height.value);};height.oninput=resize;resize();
 const label=document.createElement('label');label.textContent='Playerhöhe ';label.append(height);bar.append(label);
 room.prepend(bar);room.append(controls,live,metadata,links);apply(read('playerCollapsed','false')==='true');
 const sourceToggle=document.createElement('button');sourceToggle.type='button';sourceToggle.id='toggleSources';sourceToggle.textContent='Quellen';
 const sourceApply=hidden=>{app.classList.toggle('sourcesCollapsed',hidden);sourceToggle.setAttribute('aria-expanded',String(!hidden));save('sourcesCollapsed',String(hidden));};
 sourceToggle.onclick=()=>sourceApply(!app.classList.contains('sourcesCollapsed'));document.querySelector('.library>.toolbar').prepend(sourceToggle);const closeSources=document.createElement('button');closeSources.type='button';closeSources.textContent='Quellen schließen';closeSources.className='closeSources';closeSources.onclick=()=>sourceApply(true);document.querySelector('#app>aside').prepend(closeSources);sourceApply(read('sourcesCollapsed',matchMedia('(max-width:640px)').matches?'true':'false')==='true');
})();

$('excludeParts').onchange=()=>command('mode',{playbackMode:room?.playbackMode||'dj',shufflePreferences:{...(room?.shufflePreferences||{}),excludeAcapellaInstrumental:$('excludeParts').checked}}).catch(e=>message(e.message));
