import {keyImage} from './key-image.mjs';
export class Controller {
  constructor(send, rpc) { this.send = send; this.rpc = rpc; this.actions = new Map(); this.snapshot = null; this.queue = Promise.resolve(); this.polling = false; }
  render(entry) {
    const {context, action, settings = {}} = entry; const kind = action.split('.').at(-1); const state = this.snapshot;
    const tag=kind === 'tag' ? state?.tags?.find(t=>t.key === (settings.field || 'club')) : null;
    const index=kind === 'tag' ? tag?.own ? 1 : tag?.peer ? 2 : 0 : kind === 'toggle' && state?.playing ? 1 : 0;
    const image=keyImage(kind,settings,state);
    const next = JSON.stringify([image, index]); if (entry.drawn === next) return; entry.drawn = next;
    // Text is part of the high-resolution image. Clear the old native title
    // so saved bottom alignment cannot collide with the new typography.
    this.send({event:'setTitle',context,payload:{title:'',target:0}});
    if (kind === 'tag' || kind === 'toggle') this.send({event:'setState',context,payload:{state:index}});
    this.send({event:'setImage',context,payload:{image,target:0}});
  }
  redraw() { for (const entry of this.actions.values()) this.render(entry); }
  async poll() { if (this.polling || !this.actions.size) return; this.polling = true; try { this.snapshot = await this.rpc({action:'state'}); } catch { this.snapshot = null; } finally { this.polling = false; this.redraw(); } }
  async receive(event) {
    const {context, action, payload = {}} = event;
    if (event.event === 'willAppear' || event.event === 'didReceiveSettings') {
      const existing = this.actions.get(context); this.actions.set(context,{...existing,context,action:action || existing?.action,settings:payload.settings || {},drawn:null}); this.redraw(); await this.poll();
    } else if (event.event === 'willDisappear') this.actions.delete(context);
    else if (event.event === 'keyDown') {
      const entry = this.actions.get(context); if (!entry) return;
      // Capture what was displayed at physical key-down, never a later queued song.
      const trackId = this.snapshot?.trackId; const settings = {...entry.settings}; const kind = entry.action.split('.').at(-1);
      const execute = async () => {
        try {
          let command;
          if (kind === 'tag' || kind === 'playlist') {
            if (!trackId) throw new Error('Kein aktueller Song.');
            if (kind === 'tag') command = {action:'tag',field:settings.field || 'club',trackId};
            else { const playlistId = Number(settings.playlistId); if (!Number.isSafeInteger(playlistId) || playlistId <= 0) throw new Error('Playlist auswählen.'); command = {action:'playlist',playlistId,trackId}; }
          } else if (kind === 'volume') command = {action:'volume',delta:validStep(settings.step) * (settings.direction === 'down' ? -1 : 1)};
          else if (['next','previous','toggle'].includes(kind)) command = {action:kind};
          else throw new Error('Unbekannte Aktion.');
          this.snapshot = await this.rpc(command); this.redraw();
          if (kind === 'playlist') this.send({event:'showOk',context});
        } catch (error) {
          this.send({event:'showAlert',context}); this.send({event:'sendToPropertyInspector',context,action:entry.action,payload:{error:error.message}});
        }
      };
      this.queue = this.queue.then(execute,execute); await this.queue;
    } else if (event.event === 'sendToPlugin' && payload.request === 'catalog') {
      try { const catalog = await this.rpc({action:'catalog'}); this.send({event:'sendToPropertyInspector',context,action,payload:{catalog}}); }
      catch (error) { this.send({event:'sendToPropertyInspector',context,action,payload:{error:error.message}}); }
    }
  }
}
export function validStep(value) { const number = Number(value); return Number.isFinite(number) && number >= .1 && number <= 100 ? number : 5; }

