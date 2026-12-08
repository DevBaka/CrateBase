import asyncio,json,os,sys
from pathlib import Path
sys.path.insert(0,str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
from PIL import Image
url=Path('artifacts/dec05-visual-browser-fixture.log').read_text(encoding='utf-8-sig').split('VISUAL_URL=')[-1].strip().splitlines()[0]
async def main():
 async with async_playwright() as p:
  browser=await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
  page=await browser.new_page(viewport={'width':1920,'height':1080},device_scale_factor=1)
  errors=[];page.on('pageerror',lambda e: errors.append(str(e)))
  await page.goto(url);await page.wait_for_function("document.getElementById('title').textContent==='Night Drive'")
  await page.wait_for_timeout(1200)
  assert not errors,errors
  assert await page.locator('#startup-shield').evaluate('(e)=>e.hidden')
  assert await page.locator('#effect').evaluate('(e)=>!!e.getContext("webgl")'), 'WebGL unavailable'
  assert await page.locator('#chat-mask').evaluate('(e)=>getComputedStyle(e).backgroundColor')=='rgb(0, 0, 0)'
  await page.screenshot(path='artifacts/dec05-visualizer-1080.png',omit_background=True)
  for w,h in [(1280,720),(2560,1440)]:
   await page.set_viewport_size({'width':w,'height':h});await page.wait_for_timeout(100)
   bounds=await page.locator('#chat-mask').bounding_box();assert abs(bounds['x']/w-.01)<.002 and abs(bounds['height']/h-.34)<.002
  await page.route('**/state',lambda route:route.abort());await page.wait_for_timeout(500)
  assert await page.locator('#title').inner_text()==''
  assert await page.locator('#chat-mask').is_visible()
  await page.close()
  desktop=await browser.new_page(viewport={'width':1920,'height':1080})
  await desktop.goto(url+'?desktop=1');await desktop.wait_for_function("document.getElementById('title').textContent==='Night Drive'")
  assert not await desktop.locator('#chat-mask').is_visible(), 'Stream mask appeared in desktop view'
  await desktop.wait_for_timeout(500)
  await desktop.screenshot(path='artifacts/dec05-visualizer-desktop.png')
  assert max(Image.open('artifacts/dec05-visualizer-desktop.png').convert('RGB').getpixel((960,100)))<20, 'Transparent effect washed out the desktop background'
  await desktop.close()
  fallback=await browser.new_page(viewport={'width':1280,'height':720})
  await fallback.add_init_script("const old=HTMLCanvasElement.prototype.getContext;HTMLCanvasElement.prototype.getContext=function(t,...a){return t==='webgl'?null:old.call(this,t,...a)}")
  await fallback.goto(url);await fallback.wait_for_function("document.getElementById('title').textContent==='Night Drive'");await fallback.wait_for_timeout(300)
  assert await fallback.locator('#effect').evaluate('(e)=>!!e.getContext("2d")')
  assert await fallback.locator('#chat-mask').is_visible()
  await fallback.screenshot(path='artifacts/dec05-visualizer-fallback.png',omit_background=True)
  await fallback.close()
  blocked=await browser.new_page();await blocked.route('**/state',lambda route:route.abort());await blocked.goto(url);await blocked.wait_for_timeout(300)
  assert await blocked.locator('#startup-shield').is_visible(), 'Unloaded custom layout exposed unmasked game content'
  await blocked.close();await browser.close()
  print('PASS: Actual Edge WebGL renderer, Canvas fallback, proportional mask layout, disconnect privacy and fail-closed startup mask; no JavaScript errors')
asyncio.run(main())
