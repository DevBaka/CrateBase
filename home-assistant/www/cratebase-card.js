/* Cratebase dashboard: no owner API key is sent to the browser. */
class CratebaseCard extends HTMLElement {
  setConfig(config) {
    if (!config.entity) throw new Error("Cratebase: entity auswählen");
    this.config = {volume_step: 5, show_tags: true, ...config};
    this.history = []; this.node = ""; this.page = null; this.seq = 0;
    if (this.root) {this.tagSignature=null;this.el("list").replaceChildren();this.el("invitation").value="";this.el("invitation").hidden=true;if(this._hass)this.hass=this._hass;return;}
    this.root = this.attachShadow({mode: "open"});
    this.root.innerHTML = `<style>
      :host{display:block}[hidden]{display:none!important}ha-card{padding:16px;overflow:hidden}h3{margin:0;font-size:19px;line-height:1.35;overflow-wrap:anywhere}.artist,.note{color:var(--secondary-text-color);font-size:13px;margin:4px 0 10px}.row{display:flex;align-items:center;gap:6px;flex-wrap:wrap;margin:8px 0}button,input,select{font:inherit;color:var(--primary-text-color);border:1px solid var(--divider-color);border-radius:8px;background:var(--card-background-color);padding:9px;min-height:40px}button{cursor:pointer}button:disabled{opacity:.45;cursor:default}input[type=range]{padding:0;min-height:24px;flex:1;min-width:100px;accent-color:var(--primary-color)}input[type=search]{flex:1;min-width:120px}.tags{display:flex;flex-wrap:wrap;gap:5px;margin:10px 0}.tags button{font-size:12px;padding:5px 9px;min-height:32px}.tags .own{background:#087d58;color:white;border-color:#1ed797}.tags .peer{background:#125d91;color:white;border-color:#42abf0}.browser{border-top:1px solid var(--divider-color);margin-top:12px}.list{overflow:auto;max-height:420px;overscroll-behavior:contain}.item{width:100%;display:flex;flex-direction:column;text-align:left;border:0;border-bottom:1px solid var(--divider-color);border-radius:0;padding:10px}.item span{color:var(--secondary-text-color);font-size:12px}.error{color:var(--error-color);font-size:13px;white-space:pre-wrap}summary{cursor:pointer;padding:12px 0}select{max-width:100%}.taghelp{font-size:11px;color:var(--secondary-text-color)}.position{font-variant-numeric:tabular-nums;font-size:12px}
      </style><ha-card><h3 id="title"></h3><div class="artist" id="artist"></div>
      <div class="row"><button id="previous" title="Vorheriger Song" aria-label="Vorheriger Song">⏮</button><button id="toggle" title="Play / Pause" aria-label="Play / Pause">▶</button><button id="next" title="Nächster Song" aria-label="Nächster Song">⏭</button><button id="quieter" title="Leiser">−</button><input id="volume" aria-label="Lautstärke" type="range" min="0" max="100" step="1"><button id="louder" title="Lauter">＋</button></div>
      <div class="row"><input id="seek" aria-label="Songposition" type="range" min="0" max="1" step="1"><span class="position" id="position"></span></div>
      <div class="note" id="mode"></div><div class="taghelp" id="taghelp">Grün: von dir · Blau: von anderen</div><div class="tags" id="tags"></div>
      <details id="playlist"><summary>Aktuellen Song in Playlist aufnehmen</summary><div class="row"><select id="playlists" aria-label="Ziel-Playlist"></select><button id="add">Hinzufügen</button></div></details>
      <details class="browser" id="browser"><summary>Musik durchsuchen · Ordner & Playlisten</summary><div class="row"><button id="back">← Zurück</button><button id="home">⌂</button><input id="search" type="search" placeholder="Titel, Artist, Genre …" aria-label="Musik suchen"><button id="find">Suchen</button></div><div class="note" id="location"></div><div class="list" id="list"></div><button id="more" hidden>Weitere Songs laden</button></details><details><summary>PC-Freigabelink · Administrator</summary><button id="invite">Freigabelink abrufen</button><textarea id="invitation" readonly hidden style="width:100%;height:90px;box-sizing:border-box" aria-label="Privater PC-Freigabelink"></textarea><div class="note">Diesen privaten Link auf dem anderen PC im Verbindungsassistenten einfügen.</div></details><div role="status" class="error" id="error"></div></ha-card>`;
    this.el = id => this.root.getElementById(id);
    for (const action of ["previous", "toggle", "next"]) this.el(action).onclick = () => this.control(action);
    this.el("quieter").onclick = () => this.control("volume", {delta: -this.step()});
    this.el("louder").onclick = () => this.control("volume", {delta: this.step()});
    this.el("volume").onchange = e => this.service("volume_set", {volume_level: Number(e.target.value) / 100});
    this.el("seek").onchange = e => this.service("media_seek", {seek_position: Number(e.target.value)});
    this.el("browser").ontoggle = () => {if (this.el("browser").open && !this.page) this.browse("");};
    this.el("playlist").ontoggle = () => {if(this.el("playlist").open) this.catalog();};
    this.el("back").onclick = () => {if(this.history.length) this.browse(this.history.pop(), false);};
    this.el("home").onclick = () => {this.history=[];this.el("search").value="";this.browse("", false);};
    this.el("find").onclick = () => this.browse(this.node, false, this.el("search").value);
    this.el("search").onkeydown = e => {if(e.key === "Enter") this.el("find").click();};
    this.el("more").onclick = () => this.browse(this.page.next, false, undefined, true);
    this.el("invite").onclick=async()=>{const result=await this.run(()=>this.call("invitation"));if(result){this.el("invitation").hidden=false;this.el("invitation").value=result.invitation;this.el("invitation").select();}};
    this.el("add").onclick = () => this.control("playlist", {playlistId: Number(this.el("playlists").value), trackId: this.state?.attributes.cratebase_track_id});
  }
  step(){const v=Number(this.config.volume_step);return Number.isFinite(v)?Math.min(100,Math.max(1,v)):5;}
  set hass(hass) {
    this._hass = hass; if (!this.root) return;
    this.state = hass.states[this.config.entity]; const state=this.state; const a=state?.attributes || {};
    const online=state && !["unavailable","unknown"].includes(state.state);
    this.el("title").textContent=online ? a.media_title || "Noch kein Song" : "Cratebase nicht erreichbar";
    this.el("artist").textContent=a.media_artist || "";
    this.el("mode").textContent=a.cratebase_pending ? "Eigene Kopie / Tags werden übernommen …" : a.cratebase_shared ? "Shared Listening" : "Eigene Wiedergabe";
    this.el("toggle").textContent=state?.state === "playing" ? "⏸" : "▶";
    if(this.root.activeElement !== this.el("volume"))this.el("volume").value=(a.volume_level||0)*100;
    const duration=a.media_duration||0;this.el("seek").max=duration;
    if(this.root.activeElement !== this.el("seek"))this.el("seek").value=a.media_position||0;
    const clock=s=>Math.floor(s/60)+":"+String(Math.floor(s%60)).padStart(2,"0");
    this.el("position").textContent=clock(a.media_position||0)+" / "+clock(duration);
    for(const id of ["previous","toggle","next","volume","quieter","louder","seek","add"])this.el(id).disabled=!online;
    if(a.cratebase_volume_available===false)for(const id of ["volume","quieter","louder"])this.el(id).disabled=true;
    this.el("tags").hidden=this.el("taghelp").hidden=!this.config.show_tags;
    const tags=a.cratebase_tags||[];const signature=tags.map(t=>t.key+":"+t.label).join("|");
    if(signature!==this.tagSignature){this.tagSignature=signature;this.el("tags").replaceChildren(...tags.map(tag=>{
      const button=document.createElement("button");button.dataset.tag=tag.key;button.textContent=tag.label;
      button.onclick=()=>this.control("tag",{field:tag.key,trackId:this.state?.attributes.cratebase_track_id});return button;
    }));}
    for(const b of this.el("tags").children){const t=tags.find(v=>v.key===b.dataset.tag);b.className=t?.own?"own":t?.peer?"peer":"";b.disabled=!online||a.cratebase_track_id==null||a.cratebase_pending;b.setAttribute("aria-pressed",t?.own?"true":"false");}
  }
  async call(type, data={}) {return this._hass.callWS({type:"cratebase/"+type,entity_id:this.config.entity,...data});}
  async run(work){this.el("error").textContent="";try{return await work();}catch(e){this.el("error").textContent=e.message||String(e);return null;}}
  async control(action,values={}){await this.run(()=>this.call("control",{action,...values}));}
  async service(name,values={}){await this.run(()=>this._hass.callService("media_player",name,{entity_id:this.config.entity,...values}));}
  async catalog(){const data=await this.run(()=>this.call("catalog"));if(!data)return;this.el("playlists").replaceChildren(...data.playlists.map(p=>{const o=document.createElement("option");o.value=p.id;o.textContent=p.name;return o;}));}
  async browse(node, remember=true, search=undefined, append=false){
    const serial=++this.seq;const data=await this.run(()=>this.call("library",{...(node?{node}:{}),...(search!==undefined?{search}:{})}));if(!data||serial!==this.seq)return;
    if(remember && this.page && !append)this.history.push(this.node);
    if(!append){this.node=node;this.el("list").replaceChildren();this.el("list").scrollTop=0;}
    this.page=data;this.el("location").textContent=data.title+" · "+data.total+" Songs";
    for(const item of data.items){const b=document.createElement("button");b.className="item";const title=document.createElement("strong");title.textContent=(item.folder?"▸ ":"♫ ")+item.title;const sub=document.createElement("span");sub.textContent=item.subtitle;b.append(title,sub);b.onclick=()=>item.folder?this.browse(item.id):this.run(()=>this.call("play",{node:item.id}));this.el("list").append(b);}
    this.el("more").hidden=!data.next;this.el("back").disabled=this.history.length===0;
  }
  getCardSize(){return 5;}
  static getConfigElement(){return document.createElement("cratebase-card-editor");}
  static getStubConfig(hass){const entity=Object.keys(hass?.states||{}).find(id=>id.startsWith("media_player.")&&hass.states[id].attributes.cratebase_tags);return {entity:entity||"media_player.cratebase",volume_step:5,show_tags:true};}
}
customElements.define("cratebase-card",CratebaseCard);
window.customCards=window.customCards||[];window.customCards.push({type:"cratebase-card",name:"Cratebase",description:"Player, Tags und Musikbrowser"});

class CratebaseCardEditor extends HTMLElement {
  setConfig(config){this.config=config;this.render();}
  set hass(hass){this._hass=hass;this.render();}
  render(){
    if(!this.config||!this._hass)return;
    if(!this.form){this.form=document.createElement("ha-form");this.form.schema=[{name:"entity",required:true,selector:{entity:{domain:"media_player",integration:"cratebase"}}},{name:"volume_step",selector:{number:{min:1,max:100,mode:"box"}}},{name:"show_tags",selector:{boolean:{}}}];this.form.computeLabel=s=>({entity:"Cratebase-Player",volume_step:"Lautstärkeschritt in Prozentpunkten",show_tags:"Tags anzeigen"}[s.name]||s.name);this.form.addEventListener("value-changed",e=>this.dispatchEvent(new CustomEvent("config-changed",{detail:{config:{...this.config,...e.detail.value,type:"custom:cratebase-card"}},bubbles:true,composed:true})));this.append(this.form);}
    this.form.hass=this._hass;this.form.data={volume_step:5,show_tags:true,...this.config};
  }
}
customElements.define("cratebase-card-editor",CratebaseCardEditor);
