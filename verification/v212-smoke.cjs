// Usage: node verification/v212-smoke.cjs <dotnet.exe> <application-directory> [output-directory]
// Requires Playwright + Chrome. Does not install a driver or alter firewall rules.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {spawn,execFile}=require('node:child_process');
const {promisify}=require('node:util');
const {chromium}=require('playwright');
const run=promisify(execFile),delay=ms=>new Promise(r=>setTimeout(r,ms));
const sdk=process.argv[2],app=path.resolve(process.argv[3]),output=path.resolve(process.argv[4]||path.join(__dirname,'v212'));
const source=path.resolve(__dirname,'../src/RiseMonitor.App');
fs.mkdirSync(output,{recursive:true});
const now=new Date().toISOString();
function device(category,name,readings,properties={}){
 const id='/test/'+category;
 return {id,category,name,properties,sensors:readings.map(([name,type,value],i)=>({id:id+'/'+i,hardwareId:id,hardwareName:name,name,type,value,observedAt:now,provider:'Fixture',kind:'Measured',state:'ok'}))};
}
const fixture={timestamp:now,ready:true,libraryVersion:'synthetic test',driver:{administrator:false,status:'test',installedVersion:null},inventory:[],issues:[],devices:[
 device('cpu','Örnek işlemci',[['CPU Total','Load',25],['CPU Package','Temperature',46],['CPU Package','Power',45]]),
 device('gpu','Örnek ekran kartı',[['GPU Core','Load',35],['GPU Core','Temperature',52],['GPU Package','Power',90]]),
 device('ram','Örnek bellek',[['Memory','Load',52]],{MemoryType:'DDR4',ConfiguredSpeedMhz:'2400'}),
 device('motherboard','Örnek anakart',[['Temperature #1','Temperature',34]]),
 device('disk','Örnek SSD',[['Total Activity','Load',14],['Temperature','Temperature',37]],{MediaType:'SSD'})
]};
const fixtureFile=path.join(output,'fixture.json'),connectionFile=path.join(output,'connection.json'),dll=path.join(app,'RiseMonitor.dll');
fs.writeFileSync(fixtureFile,JSON.stringify(fixture));
const checks=[];
(async()=>{
 assert(fs.readFileSync(path.join(app,'RiseMonitor.exe')).includes(Buffer.from('level="requireAdministrator"')));
 checks.push('Executable requests administrator rights.');
 await run(sdk,[dll,'--fixture='+fixtureFile,'--port=0','--data-dir='+path.join(output,'capture-data'),'--capture-window='+path.join(output,'launcher.png')],{windowsHide:true,timeout:25000});
 assert(fs.statSync(path.join(output,'launcher.png')).size>10000);checks.push('Launcher renders and exits successfully with synthetic readings.');
 if(fs.existsSync(connectionFile))fs.unlinkSync(connectionFile);
 const server=spawn(sdk,[dll,'--fixture='+fixtureFile,'--port=0','--headless-seconds=60','--data-dir='+path.join(output,'server-data'),'--connection-file='+connectionFile],{windowsHide:true,stdio:'pipe'});
 let serverError='';server.stderr.on('data',b=>serverError+=b);server.stdout.resume();
 let browser;
 try{
  for(let i=0;i<150&&!fs.existsSync(connectionFile);i++){assert(server.exitCode===null,serverError);await delay(100);}
  const connection=JSON.parse(fs.readFileSync(connectionFile,'utf8')),origin=new URL(connection.url).origin;
  assert.equal((await(await fetch(origin+'/health')).json()).version,'1');
  for(let i=0;i<30;i++){const s=await(await fetch(connection.api)).json();if(s.devices.length){assert(s.issues.some(i=>i.code==='simulation'));break;}await delay(100);}
  const first=await(await fetch(connection.api)).json();assert(first.devices.some(d=>d.category==='disk'));
  await delay(1200);const second=await(await fetch(connection.api)).json();assert.notEqual(first.sampledAt,second.sampledAt);
  assert.equal((await fetch(origin+'/api/incorrect')).status,404);
  for(const [url,file]of [['/assets/themes.css','Web/themes.css'],['/assets/presentation.js','Web/presentation.js'],['/assets/anton.ttf','Assets/Anton-Regular.ttf']]){
   const response=await fetch(origin+url);assert.equal(response.status,200);assert(Buffer.from(await response.arrayBuffer()).equals(fs.readFileSync(path.join(source,file))));
  }
  checks.push('Published server reports 1, streams fresh fixture readings, rejects incorrect keys and serves matching offline assets.');
  browser=await chromium.launch({channel:'chrome',headless:true});const page=await browser.newPage({viewport:{width:1440,height:1000}}),errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  await page.goto(connection.url);await page.waitForSelector('.gauge');await page.evaluate(()=>document.fonts.ready);
  assert.equal(await page.locator('.gauge').count(),4);assert.equal(await page.locator('.sidebar,#filter').count(),0);
  await page.locator('#devices-toggle').click();assert.equal(await page.locator('.card[data-category=disk]').count(),1);
  await page.locator('#back-to-monitor').click();await page.locator('[data-theme-choice=gold]').click();
  await page.screenshot({path:path.join(output,'published-desktop.png'),fullPage:true});
  await page.setViewportSize({width:390,height:844});await page.waitForTimeout(150);
  await page.locator('#theme-menu > summary').click();await page.locator('[data-theme-choice=frost]').click();
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
  await page.screenshot({path:path.join(output,'published-phone.png'),fullPage:true});assert.deepEqual(errors,[]);
  checks.push('Real served page works with its security policy on desktop and phone, including navigation and themes; no JavaScript errors.');
  await browser.close();browser=null;
  const ui=await run(process.execPath,[path.join(__dirname,'v211-browser.cjs'),connectionFile],{windowsHide:true,timeout:40000,env:{...process.env,DIVIIA_TEST_OUTPUT:path.join(output,'browser')}});
  process.stdout.write(ui.stdout);checks.push('All ten detailed browser regression checks passed.');
 }finally{if(browser)await browser.close();if(server.exitCode===null){const exited=new Promise(r=>server.once('exit',r));server.kill();await exited;}}
 fs.writeFileSync(path.join(output,'smoke-results.json'),JSON.stringify({passed:checks.length,checks,scope:'Published binaries, synthetic fixture, desktop/mobile Chrome. Actual installer installation and all physical hardware models are outside this test.'},null,2));
 console.log(JSON.stringify({passed:checks.length,checks},null,2));
})().catch(e=>{console.error(e);process.exitCode=1});
