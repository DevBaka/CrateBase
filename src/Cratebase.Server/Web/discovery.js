'use strict';
// Reuses the selected lobby's existing authenticated connection and permissions.
(()=>{
 const host=document.querySelector('.library');if(!host)return;
 const open=el('button','Musik entdecken / neue Releases');open.id='openDiscovery';host.prepend(open);
 const dialog=el('dialog');dialog.id='discoveryDialog';dialog.style.cssText='width:min(1000px,94vw);max-height:88dvh;overflow:auto';document.body.append(dialog);
 const bar=el('div');bar.className='toolbar';bar.append(el('h2','Musik entdecken · YouTube Music'));const close=el('button','Schließen');close.onclick=()=>dialog.close();bar.append(close);dialog.append(bar);
 const modes=[['genre','Genre / Künstler'],['releases','Neuerscheinungen · Albumjahr'],['recommendations','Vorschläge zu einer Playlist'],['playlist','Songs aus einer Playlist']];
 const mode=el('select');for(const [value,label] of modes){const option=el('option',label);option.value=value;mode.append(option);}
 mode.setAttribute('aria-label','Entdecken-Modus');
 const query=el('input');query.placeholder='Genre, Künstler oder öffentlicher Playlist-Link';query.style.cssText='flex:1;min-width:220px';query.maxLength=300;query.setAttribute('aria-label','Genre oder öffentliche Playlist');
 const year=el('input');year.type='number';year.min='1900';year.max=String(new Date().getFullYear()+1);year.value=String(new Date().getFullYear());year.style.width='6em';year.setAttribute('aria-label','Veröffentlichungsjahr');
 const videos=el('input');videos.type='checkbox';const videoLabel=el('label');videoLabel.append(videos,document.createTextNode('Auch offizielle Musikvideos'));
 try{const saved=JSON.parse(localStorage.getItem('cratebase-discovery')||'null');if(saved){mode.value=saved.mode||'genre';query.value=saved.query||'';videos.checked=!!saved.includeMusicVideos;if(saved.year)year.value=saved.year;}}catch{}
 mode.onchange=()=>{year.disabled=mode.value!=='releases';};mode.onchange();
 const form=el('div');form.className='toolbar';const search=el('button','Vorschläge suchen');form.append(mode,query,year,videoLabel,search);dialog.append(form);
 const transport=el('div');transport.className='toolbar';const start=el('button','Autoplay / Radio starten'),stop=el('button','Autoplay stoppen');start.disabled=true;transport.append(start,stop);dialog.append(transport);
 dialog.append(el('p','Radio startet den ersten Kandidaten nach dem Laden im ausgewählten Hörraum. Maximal zwei Titel voraus; Stoppen beendet das Nachladen. Beim Quellen- oder Moduswechsel endet Autoplay. Schließen dieses Fensters lässt es weiterlaufen.'));
 const status=el('p');status.setAttribute('role','status');const note=el('p'),list=el('div');dialog.append(status,note,list);
 let source=-1,busy=false,polling=false,fingerprint='';
 function apply(snapshot){status.textContent=snapshot.status+(snapshot.loaded?` · ${snapshot.loaded} Titel geladen`:'');start.disabled=snapshot.running||!snapshot.result.tracks.length;note.textContent=snapshot.result.note;const key=JSON.stringify(snapshot.result.tracks);if(key===fingerprint)return;fingerprint=key;list.replaceChildren();
  for(const track of snapshot.result.tracks){const row=el('div');row.style.cssText='padding:10px;border-bottom:1px solid #39464d';row.append(el('strong',`${track.artist} · ${track.title}`),el('p',`${Math.floor(track.durationSeconds/60)}:${String(track.durationSeconds%60).padStart(2,'0')} · ${track.album} · ${track.releaseYear?'Veröffentlichungsjahr: '+track.releaseYear:'Veröffentlichung unbekannt'} · ${track.musicVideo?'Musikvideo':'Katalogsong'}`),el('small',track.reason));const actions=el('div');actions.className='toolbar';const link=el('a','Auf YouTube Music');link.href=track.url;link.target='_blank';link.rel='noopener noreferrer';const enqueue=el('button','Laden & einreihen');enqueue.onclick=()=>work(()=>send({action:'enqueue',videoId:track.videoId}));actions.append(link,enqueue);row.append(actions);list.append(row);}
 }
 async function send(command){if(source!==roomSource)throw new Error('Lobby geändert. Entdecken-Fenster schließen und erneut öffnen.');const snapshot=await apiFor(source,'discovery',command?'POST':'GET',command);apply(snapshot);return snapshot;}
 async function work(fn){if(busy)return;busy=true;search.disabled=true;start.disabled=true;try{await fn();}catch(e){status.textContent=e.message;}finally{busy=false;search.disabled=false;}}
 open.onclick=()=>work(async()=>{if(roomSource<0)throw new Error('Zuerst eine gemeinsame Lobby auswählen.');source=roomSource;fingerprint='';dialog.showModal();status.textContent='Entdecken wird geladen …';await send();});
 search.onclick=()=>work(async()=>{const request={query:query.value.trim(),mode:mode.value,year:mode.value==='releases'?Number(year.value):null,includeMusicVideos:videos.checked};localStorage.setItem('cratebase-discovery',JSON.stringify(request));status.textContent='YouTube Music wird abgefragt …';await send({action:'search',search:request});});
 start.onclick=()=>work(async()=>{await send({action:'start'});});stop.onclick=()=>work(()=>send({action:'stop'}));
 setInterval(async()=>{if(!dialog.open||busy||polling||source!==roomSource)return;polling=true;try{await send();}catch(e){status.textContent=e.message;}finally{polling=false;}},2500);
})();
