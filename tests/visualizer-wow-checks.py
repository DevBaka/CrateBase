import asyncio,base64,os,sqlite3,sys
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
from PIL import Image
with closing(sqlite3.connect(Path(os.environ['LOCALAPPDATA'])/'Cratebase/cratebase.db')) as db:token=db.execute("select json from workspace_state where key='visualizer-token-v1'").fetchone()[0]
url=f'http://127.0.0.1:5875/visualizer/{token}/'
async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  page=await browser.new_page(viewport={'width':1920,'height':1080});errors=[];page.on('pageerror',lambda error:errors.append(str(error)))
  overrides={'mode':'wow','wowTheme':'frost','twitchChannel':'','wowHeaderHeight':.18,'minimap':{'x':.855,'y':.018,'width':.135,'height':.24},'showTitle':True,'showWave':True,'chatMask':True}
  async def state(route):
   response=await route.fetch()
   if not response.ok:return await route.fulfill(response=response)
   data=await response.json();data['options'].update(overrides);await route.fulfill(json=data)
  await page.route('**/state',state);await page.goto(url);await page.wait_for_function("()=>document.body.classList.contains('wow-frost')")
  assert not await page.locator('#wow-radio-label').is_visible(),'Example branding appeared by default'
  overrides.update(wowShowLabel=True,wowLabel='Mein Radio <img src=x>')
  await page.wait_for_function("()=>document.getElementById('wow-radio-label').textContent==='Mein Radio <img src=x>'")
  assert await page.locator('#wow-radio-label').is_visible()
  assert await page.locator('#wow-radio-label img').count()==0
  overrides.update(wowShowLabel=False,wowLabel='')
  await page.wait_for_function("()=>document.getElementById('wow-radio-label').hidden")
  for w,h in [(1920,1080),(1280,720),(2560,1440)]:
   await page.set_viewport_size({'width':w,'height':h});await page.wait_for_timeout(250)
   title=await page.locator('#now').bounding_box();wave=await page.locator('#wave').bounding_box();panel=await page.locator('#wow-top-panel').bounding_box()
   assert title['y']<h*.05 and wave['y']<h*.11,(title,wave)
   assert wave['width']>w*.79 and wave['x']+wave['width']<w*.855
   assert abs(panel['height']/h-.18)<.002
   assert 'gradient' in await page.locator('#wave').evaluate('(e)=>getComputedStyle(e).maskImage')
   assert await page.locator('#chat-mask').evaluate('(e)=>getComputedStyle(e).backgroundColor')=='rgb(2, 7, 13)'
  await page.set_viewport_size({'width':1920,'height':1080});await page.wait_for_timeout(300)
  await page.screenshot(path='artifacts/dec06-wow-overlay-alpha.png',omit_background=True)
  alpha=Image.open('artifacts/dec06-wow-overlay-alpha.png').convert('RGBA')
  assert alpha.getpixel((40,800))[3]==255,'Chat mask leaked background'
  assert alpha.getpixel((1000,1000))[3]<100,'Old bottom player obscures the game'
  source=Path(r'C:/Users/DJBaka/AppData/Local/Temp/codex-clipboard-2740e5b0-2d99-45c2-a4c6-e81d20448fed.png')
  if source.exists():
   data='data:image/png;base64,'+base64.b64encode(source.read_bytes()).decode()
   await page.evaluate('data=>{document.body.style.backgroundImage=`url("${data}")`;document.body.style.backgroundSize="100% 100%"}',data)
   await page.evaluate('''()=>{const chat=document.createElement('section');chat.id='twitch-chat';chat.dataset.channelLabel='❖ TWITCH · FROST RADIO';Object.assign(chat.style,{left:'1%',top:'65%',width:'25%',height:'34%'});for(const [name,text] of [['Nightfall','Entspannt questen und gute Musik.'],['Frostbyte','Der Bass passt zur Frostnova.'],['Moonwell','Classic vibes ❄']]){const row=document.createElement('div');row.className='twitch-message';const strong=document.createElement('strong');strong.textContent=name+': ';row.append(strong,document.createTextNode(text));chat.append(row);}document.body.append(chat);}''')
   await page.screenshot(path='artifacts/dec06-wow-frost-preview.png')
  assert await page.locator('#effect').evaluate('(e)=>e.getContext("webgl").getError()')==0
  overrides.update(wowHeaderHeight=.24);await page.wait_for_timeout(400);assert (await page.locator('#wow-top-panel').bounding_box())['height']>240
  overrides.update(mode='visualizer');await page.wait_for_function("()=>!document.body.classList.contains('wow-frost')");assert not await page.locator('#wow-frame').is_visible()
  fallback=await browser.new_page(viewport={'width':1280,'height':720});fallback.on('pageerror',lambda error:errors.append(str(error)))
  await fallback.add_init_script("const old=HTMLCanvasElement.prototype.getContext;HTMLCanvasElement.prototype.getContext=function(t,...a){return t==='webgl'?null:old.call(this,t,...a)}")
  overrides.update(mode='wow');await fallback.route('**/state',state);await fallback.goto(url);await fallback.wait_for_function("()=>document.body.classList.contains('wow-frost')")
  assert await fallback.locator('#effect').evaluate('(e)=>!!e.getContext("2d")')
  assert await fallback.locator('#chat-mask').evaluate('(e)=>getComputedStyle(e).backgroundColor')=='rgb(2, 7, 13)'
  await fallback.unroute_all(behavior='ignoreErrors');await fallback.close()
  assert not errors,errors
  await page.unroute_all(behavior='ignoreErrors');await browser.close()
  print('PASS: Frost title/waveform panel above the game, spans to minimap, soft waveform fade, scalable layout, fully opaque chat coverage, transparent lower game area, minimap/edge rendering, configurable panel height, mode switching and no WebGL/JavaScript errors')
asyncio.run(main())
