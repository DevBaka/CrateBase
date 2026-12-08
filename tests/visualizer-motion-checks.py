"""Exercise the local preview against the running app without touching playback."""
import asyncio
import os
from pathlib import Path
import sqlite3
import sys
sys.path.insert(0, str(Path('artifacts/visual-browser-tests/python').resolve()))
from playwright.async_api import async_playwright
from PIL import Image, ImageChops, ImageStat

with sqlite3.connect(Path(os.environ['LOCALAPPDATA']) / 'Cratebase/cratebase.db') as db:
    token = db.execute("SELECT json FROM workspace_state WHERE key='visualizer-token-v1'").fetchone()[0]
url = f'http://127.0.0.1:5875/visualizer/{token}/?desktop=1'


async def compare_motion(page, name):
    await page.goto(url)
    await page.wait_for_function("()=>document.getElementById('startup-shield').hidden")
    await page.wait_for_timeout(1200)
    first = Path(f'artifacts/dec05-{name}-before.png')
    second = Path(f'artifacts/dec05-{name}-after.png')
    await page.screenshot(path=str(first))
    await page.wait_for_timeout(4500)
    await page.screenshot(path=str(second))
    a = Image.open(first).convert('RGB')
    b = Image.open(second).convert('RGB')
    delta = ImageChops.difference(a.crop((40,80,1240,520)), b.crop((40,80,1240,520)))
    mean = sum(ImageStat.Stat(delta).mean) / 3
    assert mean > .05, f'{name} effect did not visibly move: {mean}'
    assert max(b.getpixel((20,20))) < 20, 'Full-frame color wash'
    return mean


async def main():
    async with async_playwright() as p:
        browser = await p.chromium.launch(executable_path=r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',headless=True,args=['--use-angle=swiftshader','--enable-unsafe-swiftshader'])
        page = await browser.new_page(viewport={'width':1280,'height':720})
        errors=[]
        page.on('pageerror', lambda error: errors.append(str(error)))
        gl_delta = await compare_motion(page, 'visualizer-live-webgl')
        revision={'value':'first'}
        await page.route('**/assets-version', lambda route: route.fulfill(body=revision['value']))
        await page.wait_for_timeout(1700)
        navigations=[]
        page.on('framenavigated', lambda frame: navigations.append(frame))
        revision['value']='second'
        await page.wait_for_timeout(2100)
        assert navigations, 'Renderer update did not reload the visualizer'
        await page.close()
        fallback = await browser.new_page(viewport={'width':1280,'height':720})
        fallback.on('pageerror',lambda error: errors.append(str(error)))
        await fallback.add_init_script("const old=HTMLCanvasElement.prototype.getContext;HTMLCanvasElement.prototype.getContext=function(t,...a){return t==='webgl'?null:old.call(this,t,...a)}")
        fallback_delta = await compare_motion(fallback, 'visualizer-live-canvas')
        assert not errors, errors
        await browser.close()
        print(f'PASS: Visible effect motion in WebGL ({gl_delta:.3f}) and Canvas ({fallback_delta:.3f}), dark compositing and visualizer-only automatic reload; no JavaScript errors')

asyncio.run(main())
