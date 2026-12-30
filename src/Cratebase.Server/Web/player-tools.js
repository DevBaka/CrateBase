'use strict';
let trackTools=null,toolsIdentity='',toolsBusy=false,archiveBusy=false;
const presenceId=(()=>{let id=sessionStorage.getItem('cratebase-listener-id');if(!id){id=operationId();sessionStorage.setItem('cratebase-listener-id',id);}return id;})();
let presenceSequence=Number(sessionStorage.getItem('cratebase-presence-sequence'))||Date.now();
function nextPresenceSequence(){presenceSequence=Math.max(presenceSequence+1,Date.now());sessionStorage.setItem('cratebase-presence-sequence',String(presenceSequence));return presenceSequence;}
$('listenerName').value=localStorage.getItem('cratebase-listener-name')||'Gast';
$('listenerName').onchange=()=>localStorage.setItem('cratebase-listener-name',$('listenerName').value.trim()||'Gast');
$('listeningVisibility').value=localStorage.getItem('cratebase-listening-visibility')||'public';
$('listeningVisibility').onchange=()=>{localStorage.setItem('cratebase-listening-visibility',$('listeningVisibility').value);heartbeat().catch(e=>message(e.message));};
let lastAudibleMediaTime=0,lastAudibleProgressAt=-Infinity;
audio.addEventListener('timeupdate',()=>{const t=audio.currentTime;if(t>lastAudibleMediaTime+.025&&t-lastAudibleMediaTime<2)lastAudibleProgressAt=performance.now();lastAudibleMediaTime=t;});
function isActuallyListening(){return !audio.paused&&!audio.ended&&!audio.muted&&audio.volume>0&&audio.readyState>=3&&performance.now()-lastAudibleProgressAt<2500;}
let presenceEventTimer;
for(const event of ['playing','pause','ended','waiting','volumechange'])audio.addEventListener(event,()=>{clearTimeout(presenceEventTimer);presenceEventTimer=setTimeout(()=>heartbeat().catch(()=>{}),100);});
async function heartbeat(){if($('app').hidden||roomSource<0)return;const visible=$('listeningVisibility').value==='public',track=following?room?.track:previewTrack;const received=await apiFor(roomSource,'presence','POST',{client:presenceId,name:$('listenerName').value.trim()||'Gast',listening:isActuallyListening(),device:'browser',public:visible,session:following?'room':'own',sequence:nextPresenceSequence(),title:visible?track?.title:null,artist:visible?track?.artist:null});const rows=received;$('listenerSummary').textContent=`${rows.filter(r=>r.listening&&r.session!=='own').length} hören mit · ${rows.length} Geräte verbunden`;$('listenerList').replaceChildren(...rows.map(r=>el('p',`${r.status==='unconfirmed'?'◌ Wiedergabe noch unbestätigt':r.session==='own'?'Eigene Session':r.listening?'● Hört mit':'○ Verbunden · hört hier nicht mit'} · ${r.name} · ${r.device}${r.title?' · '+r.title:''}`)));}
async function archiveStatus(){if(roomSource<0)return;const job=await apiFor(roomSource,'collection-export');$('archiveStatus').textContent=job.status+(job.total?` · ${job.done}/${job.total}`:'')+(job.nextExportUtc?` · Neuer Export ab ${new Date(job.nextExportUtc).toLocaleString()}`:'');$('archiveDownload').hidden=!job.ready;$('archiveDownload').href=url('collection-export/file',roomSource);$('prepareArchive').disabled=job.running||Boolean(job.nextExportUtc&&new Date(job.nextExportUtc)>new Date());}
action('prepareArchive',async()=>{await apiFor(roomSource,'collection-export','POST',{});await archiveStatus();});
action('openDesktop',async()=>{const result=await request(`/web/desktop-link?source=${roomSource}`);location.href=result.link;following=true;audio.pause();message('Desktop-App wird mit diesem Hörraum verbunden. Die Library bleibt bedienbar.');});
function toolPosition(){return following?audibleRoomPosition():audio.currentTime*1000;}
function paintPlayerWave(){const svg=$('playerWave');svg.replaceChildren();if(!trackTools?.wave)return;const ns='http://www.w3.org/2000/svg';const add=(tag,attrs)=>{const n=document.createElementNS(ns,tag);for(const [k,v] of Object.entries(attrs))n.setAttribute(k,String(v));svg.append(n);return n;};const wave=trackTools.wave;for(let band=0;band<3;band++){let d='';wave.forEach((c,i)=>{const x=i*1000/wave.length,h=Math.min(48,Math.max(0,c[band])*48);d+=`M${x},${50-h}V${50+h}`;});add('path',{d,stroke:['#bd5860','#69b75a','#66a7df'][band],'stroke-width':Math.max(.6,1000/wave.length),opacity:.8});}const duration=trackTools.track.durationMs||1;for(const cue of trackTools.cues){const x=cue.positionMs/duration*1000;add('line',{x1:x,x2:x,y1:0,y2:100,stroke:'#f4cf6b'});add('text',{x:x+3,y:12,fill:'#fff','font-size':18}).textContent=cue.name;}const x=toolPosition()/duration*1000;add('line',{id:'playerWaveCursor',x1:x,x2:x,y1:0,y2:100,stroke:'#fff','stroke-width':2});}
async function refreshTrackTools(force=false){const track=playerTarget(),identity=track?`${playerSource()}:${track.id}`:'';if(!track){trackTools=null;toolsIdentity='';renderInlineMetadata();paintPlayerWave();return;}if(toolsBusy||(!force&&identity===toolsIdentity&&!trackTools?.pending))return;toolsBusy=true;try{const data=await apiFor(playerSource(),`track-tools?track=${track.id}`);if(identity!==`${playerSource()}:${playerTarget()?.id}`)return;trackTools=data;toolsIdentity=identity;renderInlineMetadata();paintPlayerWave();}finally{toolsBusy=false;}}
const toolFields=[['rating','Energie / Bewertung','number'],['genre','Genre','text'],['subGenre','Subgenre','text'],['comment','Kommentar 1','text'],['comment2','Kommentar 2','text'],['bpm','BPM','number']];
// Each draft retains its source and track ID, including when playback changes during the debounce.
const metadataDrafts=new Map();let metadataIdentity='';
function metadataStatus(identity,text){if(metadataIdentity===identity)$('metadataStatus').textContent=text;}
function renderInlineMetadata(){
 const identity=toolsIdentity;
 if(identity===metadataIdentity&&$('trackMetadata').children.length)return;
 if(metadataIdentity){const previous=metadataDrafts.get(metadataIdentity);if(previous){clearTimeout(previous.timer);saveMetadataDraft(previous);}}
 metadataIdentity=identity;
 const track=trackTools?.track,editable=Boolean(trackTools?.editable);
 $('trackMetadata').replaceChildren(...toolFields.map(([key,label,type])=>{
  const row=el('label',label.replace('Energie / Bewertung','Bewertung')+' '),input=el('input');input.id='meta-'+key;input.type=type;input.value=track?.[key]??'';input.disabled=!track||!editable;
  if(type==='text')input.maxLength=key.startsWith('comment')?4000:200;
  if(key==='rating'){input.min=0;input.max=5;input.step=1;}
  if(key==='bpm'){input.min=20;input.max=400;input.step=.01;}
  input.oninput=()=>{
   if(identity!==`${playerSource()}:${playerTarget()?.id}`){message('Track gewechselt. Bitte das Feld des neuen Tracks bearbeiten.');refreshTrackTools(true).catch(e=>message(e.message));return;}
   if(!input.checkValidity()){metadataStatus(identity,'Ungültiger Wert – noch nicht gespeichert.');return;}
   if(type==='number'&&input.value===''){metadataStatus(identity,'Bitte einen Wert eingeben – noch nicht gespeichert.');return;}
   let draft=metadataDrafts.get(identity);if(!draft){draft={identity,source:playerSource(),trackId:track.id,patch:{},saving:false,timer:null};metadataDrafts.set(identity,draft);}
   draft.patch[key]=type==='number'?Number(input.value):input.value;clearTimeout(draft.timer);metadataStatus(identity,'Änderungen werden gespeichert …');draft.timer=setTimeout(()=>saveMetadataDraft(draft),650);
  };
  input.onblur=()=>{const draft=metadataDrafts.get(identity);if(draft){clearTimeout(draft.timer);saveMetadataDraft(draft);}};
  row.append(input);return row;
 }));
 const pending=metadataDrafts.get(identity);
 if(pending){for(const [key,value] of Object.entries(pending.patch))$('meta-'+key).value=value;metadataStatus(identity,'Änderungen werden gespeichert …');}
 else $('metadataStatus').textContent=!track?'Noch kein Track':editable?'Änderungen werden automatisch gespeichert.':'Nur lesen · Metadaten-Bearbeitung nicht freigegeben.';
}
async function saveMetadataDraft(draft){
 if(draft.saving||!Object.keys(draft.patch).length)return;
 draft.saving=true;const patch=draft.patch;draft.patch={};metadataStatus(draft.identity,'Speichert …');
 try{
  await apiFor(draft.source,`track-tools?track=${draft.trackId}`,'POST',{metadata:patch});
  if(toolsIdentity===draft.identity&&trackTools)Object.assign(trackTools.track,patch);
  metadataStatus(draft.identity,'Gespeichert.');
 }catch(e){draft.patch={...patch,...draft.patch};metadataStatus(draft.identity,'Nicht gespeichert · '+e.message);message('Metadaten nicht gespeichert: '+e.message);draft.saving=false;return;}
 draft.saving=false;
 if(Object.keys(draft.patch).length){await saveMetadataDraft(draft);}else metadataDrafts.delete(draft.identity);
}
renderInlineMetadata();
function showCueList(){$('cueList').replaceChildren(...trackTools.cues.map(c=>{const row=el('div');const name=el('input');name.value=c.name;name.maxLength=80;name.disabled=!trackTools.editable;name.oninput=()=>c.name=name.value;const seek=el('button',time(c.positionMs));seek.onclick=()=>seekTools(c.positionMs);const remove=el('button','Entfernen');remove.disabled=!trackTools.editable;remove.onclick=()=>{trackTools.cues=trackTools.cues.filter(x=>x.id!==c.id);showCueList();paintPlayerWave();};row.append(name,seek,remove);return row;}));}
async function seekTools(ms){try{if(following||!previewTrack)await command('seek',{positionMs:ms});else audio.currentTime=ms/1000;}catch(e){message(e.message);}}
action('editTrackTools',async()=>{await refreshTrackTools(true);if(!trackTools)throw new Error('Zuerst Track auswählen.');$('trackToolStatus').textContent=trackTools.editable?'Ändert freigegebene Hauptbibliothek; Cues bleiben nur in Cratebase.':'Nur lesen: Metadaten-Recht fehlt.';$('addCue').disabled=$('saveTrackTools').disabled=!trackTools.editable;showCueList();$('trackTools').showModal();});
action('closeTrackTools',()=>{$('trackTools').close();toolsIdentity='';});
action('addCue',()=>{if(!trackTools?.editable||trackTools.cues.length>=32)return;trackTools.cues.push({id:operationId(),positionMs:Math.min(trackTools.track.durationMs,Math.max(0,toolPosition())),name:`Cue ${trackTools.cues.length+1}`});showCueList();paintPlayerWave();});
action('saveTrackTools',async()=>{if(toolsIdentity!==`${playerSource()}:${playerTarget()?.id}`)throw new Error('Track gewechselt. Editor erneut öffnen.');await apiFor(playerSource(),`track-tools?track=${trackTools.track.id}`,'POST',{cues:trackTools.cues});$('trackTools').close();await refreshTrackTools(true);message('Cratebase-Cues gespeichert.');});
$('playerWave').onclick=e=>{if(!trackTools)return;const r=$('playerWave').getBoundingClientRect();seekTools(Math.max(0,Math.min(1,(e.clientX-r.left)/r.width))*trackTools.track.durationMs);};
$('seek').onchange=()=>{const track=playerTarget();if(track)seekTools(Number($('seek').value)/1000*track.durationMs);};
audio.addEventListener('timeupdate',updatePlayerWaveCursor);
setInterval(()=>{heartbeat().catch(()=>{});if(!archiveBusy&&roomSource>=0&&!$('app').hidden){archiveBusy=true;archiveStatus().catch(()=>{}).finally(()=>archiveBusy=false);}if(!$('trackTools').open)refreshTrackTools().catch(()=>{});},5000);
let shuffleFromSource=0,shuffleRoomSource=-1,shuffleNode=null,shuffleSearch='',shuffleOptions=null,historySource=-1;
action('shuffleSource',()=>{if(roomSource<0)throw new Error('Zuerst eine freigegebene Hörraum-Lobby auswählen.');shuffleFromSource=source;shuffleRoomSource=roomSource;shuffleNode=node;shuffleSearch=search;shuffleOptions=browserOptions();$('shuffleSourceName').textContent=$('title').textContent+' · einschließlich Unterordnern';const prefs=room?.shufflePreferences||{};$('shuffleInclude').value=prefs.include||'';$('shuffleExclude').value=prefs.exclude||'';$('shuffleClub').checked=Boolean(prefs.clubOnly);$('shuffleTrash').checked=prefs.excludeTrash!==false;$('shuffleParts').checked=prefs.excludeAcapellaInstrumental!==false;$('shuffleStatus').textContent='';$('shuffleDialog').showModal();});
action('closeShuffle',()=>{$('shuffleDialog').close();});
action('startSourceShuffle',async()=>{const button=$('startSourceShuffle');button.disabled=true;$('shuffleStatus').textContent='Quelle wird geprüft und gemischt …';try{if(!room)await pollRoom();const result=await apiFor(shuffleRoomSource,'room-shuffle','POST',{fromSource:shuffleFromSource,roomSource:shuffleRoomSource,node:shuffleNode,search:shuffleSearch,options:shuffleOptions,revision:room.revision,operation:operationId(),clientId:typeof presenceId!=='undefined'?presenceId:null,actorName:$('listeningVisibility').value==='public'?($('listenerName').value.trim()||'Gast'):'Privater Hörer',preferences:{include:$('shuffleInclude').value,exclude:$('shuffleExclude').value,clubOnly:$('shuffleClub').checked,excludeTrash:$('shuffleTrash').checked,excludeAcapellaInstrumental:$('shuffleParts').checked}});if(roomSource===shuffleRoomSource){room=result;following=true;previewTrack=null;loadedTrack=null;await applyRoom(result,0);}$('shuffleDialog').close();message('Auto-Shuffle gestartet · tatsächliche Trackstarts werden in der Hörhistorie gespeichert.');}catch(e){$('shuffleStatus').textContent=e.message;}finally{button.disabled=false;}});
async function showListeningSession(){const id=$('historySessions').value;if(!id){$('historyEntries').replaceChildren();return;}const data=await apiFor(historySource,`listening-history?session=${encodeURIComponent(id)}`);$('historyEntries').replaceChildren(...data.entries.map(e=>el('li',`${new Date(e.startedUtc).toLocaleTimeString()} · ${e.artist} – ${e.title}`)));$('saveHistoryPlaylist').disabled=!sessionSources.find(s=>Number(s.index)===historySource)?.rights.editPlaylists;$('historyStatus').textContent=`${data.entries.length} tatsächliche Trackstarts. Kurzes Anspielen kann enthalten sein.`;}
action('listeningHistory',async()=>{if(roomSource<0)throw new Error('Kein Hörraum ausgewählt.');historySource=roomSource;const sessions=await apiFor(historySource,'listening-history');$('historySessions').replaceChildren(...sessions.map(s=>{const o=el('option',`${new Date(s.startedUtc).toLocaleString()} · ${s.name} · ${s.count} Starts`);o.value=s.id;return o;}));$('historyStatus').textContent=sessions.length?'':'Noch keine Session gespeichert.';$('listeningHistoryDialog').showModal();await showListeningSession();});
$('historySessions').onchange=()=>showListeningSession().catch(e=>message(e.message));
action('saveHistoryPlaylist',async()=>{const result=await apiFor(historySource,'listening-history','POST',{sessionId:$('historySessions').value});$('historyStatus').textContent=`${result.saved} Tracks als Playlist gespeichert${result.skipped?' · '+result.skipped+' Tracks außerhalb dieser Freigabe ausgelassen':''}. Für Traktor anschließend NML exportieren.`;});
action('closeHistory',()=>{$('listeningHistoryDialog').close();});

let draggingTimeline=false;
$('seek').addEventListener('pointerdown',()=>draggingTimeline=true);
$('seek').addEventListener('pointerup',()=>draggingTimeline=false);
$('seek').addEventListener('pointercancel',()=>draggingTimeline=false);
function updatePlayerWaveCursor(){
 if($('app').hidden)return;
 const track=following?room?.track:previewTrack;if(!track)return;
 const ms=toolPosition(),duration=track.durationMs||1,cursor=document.getElementById('playerWaveCursor');
 // A late waveform response may still belong to the previous track.
 if(cursor&&trackTools?.track?.id===track.id){const x=Math.max(0,Math.min(1000,ms/duration*1000));cursor.setAttribute('x1',x);cursor.setAttribute('x2',x);}
 if(!draggingTimeline)$('seek').value=Math.max(0,Math.min(1000,ms/duration*1000));
 const clock=time(ms)+' / '+time(duration);if($('clock').textContent!==clock)$('clock').textContent=clock;
}
function animatePlayerWaveCursor(){updatePlayerWaveCursor();requestAnimationFrame(animatePlayerWaveCursor);}
requestAnimationFrame(animatePlayerWaveCursor);
