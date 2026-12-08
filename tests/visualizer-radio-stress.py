import asyncio,sys,time
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
log=Path('artifacts/dec05-visual-stress-radio.log')
async def main():
 for _ in range(100):
  text=log.read_text(encoding='utf-8-sig') if log.exists() else ''
  if 'VISUAL_URL=' in text:break
  await asyncio.sleep(.1)
 url=text.split('VISUAL_URL=')[-1].splitlines()[0].strip();titles=set();energy=[];errors=[]
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  page=await browser.new_page(viewport={'width':1920,'height':1080})
  page.on('pageerror',lambda error:errors.append(str(error)))
  async def observe(response):
   if response.url.endswith('/state') and response.status==200:
    try:
     data=await response.json();titles.add(data.get('title'));energy.append(data.get('audio',{}).get('level',0))
    except:pass
  page.on('response',observe)
  await page.goto(url+'?desktop=1');started=time.monotonic()
  while time.monotonic()-started<240:
   await asyncio.sleep(2)
   text=log.read_text(encoding='utf-8-sig')
   if 'PASS: Decoded audio has no 10-ms silent window' in text:break
   if 'Unhandled exception' in text:raise RuntimeError(text[-1000:])
  assert not errors,errors
  assert len([t for t in titles if t])>=2,titles
  assert max(energy or [0])>0,'Radio visualizer never received actual PCM features'
  assert await page.locator('#chat-mask').is_visible()
  await page.screenshot(path='artifacts/dec05-visualizer-radio-stress.png')
  await browser.close()
 print('PASS: 1080p WebGL visualizer remained active across radio handoffs; received live PCM levels and multiple current titles without JavaScript errors')
asyncio.run(main())
