import asyncio,os,sqlite3,sys
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
from PIL import Image,ImageChops,ImageStat
with closing(sqlite3.connect(Path(os.environ['LOCALAPPDATA'])/'Cratebase/cratebase.db')) as db:token=db.execute("select json from workspace_state where key='visualizer-token-v1'").fetchone()[0]
url=f'http://127.0.0.1:5875/visualizer/{token}/?desktop=1'
async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader']);results={}
  for style in ['mesh','tunnel']:
   values=[]
   for strength in [0,.5,1]:
    page=await browser.new_page(viewport={'width':1280,'height':720});active=False
    async def state(route):
     response=await route.fetch()
     if not response.ok:return await route.fulfill(response=response)
     data=await response.json();data['playing']=True;data['options'].update(effect=style,palette='teal',mode='visualizer',motion=0,reaction=strength,static=False,brightness=.65,twitchChannel='');data['audio']={'bass':.006 if active else 0,'mid':.004 if active else 0,'high':.002 if active else 0,'level':.004 if active else 0,'spectrum':[0]*48};await route.fulfill(json=data)
    await page.route('**/state',state);await page.goto(url);await page.wait_for_function("()=>document.getElementById('startup-shield').hidden");await page.wait_for_timeout(500)
    before=f'artifacts/dec05-sensitivity-{style}-{strength}-before.png';after=f'artifacts/dec05-sensitivity-{style}-{strength}-after.png'
    await page.screenshot(path=before);active=True;await page.wait_for_timeout(900);await page.screenshot(path=after)
    a=Image.open(before).convert('RGB').crop((80,70,1200,540));b=Image.open(after).convert('RGB').crop((80,70,1200,540));delta=sum(ImageStat.Stat(ImageChops.difference(a,b)).mean)/3;values.append(round(delta,3));await page.unroute_all(behavior='ignoreErrors');await page.close()
   assert values[0]<.05,(style,'reaction zero still deforms',values)
   assert values[2]>1 and values[2]>values[1]*1.3,(style,'100% not significantly stronger for weak signals',values)
   results[style]=values
  await browser.close();print('PASS: At frozen time, 0% disables audio deformation and 100% is significantly more sensitive than 50% for low-level music.',results)
asyncio.run(main())
