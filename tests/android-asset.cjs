'use strict';
// Run the release asset with the production WebView origin and a stub Java
// save callback. Use an ephemeral profile. Never connect to a real service.
const {chromium}=require('playwright');
const path=require('node:path');
const assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const asset=path.resolve(__dirname,'../android/app/src/main/assets/keeper.html');
const old=process.env.PACT_OLD_ASSET || require('./local-client.cjs');
const home='https://pactlock.invalid';
const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:process.platform==='win32'?{channel:'chrome'}:{};
(async()=>{
  const browser=await chromium.launch(opts);
  try{
    const context=await browser.newContext({viewport:{width:390,height:844}});
    const errors=[];
    await context.route('**/*',r=>{
      const url=r.request().url();
      if(url.startsWith('file:'))return r.continue();
      if(url===home+'/Connect.html'||url===home+'/keeper.html'){
        return r.fulfill({contentType:'text/html; charset=utf-8',path:url.endsWith('/keeper.html')?asset:old});
      }
      errors.push(new URL(url).origin);return r.abort();
    });
    await context.addInitScript(()=>{
      Object.defineProperty(navigator,'onLine',{get:()=>false});
    });
    const page=await context.newPage();
    page.setDefaultTimeout(8000);
    page.on('pageerror',e=>errors.push(e.message));
    page.on('websocket',()=>errors.push('unexpected WebSocket'));
    async function blocked(url){
      await page.goto(url);
      assert.equal(await page.locator('button').count(),0);
      assert.match(await page.locator('body').innerText(),/请安装/);
      assert.equal(await page.evaluate(async()=>(await indexedDB.databases()).length),0);
    }
    await blocked(home+'/keeper.html'); // origin without the Android host
    await page.addInitScript(()=>{
      window.AndroidPact={
        savePaired(){},enableNotifications(){},notice(){},
        save(name,raw){window.saved={name,raw};}
      };
    });
    await blocked(pathToFileURL(asset).href); // extracted asset, wrong origin
    console.log('PASS no standalone client or new identity outside the Android app');
    // Seed an earlier APK profile using its previous URL and key format.
    await page.goto(home+'/Connect.html');
    await page.waitForFunction(()=>document.querySelector('#deviceId')?.textContent);
    const previous=await page.evaluate(async()=>{
      const {data,keeper,save}=await PactDevice.load(null);
      const id='a2'.repeat(28),link='7'.repeat(32),peer='9'.repeat(64);
      const contact=data.contacts[link]={alias:'小林',active:true,id:link,peer};
      const key=await PactWire.generate(PactWire.request('Pact1-request|'+id+'|'+btoa('FocusDemo.exe')));
      await keeper.remember(contact,key);
      data.managed??={};
      data.managed[peer+'/'+id]={id,link,peer,alias:contact.alias,raw:'Pact1-unlock|'+key.header,phase:'locked',hasKey:true};
      await save(data);
      return {hash:await PactWire.digest(key.raw),display:document.querySelector('#deviceId').textContent};
    });
    await page.goto(home+'/keeper.html');
    await page.waitForSelector('#managedRows [data-pact]');
    assert.equal(await page.locator('#deviceId').textContent(),previous.display);
    assert.match(await page.locator('#managedRows').innerText(),/小林 · FocusDemo\.exe/);
    await page.getByRole('button',{name:'备份密钥',exact:true}).click();
    await page.waitForFunction(()=>window.saved);
    const backup=await page.evaluate(async()=>({
      name:window.saved.name,
      hash:Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(window.saved.raw))),
        b=>b.toString(16).padStart(2,'0')).join('').toUpperCase()
    }));
    assert.equal(backup.name,'Pact-a2a2a2a2.pkey');
    assert.equal(backup.hash,previous.hash);
    // Exercise the usage hook in an isolated copy of the WebView code.
    // A lock event never shares a pact ID or data about the selected app.
    const sandbox=await context.newPage();
    sandbox.setDefaultTimeout(5000);
    await sandbox.addInitScript(()=>{
      window.AndroidPact={savePaired(){},enableNotifications(){},notice(){},
        locks(){return JSON.stringify({rows:[]});}};
    });
    const reports=[];
    await sandbox.route('**/v2/usage',async r=>{
      if(r.request().method()==='POST')reports.push(r.request().postDataJSON());
      await r.fulfill({json:{ok:true},headers:{
        'Access-Control-Allow-Origin':home,'Access-Control-Allow-Headers':'*','Access-Control-Allow-Methods':'POST'
      }});
    });
    await sandbox.goto(home+'/keeper.html');
    await sandbox.waitForFunction(()=>document.querySelector('#deviceId')?.textContent);
    const choice=sandbox.locator('#shareUsage');
    assert.equal(await choice.isChecked(),false);
    const completed=()=>sandbox.evaluate(()=>window.dispatchEvent(new Event('pact-lock-completed')));
    await completed();
    await sandbox.waitForTimeout(80);
    assert.equal(reports.length,0);
    async function next(action){
      const ready=sandbox.waitForRequest(r=>r.method()==='POST'&&r.url().endsWith('/v2/usage'));
      await action();await ready;
    }
    await next(()=>choice.check());
    await next(completed);
    await choice.uncheck();await completed();await sandbox.waitForTimeout(100);
    assert.equal(reports.length,2);
    const version=require('../package.json').version;
    assert.deepEqual(reports[0],{platform:'android',version});
    assert.match(reports[1].lock,/^[a-f0-9]{32}$/);
    assert.deepEqual(reports[1],{platform:'android',version,lock:reports[1].lock});
    await sandbox.close();
    console.log('PASS Android usage requires opt-in and respects revocation');
    await page.click('#offlineTab');
    assert.ok(await page.isVisible('#offline'));
    assert.deepEqual(errors,[]);
    console.log('PASS Android upgrade retains the device, pairing, encrypted key, backup and offline controls');
  }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
