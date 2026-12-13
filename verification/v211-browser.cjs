const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {chromium}=require('playwright');
const base=path.resolve(__dirname,'../src/RiseMonitor.App'),output=path.resolve(process.env.DIVIIA_TEST_OUTPUT||path.join(__dirname,'v211'));fs.mkdirSync(output,{recursive:true});
const connection=JSON.parse(fs.readFileSync(process.argv[2]||path.join(process.env.LOCALAPPDATA,'RiseMonitor2/current-connection.json'),'utf8').replace(/^\uFEFF/,''));
const delay=ms=>new Promise(r=>setTimeout(r,ms));
(async()=>{
 const snapshot=structuredClone(await(await fetch(connection.api)).json());snapshot.state='live';snapshot.issues=[{code:'simulation',message:'TEST VERİSİ · Arayüz doğrulaması'}];
 const cpu=snapshot.devices.find(d=>d.category==='cpu'),usage=cpu.metrics.find(m=>m.key==='usage');usage.value=10;
 let offline=false;
 const browser=await chromium.launch({channel:'chrome',headless:true});const checks=[],errors=[],requests=[];
 try{
 const page=await browser.newPage({viewport:{width:1440,height:1000},reducedMotion:'no-preference'});
 page.on('pageerror',e=>errors.push(e.message));page.on('request',r=>requests.push(r.url()));
 await page.route('http://diviia.test/**',route=>{
  const url=new URL(route.request().url());
  if(url.pathname==='/api/test')return offline?route.abort():route.fulfill({json:{...snapshot,sampledAt:new Date().toISOString()}});
  const assets={'/assets/themes.css':['Web/themes.css','text/css'],'/assets/presentation.js':['Web/presentation.js','text/javascript'],'/assets/anton.ttf':['Assets/Anton-Regular.ttf','font/ttf']};
  if(assets[url.pathname]){const [file,type]=assets[url.pathname];return route.fulfill({contentType:type,body:fs.readFileSync(path.join(base,file))});}
  return route.fulfill({contentType:'text/html',body:fs.readFileSync(path.join(base,'Web/dashboard.html'),'utf8').replaceAll('__TOKEN__','test').replaceAll('__NONCE__','test')});
 });
 await page.goto('http://diviia.test/test');await page.waitForSelector('.gauge');await page.evaluate(()=>document.fonts.ready);
 assert.equal(await page.locator('#filter,#storage-toggle,.sidebar,[data-view]').count(),0);
 assert.equal(await page.getByText('Genel bakış',{exact:true}).count(),0);
 assert.equal(await page.locator('.theme-choice').count(),6);assert(await page.locator('#theme-menu').evaluate(e=>e.open));
 assert((await page.locator('.top').boundingBox()).height<90);
 checks.push('Search, sidebar and old navigation removed; desktop gauges start near the top.');
 const needle=page.locator('.gauge[data-gauge=cpu] .dial-needle');
 await page.evaluate(()=>window.originalNeedle=document.querySelector('.gauge[data-gauge=cpu] .dial-needle'));
 const button=page.locator('.gauge[data-gauge=cpu] [data-open-device]');await button.focus();
 await delay(1200);assert(await page.evaluate(()=>window.originalNeedle===document.querySelector('.gauge[data-gauge=cpu] .dial-needle')));assert(await button.evaluate(e=>e===document.activeElement));
 usage.value=90;await page.waitForFunction(()=>document.querySelector('.gauge[data-gauge=cpu] .dial').dataset.fraction==='0.9');
 const angle=()=>needle.evaluate(e=>{const m=new DOMMatrixReadOnly(getComputedStyle(e).transform);return Math.atan2(m.b,m.a)*180/Math.PI;});
 const angles=[await angle()];await delay(180);angles.push(await angle());await delay(250);angles.push(await angle());await delay(400);angles.push(await angle());await delay(500);angles.push(await angle());
 assert(angles[0]<90,JSON.stringify(angles));assert(angles[1]>angles[0]&&angles[2]>angles[1]&&angles[3]>angles[2],JSON.stringify(angles));assert(Math.abs(angles.at(-1)-104)<1,JSON.stringify(angles));
 assert(await page.evaluate(()=>window.originalNeedle===document.querySelector('.gauge[data-gauge=cpu] .dial-needle')));
 checks.push('Needle elements persist and move through intermediate angles over 1.25 seconds; polling preserves keyboard focus.');
 await button.click();assert.equal(await page.locator('#dashboard .card').count(),1);assert(await page.locator('.card[data-category=cpu] .more').evaluate(e=>e.open));
 await page.locator('#devices-toggle').click();const diskCount=snapshot.devices.filter(d=>d.category==='disk').length;
 assert.equal(await page.locator('.card[data-category=disk]').count(),diskCount);assert.equal(await page.locator('.card[data-category=cpu]').count(),snapshot.devices.filter(d=>d.category==='cpu').length);assert.equal(await page.locator('.card[data-category=power]').count(),1);
 checks.push('Combined view includes hardware, disks and power; gauge detail controls open the corresponding device.');
 const power=page.locator('.card[data-category=power]');await power.locator('summary').click();const estimate=power.locator('[data-estimate]').first();
 if(await estimate.count()){await estimate.fill('12.3');await delay(1200);assert.equal(await estimate.inputValue(),'12.3');assert(await estimate.evaluate(e=>e===document.activeElement));}
 await page.locator('#back-to-monitor').click();assert(await page.locator('#overview').isVisible());assert(await page.locator('#dashboard').isHidden());
 checks.push('Returning to gauges works; power estimate editing survives polling.');
 await page.locator('[data-theme-choice=gold]').click();assert.equal(await page.locator('html').getAttribute('data-theme'),'gold');
 assert((await page.evaluate(()=>getComputedStyle(document.body).backgroundImage)).includes('linear-gradient'));
 assert.equal(await page.evaluate(()=>getComputedStyle(document.documentElement).getPropertyValue('--accent').trim()),'#e6b83f');
 await page.screenshot({path:path.join(output,'gold-desktop.png'),fullPage:true});
 await page.reload();await page.waitForSelector('.gauge');assert.equal(await page.locator('html').getAttribute('data-theme'),'gold');
 checks.push('Gold uses a carbon-fiber weave and a warmer gold accent; theme selection survives reload.');
 for(const id of ['emerald','amethyst','crimson','frost','cyan','gold']){await page.locator('[data-theme-choice='+id+']').click();assert.equal(await page.locator('html').getAttribute('data-theme'),id);assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));}
 assert.equal(await page.locator('[data-theme-choice=frost]').innerText(),'Beyaz');assert.equal(await page.locator('[data-theme-choice=frost] i').evaluate(e=>getComputedStyle(e).backgroundColor),'rgb(255, 255, 255)');
 await page.locator('[data-theme-choice=emerald]').click();assert.equal(await page.evaluate(()=>getComputedStyle(document.documentElement).getPropertyValue('--accent').trim()),'#31e86b');
 checks.push('Six themes work; Beyaz has a white circular swatch and emerald is greener.');
 for(const [name,width,height]of [['phone',390,844],['small-phone',320,640],['tablet',768,1024],['landscape',844,390]]){
  await page.setViewportSize({width,height});await delay(100);assert(!(await page.locator('#theme-menu').evaluate(e=>e.open)));
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),name);
  assert((await page.locator('.top').boundingBox()).height<90,name);
  await page.locator('#theme-menu > summary').click();assert(await page.locator('[data-theme-choice=frost]').isVisible());
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),name+' open theme menu');
  await page.locator('[data-theme-choice=frost]').click();assert(!(await page.locator('#theme-menu').evaluate(e=>e.open)));
  await page.screenshot({path:path.join(output,'white-'+name+'.png'),fullPage:true});
  await page.locator('#devices-toggle').click();assert.equal(await page.locator('.card[data-category=disk]').count(),diskCount);assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),name+' hardware');
  await page.locator('#back-to-monitor').click();
 }
 checks.push('Phone, narrow phone, tablet and landscape layouts fit without a sidebar or horizontal overflow; hardware remains accessible.');
 await page.setViewportSize({width:390,height:844});await page.locator('#theme-menu > summary').click();await page.keyboard.press('Escape');assert(!(await page.locator('#theme-menu').evaluate(e=>e.open)));
 await page.locator('#theme-menu > summary').click();await page.locator('[data-theme-choice=emerald]').click();await page.screenshot({path:path.join(output,'emerald-phone.png'),fullPage:true});
 offline=true;await page.waitForFunction(()=>document.querySelector('#dashboard').dataset.state==='disconnected');assert.equal(await page.locator('.gauge:not(.unavailable)').count(),0);assert((await page.locator('.dial-number').allTextContents()).every(s=>s==='—'));
 offline=false;await page.waitForFunction(()=>document.querySelector('#dashboard').dataset.state==='live');assert((await page.locator('.gauge:not(.unavailable)').count())>0);
 checks.push('Connection loss hides needles and clears stale values; reconnect restores readings.');
 await page.emulateMedia({reducedMotion:'reduce'});assert.equal(await needle.evaluate(e=>getComputedStyle(e).transitionDuration),'0s');
 checks.push('Reduced-motion preference disables needle transitions.');
 assert.deepEqual(errors,[]);assert(requests.every(u=>new URL(u).origin==='http://diviia.test'));
 checks.push('No JavaScript errors or external asset requests.');
 const result={passed:checks.length,checks,angles,scope:'Browser checks on current source with clearly marked fixture data and emulated viewport sizes.'};fs.writeFileSync(path.join(output,'browser-results.json'),JSON.stringify(result,null,2));console.log(JSON.stringify(result,null,2));
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
