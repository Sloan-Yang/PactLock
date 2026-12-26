// Exercise the Android offline-file interface with all network access disabled. On Windows,
// use a disposable CNG key and return the two files to the native fixture.
'use strict';
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
const wire=require('../android/ui/protocol');

(async()=>{
  const fixture=process.argv.includes('--fixture');
  const dist=path.resolve(__dirname,'../dist');
  const previews=path.join(dist,'previews');
  fs.mkdirSync(previews,{recursive:true});
  const request=wire.request('Pact1-request|'+'a723c51f'.repeat(7)+'|'+Buffer.from('示例程序.exe').toString('base64'));
  const key=fixture?wire.parse(fs.readFileSync('temporary.pkey','utf8')):await wire.generate(request);
  const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:process.platform==='win32'?{channel:'chrome'}:{};
  const browser=await chromium.launch({...opts,headless:true});
  try{
    const context=await browser.newContext({offline:true,viewport:{width:1060,height:760}});
    // Chromium can report online on a file: navigation even when Playwright
    // has disabled its network stack. Exercise both layers of offline mode.
    await context.addInitScript(()=>Object.defineProperty(navigator,'onLine',{get:()=>false}));
    const page=await context.newPage();
    const errors=[],network=[];
    page.setDefaultTimeout(8000);
    page.on('pageerror',error=>errors.push(error.message));
    page.on('request',req=>{if(/^https?:/i.test(req.url()))network.push(req.url());});
    page.on('websocket',socket=>network.push(socket.url()));
    await page.goto(pathToFileURL(require('./local-client.cjs')).href);
    assert.ok(await page.isHidden('#localTab'),'local controls require the native Android bridge');
    assert.deepEqual(await page.locator('nav button:visible').allTextContents(),['朋友设备','离线文件']);
    await page.click('#offlineTab');
    assert.ok(await page.isHidden('#remote'));
    assert.equal(await page.locator('#offline input:not([type="file"]),#offline textarea').count(),0);
    async function preview(name){
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
      await page.screenshot({path:path.join(previews,name+'.png'),fullPage:true});
    }
    await preview('offline');
    const open=async (name,raw)=>page.setInputFiles('#file',{name,mimeType:'application/octet-stream',buffer:Buffer.from(raw)});
    await open('bad.pkey','invalid');
    await page.waitForSelector('#note.err');
    assert.ok(await page.isHidden('#sign'));
    await open('sample.pkey',key.raw);
    await page.waitForSelector('#sign:visible');
    assert.equal(await page.textContent('#title'),key.label);
    await page.setViewportSize({width:390,height:844});
    await preview('offline-key');
    let downloads=0;
    page.on('download',()=>downloads++);
    await page.click('#release');
    await page.waitForSelector('#decision:visible');
    assert.equal(await page.evaluate(()=>document.activeElement.id),'decline');
    await page.keyboard.press('Escape');
    await page.waitForSelector('#decision',{state:'hidden'});
    assert.equal(downloads,0);
    let last;
    for(const type of ['receipt','release']){
      const pending=page.waitForEvent('download');
      await page.click('#'+type);
      await page.click('#agree');
      const download=await pending;
      assert.equal(download.suggestedFilename(),'Pact-'+key.id.slice(0,8)+'.'+type);
      const signed=wire.parse(fs.readFileSync(await download.path(),'utf8'));
      assert.equal(signed.id,key.id);
      assert.equal(signed.ext,type);
      if(fixture)await download.saveAs('test.'+type);
      last=signed;
    }
    assert.equal(downloads,2);
    await wire.verifyReply(wire.request('Pact1-unlock|'+key.header),last.raw);
    await page.click('#remoteTab');
    await page.click('#offlineTab');
    assert.ok(await page.isVisible('#choose'));
    assert.ok(await page.isHidden('#sign'));
    await open('permit.release',last.raw);
    await page.waitForSelector('#item:visible');
    assert.ok(await page.isHidden('#sign'));
    await page.click('#forget');
    assert.ok(await page.isVisible('#choose'));
    assert.deepEqual(errors,[]);
    assert.deepEqual(network,[]);
    console.log('PASS offline signing, refusal, local exports and clearing the key without network requests');
  }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
