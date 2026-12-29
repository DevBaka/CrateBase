import net from 'node:net';
import os from 'node:os';

export const defaultPipe = `\\\\.\\pipe\\Cratebase.StreamDeck.${os.userInfo().username.replace(/[^a-zA-Z0-9._-]/g, '_')}`;
export function request(message, pipe = defaultPipe, timeout = 2500) {
  return new Promise((resolve, reject) => {
    const socket = net.createConnection(pipe); let response = ''; let done = false;
    socket.setEncoding('utf8');
    const finish = (error, value) => { if (done) return; done = true; socket.destroy(); error ? reject(error) : resolve(value); };
    socket.setTimeout(timeout, () => finish(new Error('Cratebase antwortet nicht.')));
    socket.on('connect', () => socket.write(`${JSON.stringify(message)}\n`));
    socket.on('error', () => finish(new Error('Cratebase Desktop auf diesem PC starten.')));
    socket.on('close', () => { if (!done) finish(new Error('Verbindung zu Cratebase unterbrochen.')); });
    socket.on('data', data => {
      response += data.toString('utf8');
      if (response.length > 2_000_000) return finish(new Error('Antwort zu groß.'));
      const end = response.indexOf('\n'); if (end < 0) return;
      try { const result = JSON.parse(response.slice(0, end)); if (!result.ok) throw new Error(result.error || 'Aktion fehlgeschlagen.'); finish(null, result.data); }
      catch (error) { finish(error); }
    });
  });
}
