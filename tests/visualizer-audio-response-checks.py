"""Freeze animation time so only audio changes can deform the picture."""
import asyncio,os,sqlite3,sys
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
from PIL import Image,ImageChops,ImageStat
with closing(sqlite3.connect(Path(os.environ['LOCALAPPDATA'])/'Cratebase/cratebase.db')) as db:
 token=db.execute("SELECT json FROM workspace_state WHERE key='visualizer-token-v1'").fetchone()[0]
url=f'http://127.0.0.1:5875/visualizer/{token}/?desktop=1'

def difference(a,b):
 return sum(ImageStat.Stat(ImageChops.difference(Image.open(a).convert('RGB').crop((80,70,1200,540)),Image.open(b).convert('RGB').crop((80,70,1200,540)))).mean)/3

async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  results=[]
  for fallback,style in [(False,'mesh'),(False,'tunnel'),(True,'mesh'),(True,'tunnel')]:
   page=await browser.new_page(viewport={'width':1280,'height':720});errors=[];page.on('pageerror',lambda error:errors.append(str(error)))
   if fallback: await page.add_init_script("const old=HTMLCanvasElement.prototype.getContext;HTMLCanvasElement.prototype.getContext=function(t,...a){return t==='webgl'?null:old.call(this,t,...a)}")
   signal={'bass':0,'mid':0,'high':0,'level':0,'spectrum':[0]*48}
   async def state(route):
    response=await route.fetch()
    if not response.ok:return await route.fulfill(response=response)
    data=await response.json();data['playing']=True;data['options'].update(effect=style,mode='visualizer',motion=0,reaction=.65,static=False,brightness=.65,showTitle=True,showWave=True);data['audio']=dict(signal);await route.fulfill(json=data)
   await page.route('**/state',state);await page.goto(url);await page.wait_for_function("()=>document.getElementById('startup-shield').hidden")
   for element in ['#now','#wave']:
    bounds=await page.locator(element).bounding_box();assert bounds['x']<30 and bounds['width']>1220,(element,bounds)
   for band in ['bass','mid','high']:
    for key in ['bass','mid','high','level']:signal[key]=0
    await page.wait_for_timeout(1600)
    before=f'artifacts/dec05-audio-{style}-{fallback}-{band}-silent.png';after=f'artifacts/dec05-audio-{style}-{fallback}-{band}-active.png'
    await page.screenshot(path=before);signal[band]=.23 if band!='high' else .08;signal['level']=.08
    await page.wait_for_timeout(1100);await page.screenshot(path=after)
    delta=difference(before,after);assert delta>1,(style,fallback,band,'no independent audio response',delta);results.append((style,fallback,band,round(delta,2)))
   assert not errors,errors
   if not fallback: assert await page.locator('#effect').evaluate('(e)=>e.getContext("webgl").getError()')==0
   await page.unroute_all(behavior='ignoreErrors');await page.close()
  await browser.close()
  print('PASS: At frozen animation time, bass, mids and treble independently deform WebGL and Canvas geometry; title and waveform span 96% width.',results)

asyncio.run(main())
