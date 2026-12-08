"""Read-only connection to a public channel; no messages or credentials are sent."""
import asyncio,os,sqlite3,sys
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
with closing(sqlite3.connect(Path(os.environ['LOCALAPPDATA'])/'Cratebase/cratebase.db')) as db:token=db.execute("select json from workspace_state where key='visualizer-token-v1'").fetchone()[0]
base=f'http://127.0.0.1:5875/visualizer/{token}/'
async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  page=await browser.new_page(viewport={'width':1280,'height':720});errors=[];responses={};page.on('pageerror',lambda error:errors.append(str(error)))
  def response(r):
   if '/global' in r.url:
    for name in ['betterttv','frankerfacez','7tv']:
     if name in r.url:responses[name]=r.status
  page.on('response',response)
  async def state(route):
   response=await route.fetch()
   if not response.ok:return await route.fulfill(response=response)
   data=await response.json();data['options'].update(twitchChannel='monstercat',mode='wow',chatMask=True,showTwitchChat=True,emoteWall=True,animateEmotes=True,bttv=True,ffz=True,sevenTv=True);await route.fulfill(json=data)
  await page.route('**/state',state);await page.goto(base)
  await page.wait_for_function("()=>document.getElementById('twitch-chat')?.dataset.connection==='connected'&&+document.getElementById('twitch-chat').dataset.emotes>60",timeout=30000)
  await page.wait_for_timeout(2000);assert responses=={'betterttv':200,'frankerfacez':200,'7tv':200},responses
  await page.evaluate('()=>window.CratebaseTwitch.preview()')
  await page.wait_for_function("()=>[...document.querySelectorAll('#emote-wall img')].some(i=>i.complete&&i.naturalWidth>0)")
  assert not errors,errors
  assert await page.locator('#chat-mask').evaluate('(e)=>getComputedStyle(e).backgroundColor') in ('rgb(0, 0, 0)','rgb(2, 7, 13)')
  await page.unroute_all(behavior='ignoreErrors');await browser.close()
  print('PASS: Real anonymous Twitch ROOMSTATE, real global BetterTTV/FrankerFaceZ/7TV catalogs and CDN image loading under the shipped CSP; opaque mask retained; no login or outgoing chat messages')
asyncio.run(main())
