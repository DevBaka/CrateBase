import asyncio,base64,json,os,sqlite3,sys
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
directory=Path(os.environ['LOCALAPPDATA'])/'Cratebase'
with closing(sqlite3.connect(directory/'cratebase.db')) as db:token=db.execute("select json from workspace_state where key='visualizer-token-v1'").fetchone()[0]
key=(directory/'visualizer-preview-control.key').read_text().strip()
base=f'http://127.0.0.1:5875/visualizer/{token}/'
png=base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6VnQAAAAASUVORK5CYII=')

async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  page=await browser.new_page(viewport={'width':1280,'height':720});errors=[];page.on('pageerror',lambda error:errors.append(str(error)))
  await page.add_init_script('''window.sent=[];window.chatSockets=[];window.WebSocket=class{static OPEN=1;constructor(){this.readyState=1;window.chatSockets.push(this);setTimeout(()=>this.onopen?.(),10)}send(line){window.sent.push(line);if(line.startsWith('JOIN '))setTimeout(()=>this.onmessage?.({data:'@room-id=123 :tmi.twitch.tv ROOMSTATE '+line.slice(5)+'\\r\\n'}),30)}close(){this.readyState=3;this.onclose?.()}};window.chatLine=line=>window.chatSockets.at(-1).onmessage({data:line+'\\r\\n'});''')
  overrides={'twitchChannel':'','showTwitchChat':True,'emoteWall':False,'mode':'wow','animateEmotes':True,'static':False,'reducedMotion':False,'bttv':True,'ffz':True,'sevenTv':True}
  revoked=False
  async def state(route):
   if revoked:return await route.fulfill(status=404,body='')
   response=await route.fetch()
   if not response.ok:return await route.fulfill(response=response)
   data=await response.json();data['options'].update(overrides);await route.fulfill(json=data)
  async def settings(route):overrides.update(route.request.post_data_json);await route.fulfill(json={})
  async def provider(route):
   url=route.request.url
   if 'betterttv' in url:data=[{'code':'Party','id':'bttv1'}] if 'global' in url else {'channelEmotes':[],'sharedEmotes':[{'code':'ChannelParty','id':'bttv2'}]}
   elif 'frankerfacez' in url:data={'sets':{'one':{'emoticons':[{'name':'FFZDance','urls':{'2':'https://cdn.frankerfacez.com/emote/1/2'}}]}}}
   else:
    emotes={'emotes':[{'name':'SevenParty','flags':0,'data':{'host':{'url':'//cdn.7tv.app/emote/seven1','files':[{'name':'3x.webp','static_name':'3x_static.webp','format':'WEBP'}]}}},{'name':'Shade','flags':1,'data':{'host':{'url':'//cdn.7tv.app/emote/shade','files':[{'name':'3x.webp','static_name':'3x_static.webp','format':'WEBP'}]}}}]}
    data={'emote_set_id':'set123'} if '/users/' in url else emotes
   await route.fulfill(json=data,headers={'Access-Control-Allow-Origin':'*'})
  await page.route('**/state',state);await page.route('**/settings',settings)
  for pattern in ['https://api.betterttv.net/**','https://api.frankerfacez.com/**','https://7tv.io/**']:await page.route(pattern,provider)
  for host in ['static-cdn.jtvnw.net','cdn.betterttv.net','cdn.frankerfacez.com','cdn.7tv.app']:await page.route('https://'+host+'/**',lambda route:route.fulfill(body=png,content_type='image/png'))
  await page.goto(base+'?desktop=1#settings='+key);await page.wait_for_selector('#visual-settings-toggle')
  if not await page.locator('#visual-settings').is_visible():await page.locator('#visual-settings-toggle').click()
  await page.get_by_label('Twitch-Kanal',exact=True).fill('https://twitch.tv/Example');await page.get_by_label('Twitch-Kanal',exact=True).press('Enter')
  await page.wait_for_function("()=>document.getElementById('twitch-chat')?.dataset.connection==='connected'&&+document.getElementById('twitch-chat').dataset.emotes>=5")
  await page.get_by_label('Emote-Wall aktivieren',exact=True).check();await page.get_by_role('button',name='Schließen',exact=True).click()
  line='@display-name=Test;user-id=42;id=first;emotes=25:2-6 :test!u@host PRIVMSG #example :😀 Kappa Party FFZDance SevenParty Shade <img src=x onerror=alert(1)>'
  await page.evaluate('(line)=>window.chatLine(line)',line)
  await page.wait_for_selector('.twitch-message img');await page.wait_for_selector('.wall-emote')
  assert await page.locator('.twitch-message img').count()==5
  assert await page.locator('.emote-stack img[src*="shade"]').count()==1
  assert '<img src=x' in await page.locator('.twitch-message').inner_text()
  assert not await page.locator('.twitch-message img[src="x"]').count()
  assert await page.locator('#chat-mask').evaluate('(e)=>getComputedStyle(e).backgroundColor') in ('rgb(0, 0, 0)','rgb(2, 7, 13)')
  await page.locator('#visual-settings-toggle').click();await page.get_by_label('Animierte Emotes',exact=True).uncheck();await page.wait_for_timeout(300)
  assert await page.locator('.twitch-message img[src*="/static/"]').count()>=2
  assert await page.locator('.twitch-message img[src*="_static.webp"]').count()==2
  await page.get_by_label('Wall-Bereich',exact=True).select_option('screen');await page.wait_for_timeout(300)
  bounds=await page.locator('#emote-wall').bounding_box();assert bounds['width']==1280 and bounds['height']==720
  await page.evaluate("()=>window.chatLine('@target-msg-id=first :tmi.twitch.tv CLEARMSG #example :message')")
  assert await page.locator('.twitch-message').count()==0
  await page.evaluate("()=>window.chatLine('PING :tmi.twitch.tv')")
  sent=await page.evaluate('window.sent');assert any(line.startswith('PONG') for line in sent);assert not any(line.startswith('PRIVMSG') for line in sent)
  revoked=True
  await page.wait_for_function("()=>document.getElementById('twitch-chat').hidden&&window.chatSockets.every(s=>s.readyState===3)")
  assert await page.locator('#chat-mask').is_visible()
  assert not errors,errors
  await page.unroute_all(behavior='ignoreErrors');await browser.close()
  print('PASS: Channel-only setup, anonymous read-only connection, native/BTTV/FFZ/7TV emotes, 7TV split-set lookup, zero-width layers, emote wall, static variants, full-scene wall, escaped text, moderation deletion, PING and no outgoing chat messages')

asyncio.run(main())
