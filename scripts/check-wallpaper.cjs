const {chromium} = require(process.env.PLAYWRIGHT_MODULE || 'playwright-core');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const root = process.argv[2] || 'C:/Program Files (x86)/Steam/steamapps/common/wallpaper_engine/projects/myprojects/gta-vi-wallpaper';
(async () => {
 const browser = await chromium.launch({executablePath:process.env.CHROMIUM_EXECUTABLE, headless:true});
 try {
 const page = await browser.newPage({viewport:{width:5120,height:1440}});
 const errors=[]; page.on('pageerror',e=>errors.push(e.message));
 await page.goto('file:///' + root + '/index.html');
 await page.waitForFunction(()=>document.querySelector('#sensor-cpu').textContent !== '—');
 await page.evaluate(()=>window.wallpaperPropertyListener.applyUserProperties({
  theme:{value:'night'},positionx:{value:85},scale:{value:104},screenlayout:{value:'dual'}
 }));
 async function bounds(label){
  const b=await page.locator('#conrad').boundingBox();
  assert(b.x>=2560 && b.x+b.width<=5120 && b.y>=0 && b.y+b.height<=1440, label+JSON.stringify(b));
 }
 await bounds('compact bounds');
 console.log('LIVE',await page.locator('#conrad').innerText());
 await page.screenshot({path:__dirname+'/../artifacts'+'/wallpaper-compact.png'});
 await page.locator('#sensor-details-button').click();
 assert(await page.locator('#sensor-details').isVisible());
 assert.equal(await page.locator('#sensor-cores>div').count(),6);
 await bounds('cores bounds');
 await page.screenshot({path:__dirname+'/../artifacts'+'/wallpaper-cores.png'});
 await page.locator('#sensor-cooling-button').click();
 await page.waitForFunction(()=>document.querySelector('#sensor-controls').disabled===false);
 assert.equal(await page.locator('#sensor-details').isVisible(),false);
 await bounds('cooling bounds');
 assert.equal(await page.locator('#sensor-fan-slider').getAttribute('min'),'38');
 assert.equal(await page.locator('#sensor-thermal-slider').getAttribute('min'),'65');
 await page.locator('#sensor-manual').check();
 await page.locator('#sensor-fan-slider').fill('55');
 assert.equal(await page.locator('#sensor-fan-target').textContent(),'55 %');
 // Intercept writes: validate actual button payloads without changing the GPU.
 const commands=[];
 let simulatedState=await page.evaluate(async()=>await (await fetch('http://127.0.0.1:19187/state',{
  headers:{'X-Conrad-Token':window.CONRAD_CONNECTION.token}
 })).json());
 await page.route('**/state',route=>route.fulfill({status:200,contentType:'application/json',body:JSON.stringify(simulatedState)}));
 await page.route('**/command', async route=>{
  commands.push(route.request().postDataJSON());
  simulatedState={...simulatedState,heatwaveActive:commands.at(-1).enabled===true};
  await route.fulfill({status:200,contentType:'application/json',body:JSON.stringify(simulatedState)});
 });
 await page.locator('#sensor-apply').click();
 await page.waitForFunction(()=>document.querySelector('#sensor-controls').disabled===false);
 assert.equal(commands[0].action,'apply'); assert.equal(commands[0].settings.fanPercent,55);
 await page.locator('#sensor-heatwave').click();
 await page.waitForFunction(()=>document.querySelector('#sensor-heatwave').getAttribute('aria-pressed')==='true');
 assert.deepEqual(commands[1],{action:'heatwave',enabled:true});
 await page.waitForFunction(()=>document.querySelector('#sensor-heatwave').disabled===false);
 await page.locator('#sensor-heatwave').click();
 await page.waitForFunction(()=>document.querySelector('#sensor-heatwave').getAttribute('aria-pressed')==='false');
 assert.deepEqual(commands[2],{action:'heatwave',enabled:false});
 await page.screenshot({path:__dirname+'/../artifacts'+'/wallpaper-cooling.png'});
 await page.route('**/state',route=>route.abort());
 await page.waitForFunction(()=>document.querySelector('#sensor-status').textContent==='CONRAD HORS LIGNE');
 assert.equal(await page.locator('#sensor-cpu').textContent(),'—');
 assert.equal(await page.locator('#sensor-heatwave').isDisabled(),true);
 await page.unroute('**/state');
 await page.waitForFunction(()=>document.querySelector('#sensor-cpu').textContent!=='—');
 // Host pause must stop polling, and resume must immediately refresh.
 let requests=0;page.on('request',r=>{if(r.url().endsWith('/state'))requests++;});
 await page.evaluate(()=>window.wallpaperPropertyListener.setPaused(true));
 const count=requests;await page.waitForTimeout(2500);assert.equal(requests,count);
 await page.evaluate(()=>window.wallpaperPropertyListener.setPaused(false));
 await page.waitForTimeout(300);assert(requests>count);
 for(const [width,height] of [[3840,1080],[2560,1440],[1920,1080]]){
  await page.evaluate(()=>window.wallpaperPropertyListener.applyUserProperties({screenlayout:{value:'auto'}}));
  await page.setViewportSize({width,height});
  for(const id of ['sensor-cooling-button','sensor-details-button']){
   await page.locator('#'+id).click();
   const b=await page.locator('#composition').boundingBox();
   assert(b.x>=0 && b.x+b.width<=width+1 && b.y>=0 && b.y+b.height<=height+1,JSON.stringify({width,height,b}));
  }
 }
 assert.deepEqual(errors,[]);console.log('PASS: live sensors, secondary bounds, both drawers, fan input, GPU command payloads, disconnect/reconnect, pause/resume, responsive sizes; no JS errors.');
 } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
