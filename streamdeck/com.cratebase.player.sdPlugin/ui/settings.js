let socket, context, action, settings = {};
const byId = id => document.getElementById(id);
function send(event,payload) { if (socket?.readyState === WebSocket.OPEN) socket.send(JSON.stringify({event,context,action,payload})); }
function catalog() { byId('status').textContent='Cratebase wird abgefragt …';send('sendToPlugin',{request:'catalog'}); }
function preserve(select,value,label) { if (!Array.from(select.options).some(o=>o.value===String(value)) && value) select.add(new Option(`${label || value} (derzeit nicht verfügbar)`,String(value))); select.value=String(value || ''); }
function apply() { byId('direction').value=settings.direction || 'up';byId('step').value=settings.step ?? 5;preserve(byId('field'),settings.field || 'club',settings.label || 'Club');preserve(byId('playlistId'),settings.playlistId,settings.playlistLabel); }
window.connectElgatoStreamDeckSocket = (port,uuid,register,info,actionInfo) => {
  const data=JSON.parse(actionInfo);context=uuid;action=data.action;settings=data.payload?.settings || {};
  const kind=action.split('.').at(-1);if (['tag','volume','playlist'].includes(kind)) byId(kind).classList.remove('hidden');
  socket=new WebSocket(`ws://127.0.0.1:${Number(port)}`);
  socket.onopen=()=>{socket.send(JSON.stringify({event:register,uuid}));apply();catalog();};
  socket.onmessage=event=>{const message=JSON.parse(event.data);if(message.event==='didReceiveSettings'){settings=message.payload.settings || {};apply();}
    if(message.event==='sendToPropertyInspector') {if(message.payload.catalog){const data=message.payload.catalog;byId('field').replaceChildren(...data.tags.map(t=>new Option(t.label,t.key)));byId('playlistId').replaceChildren(new Option('Playlist auswählen',''),...data.playlists.map(p=>new Option(p.name,String(p.id))));apply();byId('status').textContent=`Verbunden · ${data.tags.length} Tags · ${data.playlists.length} Playlisten`;}if(message.payload.error)byId('status').textContent=message.payload.error;}
  };
};
for (const id of ['field','playlistId','direction','step']) byId(id).addEventListener('change',()=>{
  if(id==='step'&&(!byId(id).checkValidity()||byId(id).value==='')){byId('status').textContent='Schrittgröße zwischen 0,1 und 100 wählen.';return;}
  settings={...settings,field:byId('field').value || settings.field || 'club',label:byId('field').selectedOptions[0]?.textContent || settings.label,playlistId:byId('playlistId').value || settings.playlistId,playlistLabel:byId('playlistId').selectedOptions[0]?.textContent || settings.playlistLabel,direction:byId('direction').value,step:Number(byId('step').value)};send('setSettings',settings);
});
byId('refresh').onclick=catalog;
