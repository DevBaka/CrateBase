import importlib.util
from contextlib import closing
import json
from pathlib import Path
import shutil
import sqlite3
import tempfile
import threading
import unittest
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

spec = importlib.util.spec_from_file_location('visualizer_preview', Path(__file__).resolve().parents[1] / 'scripts/visualizer_preview.py')
preview = importlib.util.module_from_spec(spec)
spec.loader.exec_module(preview)


class PreviewChecks(unittest.TestCase):
    def test_reload_and_read_only_capability(self):
        class Upstream(BaseHTTPRequestHandler):
            def log_message(self, *_): pass
            def do_GET(self):
                payload = b'{"title":"Test","options":{},"audio":{"bass":0.4}}'
                self.send_response(200)
                self.send_header('Content-Length', str(len(payload)))
                self.end_headers()
                self.wfile.write(payload)

        upstream = ThreadingHTTPServer(('127.0.0.1', 0), Upstream)
        threading.Thread(target=upstream.serve_forever, daemon=True).start()
        original_assets = preview.ASSETS
        server = None
        try:
            with tempfile.TemporaryDirectory() as folder:
                directory = Path(folder)
                preview.ASSETS = directory / 'assets'
                shutil.copytree(original_assets, preview.ASSETS)
                database = directory / 'test.db'
                token = 'A' * 64
                with closing(sqlite3.connect(database)) as db:
                    db.execute('CREATE TABLE workspace_state(key TEXT PRIMARY KEY,json TEXT)')
                    db.execute('INSERT INTO workspace_state VALUES(?,?)', ('visualizer-token-v1', token))
                    db.execute('INSERT INTO workspace_state VALUES(?,?)', ('mobile-server-v1', json.dumps({'Port': upstream.server_port, 'AccessKey': 'owner-never-used'})))
                    db.commit()
                server = preview.make_server(database, 0)
                threading.Thread(target=server.serve_forever, daemon=True).start()
                base = f'http://127.0.0.1:{server.server_port}/visualizer/{token}/'
                def get(endpoint):
                    return urllib.request.urlopen(base + endpoint).read()
                self.assertIn(b'chat-mask', get(''))
                self.assertEqual(json.loads(get('state'))['title'], 'Test')
                self.assertEqual(json.loads(get('state'))['options']['effect'], 'mesh')
                for method in ['GET','PUT']:
                    with self.assertRaises(urllib.error.HTTPError) as error:
                        urllib.request.urlopen(urllib.request.Request(base+'settings', data=b'{}' if method=='PUT' else None, method=method))
                    self.assertEqual(error.exception.code,403)
                    error.exception.close()
                secret=server.visualizer_control
                request=urllib.request.Request(base+'settings',data=b'{"mode":"wow","effect":"tunnel"}',method='PUT',headers={'Authorization':'Bearer '+secret,'Content-Type':'application/json'})
                with urllib.request.urlopen(request) as response: self.assertEqual(response.status,200)
                self.assertEqual(json.loads(get('state'))['options']['mode'],'wow')
                self.assertEqual(json.loads((directory/'visualizer-preview-options.json').read_text())['effect'],'tunnel')
                request=urllib.request.Request(base+'settings',data=b'{"twitchChannel":"example","showTwitchChat":true,"emoteWall":true,"sevenTv":true}',method='PUT',headers={'Authorization':'Bearer '+secret,'Content-Type':'application/json'})
                with urllib.request.urlopen(request) as response:self.assertEqual(response.status,200)
                self.assertEqual(json.loads(get('state'))['options']['twitchChannel'],'example')
                for bad in ['https://evil.example','bad\\r\\nPRIVMSG','a'*26]:
                    request=urllib.request.Request(base+'settings',data=json.dumps({'twitchChannel':bad}).encode(),method='PUT',headers={'Authorization':'Bearer '+secret})
                    with self.assertRaises(urllib.error.HTTPError) as error:urllib.request.urlopen(request)
                    self.assertEqual(error.exception.code,400)
                    error.exception.close()
                request=urllib.request.Request(base+'settings',data=b'{"accessKey":"forbidden"}',method='PUT',headers={'Authorization':'Bearer '+secret})
                with self.assertRaises(urllib.error.HTTPError) as error: urllib.request.urlopen(request)
                self.assertEqual(error.exception.code,400)
                error.exception.close()
                revision = get('assets-version')
                with (preview.ASSETS / 'visualizer.css').open('a') as css:
                    css.write('\n/* updated */')
                self.assertNotEqual(revision, get('assets-version'))
                self.assertIn(b'updated', get('visualizer.css'))
                for endpoint in ['control', '../../../api/playback', '../wrong/state']:
                    with self.assertRaises(urllib.error.HTTPError) as error:
                        get(endpoint)
                    self.assertEqual(error.exception.code, 404)
                    error.exception.close()
                with self.assertRaises(urllib.error.HTTPError) as error:
                    urllib.request.urlopen(urllib.request.Request(base + 'state', data=b'{}', method='POST'))
                self.assertEqual(error.exception.code, 405)
                error.exception.close()
                with closing(sqlite3.connect(database)) as db:
                    db.execute("UPDATE workspace_state SET json='' WHERE key='visualizer-token-v1'")
                    db.commit()
                with self.assertRaises(urllib.error.HTTPError) as error:
                    get('state')
                error.exception.close()
        finally:
            if server:
                server.shutdown()
                server.server_close()
            upstream.shutdown()
            upstream.server_close()
            preview.ASSETS = original_assets


if __name__ == '__main__':
    unittest.main()
