"""Reloadable local renderer, using only the running app's read-only visualizer capability."""
import argparse
from contextlib import closing
import hashlib
import hmac
import json
import os
import math
import secrets
import threading
import re
from pathlib import Path
import sqlite3
import subprocess
import urllib.error
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ASSETS = Path(__file__).resolve().parents[1] / 'src/Cratebase.Server/Web'
FILES = {'': ('visualizer.html', 'text/html; charset=utf-8'),
         'visualizer.js': ('visualizer.js', 'text/javascript'),
         'visualizer-mesh.js': ('visualizer-mesh.js', 'text/javascript'),
         'visualizer-controls.js': ('visualizer-controls.js', 'text/javascript'),
         'visualizer-chat.js': ('visualizer-chat.js', 'text/javascript'),
         'visualizer-wow.js': ('visualizer-wow.js', 'text/javascript'),
         'visualizer.css': ('visualizer.css', 'text/css')}


def validate_options(data):
    enums = {'effect': ['blackhole', 'nebula', 'spectrum', 'mesh', 'tunnel'], 'mode': ['visualizer', 'wow', 'overlay'], 'palette': ['teal', 'violet', 'amber', 'forest'], 'wallArea': ['mask','screen'], 'wowTheme':['frost','plain']}
    numbers = ['motion', 'brightness', 'reaction', 'wallDensity', 'wallSize', 'wowDim', 'wowEdge', 'wowBandY', 'wowHeaderHeight', 'wowChatFx']
    booleans = ['reducedMotion', 'static', 'transparent', 'showTitle', 'showWave', 'chatMask', 'showTwitchChat', 'emoteWall', 'animateEmotes', 'bttv', 'ffz', 'sevenTv', 'minimapVisualizer', 'minimapFragments', 'chatEdge', 'wowBand', 'wowVortex', 'wowShowLabel']
    rects = ['title', 'wave', 'mask', 'minimap']
    if not isinstance(data, dict) or set(data) - set(enums) - set(numbers + booleans + rects + ['fps','twitchChannel','wowChatFont','wowLabel']):
        raise ValueError('Unknown setting')
    for key, value in data.items():
        if key in enums and value not in enums[key]: raise ValueError(key)
        if key in numbers and (type(value) not in (int,float) or not math.isfinite(value) or not 0 <= value <= 1): raise ValueError(key)
        if key in booleans and type(value) is not bool: raise ValueError(key)
        if key == 'fps' and (type(value) is not int or value not in [30,60]): raise ValueError(key)
        if key == 'wowChatFont' and (type(value) not in (int,float) or not math.isfinite(value) or not 11 <= value <= 30): raise ValueError(key)
        if key == 'wowLabel' and (not isinstance(value,str) or len(value)>100): raise ValueError(key)
        if key == 'twitchChannel' and (not isinstance(value,str) or not re.fullmatch(r'[a-z0-9_]{0,25}',value)): raise ValueError(key)
        if key in rects:
            if not isinstance(value,dict) or set(value) != {'x','y','width','height'}: raise ValueError(key)
            if any(type(v) not in (int,float) or not math.isfinite(v) for v in value.values()): raise ValueError(key)
            if value['x'] < 0 or value['y'] < 0 or value['width'] <= 0 or value['height'] <= 0 or value['x']+value['width'] > 1 or value['y']+value['height'] > 1: raise ValueError(key)
    return data


def read_connection(database):
    with closing(sqlite3.connect(database.resolve().as_uri() + '?mode=ro', uri=True)) as db:
        token = db.execute("SELECT json FROM workspace_state WHERE key='visualizer-token-v1'").fetchone()
        settings = db.execute("SELECT json FROM workspace_state WHERE key='mobile-server-v1'").fetchone()
    config = {k.lower(): v for k, v in json.loads(settings[0] if settings else '{}').items()}
    if not token or len(token[0]) != 64:
        raise RuntimeError('In Cratebase zuerst „Visualizer & Stream“ öffnen, um einen Visualizer-Link anzulegen.')
    scheme = 'https' if config.get('certificatepath') else 'http'
    return token[0], f"{scheme}://127.0.0.1:{config.get('port', 5874)}"


def make_server(database, port):
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    options_path = database.parent / 'visualizer-preview-options.json'
    control_path = database.parent / 'visualizer-preview-control.key'
    if not control_path.exists(): control_path.write_text(secrets.token_hex(32))
    control = control_path.read_text().strip()
    gate = threading.Lock()
    if not options_path.exists(): options_path.write_text(json.dumps({'effect':'mesh','mode':'visualizer','motion':.45,'brightness':.65,'reaction':.65}))

    def options():
        with gate:
            return validate_options(json.loads(options_path.read_text()))

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass  # Capability URLs must not enter access logs.

        def reply(self, status, data=b'', kind='text/plain'):
            try:
                self.send_response(status)
                self.send_header('Content-Type', kind)
                self.send_header('Content-Length', str(len(data)))
                self.send_header('Cache-Control', 'no-store')
                self.send_header('Referrer-Policy', 'no-referrer')
                self.send_header('X-Content-Type-Options', 'nosniff')
                self.send_header('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'self' wss://irc-ws.chat.twitch.tv https://api.betterttv.net https://api.frankerfacez.com https://7tv.io; img-src 'self' data: https://static-cdn.jtvnw.net https://cdn.betterttv.net https://cdn.frankerfacez.com https://cdn.7tv.app; frame-ancestors 'self'")
                self.end_headers()
                self.wfile.write(data)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

        def do_GET(self):
            parsed = urllib.parse.urlsplit(self.path)
            parts = parsed.path.split('/')
            try:
                token, origin = read_connection(database)
                if len(parts) != 4 or parts[1] != 'visualizer' or not hmac.compare_digest(parts[2], token):
                    return self.reply(404)
                endpoint = parts[3]
                if endpoint == 'settings':
                    if not hmac.compare_digest(self.headers.get('Authorization',''), 'Bearer '+control): return self.reply(403)
                    return self.reply(200,json.dumps(options()).encode(),'application/json')
                if endpoint in FILES:
                    name, kind = FILES[endpoint]
                    return self.reply(200, (ASSETS / name).read_bytes(), kind)
                if endpoint == 'assets-version':
                    digest = hashlib.sha256(b''.join((ASSETS / name).read_bytes() for name, _ in FILES.values())).hexdigest()
                    return self.reply(200, digest.encode())
                if endpoint not in ('state', 'wave'):
                    return self.reply(404)
                query = ('?' + parsed.query) if endpoint == 'wave' and parsed.query else ''
                with opener.open(f'{origin}/visualizer/{token}/{endpoint}{query}', timeout=5) as response:
                    data = response.read(2_000_001)
                    if len(data) > 2_000_000:
                        return self.reply(502)
                    if endpoint == 'state':
                        state = json.loads(data)
                        state['options'].update(options())
                        data = json.dumps(state).encode()
                    return self.reply(response.status, data, 'application/json')
            except urllib.error.HTTPError as error:
                status = error.code
                error.close()
                return self.reply(status)
            except Exception:
                return self.reply(503)  # No paths, settings, owner keys or tracebacks.

        def do_POST(self):
            self.reply(405)

        def do_PUT(self):
            try:
                token, _ = read_connection(database)
                if self.path != f'/visualizer/{token}/settings': return self.reply(404)
                if not hmac.compare_digest(self.headers.get('Authorization',''),'Bearer '+control): return self.reply(403)
                length = int(self.headers.get('Content-Length','0'))
                if length <= 0 or length > 16384: return self.reply(413)
                data = validate_options(json.loads(self.rfile.read(length)))
                with gate:
                    saved = validate_options(json.loads(options_path.read_text()))
                    saved.update(data)
                    temporary = options_path.with_suffix('.tmp')
                    temporary.write_text(json.dumps(saved))
                    temporary.replace(options_path)
                return self.reply(200,b'{}','application/json')
            except (ValueError,TypeError): return self.reply(400)
            except Exception: return self.reply(503)

        do_DELETE = do_PATCH = do_POST

    server = ThreadingHTTPServer(('127.0.0.1', port), Handler)
    server.visualizer_control = control
    return server


def open_view(url):
    edge = next((Path(os.environ.get(key, '')) / 'Microsoft/Edge/Application/msedge.exe' for key in ('ProgramFiles(x86)', 'ProgramFiles') if (Path(os.environ.get(key, '')) / 'Microsoft/Edge/Application/msedge.exe').is_file()), None)
    if edge:
        subprocess.Popen([str(edge), '--app=' + url])
    else:
        import webbrowser
        webbrowser.open(url)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', type=int, default=5875)
    parser.add_argument('--database', type=Path, default=Path(os.environ['LOCALAPPDATA']) / 'Cratebase/cratebase.db')
    parser.add_argument('--no-open', action='store_true')
    args = parser.parse_args()
    token, _ = read_connection(args.database)
    try:
        server = make_server(args.database, args.port)
    except OSError:
        # Reopening the launcher reuses our existing preview, never the main app.
        url = f'http://127.0.0.1:{args.port}/visualizer/{token}/'
        with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(url + 'assets-version', timeout=2) as response:
            if len(response.read()) != 64:
                raise RuntimeError('Der Vorschau-Port ist von einem anderen Dienst belegt.')
        if not args.no_open:
            control = (args.database.parent / 'visualizer-preview-control.key').read_text().strip()
            open_view(url + '?desktop=1#settings='+control)
        return
    url = f'http://127.0.0.1:{server.server_port}/visualizer/{token}/?desktop=1#settings={server.visualizer_control}'
    if not args.no_open:
        open_view(url)
    print(f'Visualizer-Vorschau aktiv auf 127.0.0.1:{server.server_port}; Cratebase läuft unverändert weiter.', flush=True)
    try:
        server.serve_forever()
    finally:
        server.server_close()


if __name__ == '__main__':
    main()
