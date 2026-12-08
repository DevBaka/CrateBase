import asyncio,json,os,sqlite3,sys
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
from PIL import Image,ImageChops,ImageStat
directory=Path(os.environ['LOCALAPPDATA'])/'Cratebase'
with closing(sqlite3.connect(directory/'cratebase.db')) as db:
 token=db.execute("SELECT json FROM workspace_state WHERE key='visualizer-token-v1'").fetchone()[0]
key=(directory/'visualizer-preview-control.key').read_text().strip()
base=f'http://127.0.0.1:5875/visualizer/{token}/'

async def motion(page,name):
 await page.wait_for_timeout(800)
 a=Path(f'artifacts/dec05-{name}-before.png');b=Path(f'artifacts/dec05-{name}-after.png')
 await page.screenshot(path=str(a));await page.wait_for_timeout(2600);await page.screenshot(path=str(b))
 first=Image.open(a).convert('RGB').crop((80,80,900,520));second=Image.open(b).convert('RGB').crop((80,80,900,520))
 mean=sum(ImageStat.Stat(ImageChops.difference(first,second)).mean)/3
 assert mean>.5,(name,'motion not clearly visible',mean)
 assert sum(1 for pixel in second.get_flattened_data() if max(pixel)>45)>3000,(name,'mesh too dark')
 return mean

async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  page=await browser.new_page(viewport={'width':1280,'height':720});errors=[];page.on('pageerror',lambda error:errors.append(str(error)))
  overrides={'effect':'mesh','mode':'visualizer','motion':.45,'reaction':.65,'brightness':.65,'static':False,'reducedMotion':False,'showTitle':True,'showWave':True};saved=[]
  async def state(route):
   response=await route.fetch()
   if not response.ok: return await route.fulfill(response=response)
   data=await response.json();data['options'].update(overrides);await route.fulfill(json=data)
  async def settings(route):
   data=route.request.post_data_json;overrides.update(data);saved.append(data);await route.fulfill(json={})
  await page.route('**/state',state);await page.route('**/settings',settings)
  await page.goto(base+'?desktop=1#settings='+key)
  await page.wait_for_selector('#visual-settings')
  assert await page.get_by_label('Style',exact=True).input_value()=='mesh'
  await page.get_by_role('button',name='Schließen',exact=True).click()
  wave_delta=await motion(page,'mesh-wave')
  assert await page.locator('#effect').evaluate('(e)=>e.getContext("webgl").getError()')==0
  await page.locator('#visual-settings-toggle').click();await page.get_by_label('Style',exact=True).select_option('tunnel')
  await page.wait_for_timeout(8500);await page.get_by_role('button',name='Schließen',exact=True).click()
  tunnel_delta=await motion(page,'mesh-tunnel')
  assert await page.locator('#effect').evaluate('(e)=>e.getContext("webgl").getError()')==0
  await page.locator('#visual-settings-toggle').click();await page.get_by_label('Modus',exact=True).select_option('wow');await page.wait_for_function("()=>document.body.classList.contains('wow-preview')")
  await page.wait_for_timeout(500)
  assert await page.locator('#chat-mask').is_visible()
  assert await page.locator('#chat-mask').evaluate('(e)=>getComputedStyle(e).backgroundColor') in ('rgb(0, 0, 0)','rgb(2, 7, 13)')
  assert await page.locator('body').evaluate('(e)=>e.classList.contains("wow-preview")')
  assert any(data.get('mode')=='wow' for data in saved)
  await page.reload();await page.wait_for_selector('#visual-settings-toggle');await page.locator('#visual-settings-toggle').click()
  assert await page.get_by_label('Modus',exact=True).input_value()=='wow'
  public=await browser.new_page(viewport={'width':1280,'height':720});await public.route('**/state',state);await public.goto(base);await public.wait_for_timeout(800)
  assert await public.locator('#visual-settings-toggle').count()==0
  assert await public.locator('#chat-mask').is_visible()
  await public.unroute_all(behavior='ignoreErrors');await public.close()
  fallback=await browser.new_page(viewport={'width':1280,'height':720});fallback.on('pageerror',lambda error:errors.append(str(error)))
  await fallback.add_init_script("const old=HTMLCanvasElement.prototype.getContext;HTMLCanvasElement.prototype.getContext=function(t,...a){return t==='webgl'?null:old.call(this,t,...a)}")
  await fallback.goto(base+'?desktop=1');await fallback.wait_for_function("()=>document.getElementById('startup-shield').hidden")
  canvas_delta=await motion(fallback,'mesh-canvas')
  assert not errors,errors
  await page.unroute_all(behavior='ignoreErrors');await browser.close()
  print(f'PASS: Bright, visibly moving 3D mesh waves ({wave_delta:.2f}), tunnel ({tunnel_delta:.2f}), Canvas fallback ({canvas_delta:.2f}); style controls, saved mode, opaque WoW mask, no public controls, no WebGL/JavaScript errors')

asyncio.run(main())
