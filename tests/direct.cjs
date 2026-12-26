'use strict';
const {chromium}=require('playwright');
const {randomBytes}=require('node:crypto');
const {pathToFileURL}=require('node:url');
const path=require('node:path'),fs=require('node:fs');
const assert=require('node:assert/strict');
const {service,setup,openMock,bind,send,delivered,connect,errors,screenshot}=require('./pairing.cjs');
const wire=require('../android/ui/protocol');
const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:process.platform==='win32'?{channel:'chrome'}:{};
async function star(page){
  await page.evaluate(()=>{window.visits=[];window.open=(...args)=>window.visits.push(args);});
  for(const width of [320,360,390,480,800]){
    await page.setViewportSize({width,height:810});
    await page.click('#starEntry');
    assert.match(await page.textContent('#starPrompt'),/独立开发/);
    assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
    await page.keyboard.press('Escape');
    await page.waitForSelector('#starPrompt',{state:'hidden'});
  }
  await page.setViewportSize({width:390,height:844});
  await page.click('#starEntry');await page.click('#starSkip');
  assert.deepEqual(await page.evaluate(()=>window.visits),[]);
  await page.click('#starEntry');
  await screenshot(page,'mobile-star');
  await page.click('#starProject');
  assert.deepEqual(await page.evaluate(()=>window.visits),[['https://github.com/Sloan-Yang/PactLock','_blank','noopener,noreferrer']]);
  console.log('PASS Star dialog, dismissal, narrow screens and one fixed destination');
}
// Recreate the previous browser version's persisted state in this isolated
// Playwright profile. The original .pkey was only available as a local file.
async function legacy(page){
  await page.evaluate(async()=>{
    const db=await new Promise((resolve,reject)=>{
      const req=indexedDB.open('PactLockDevices');
      req.onsuccess=()=>resolve(req.result);req.onerror=()=>reject(req.error);
    });
    await new Promise((resolve,reject)=>{
      const tx=db.transaction('vault','readwrite'),store=tx.objectStore('vault');
      const all=store.getAllKeys();
      all.onsuccess=()=>{for(const key of all.result)if(key.startsWith('guardian/'))store.delete(key);};
      const get=store.get('main');
      get.onsuccess=()=>{
        for(const name of ['managed','announced','grants'])delete get.result.data[name];
        store.put(get.result,'main');
      };
      tx.oncomplete=resolve;tx.onabort=()=>reject(tx.error);
    });
    db.close();
  });
  await page.reload();await connect(page);
}
(async()=>{
  await service();
  const browser=await chromium.launch(opts);
  const a=await setup(browser,undefined,true),b=await setup(browser,{width:390,height:844});
  try{
    const name=Buffer.from('自习测试.exe').toString('base64');
    const id=randomBytes(16).toString('hex')+'ABC12DEF'.repeat(3);
    const invitation=['Pact1-request',id,name].join('|');
    await openMock(a,invitation);
    await b.goto(pathToFileURL(require('./local-client.cjs')).href);
    await star(b);await bind(a,b);await send(a,b);
    let downloads=0,pickers=0;
    b.on('download',()=>downloads++);b.on('filechooser',()=>pickers++);
    await b.getByRole('button',{name:'直接保管',exact:true}).click();
    await delivered(a,b);
    assert.equal(downloads+pickers,0);
    assert.equal(await b.isVisible('#managedRows .primary'),false);
    const receipt=await a.evaluate(()=>window.nativeReplies[0].raw);
    const lockedRaw=['Pact1-unlock',id,name,receipt.split('|')[2]].join('|');
    await wire.verifyReply(wire.request(invitation),receipt);
    const backup=b.waitForEvent('download');
    await b.getByRole('button',{name:'备份密钥',exact:true}).click();
    const file=await (await backup).path(),key=wire.parse(fs.readFileSync(file,'utf8'));
    assert.equal('Pact1-unlock|'+key.header,lockedRaw);
    assert.ok(await b.evaluate(async()=>{
      const profile=await PactDevice.load(null);
      return !JSON.stringify(profile.data).includes('Pact1-key|')&&Object.values(profile.data.managed)[0].phase==='waiting';
    }));
    await a.evaluate(async item=>{window.PactPairing.open(null);await window.PactPairing.reportLocks([item]);},{id,lockedRaw});
    await b.getByRole('button',{name:'给朋友解锁',exact:true}).waitFor();
    await legacy(b);
    assert.equal(await b.isVisible('#managed'),false);
    // The old guardian already acknowledged this notice. Restarting the
    // owner must restore the announcement without another custody request.
    await a.reload();await connect(a);
    await a.evaluate(item=>window.PactPairing.reportLocks([item]),{id,lockedRaw});
    const associate=b.getByRole('button',{name:'关联原密钥',exact:true});
    await associate.waitFor();
    const other=await wire.generate(wire.request(invitation));
    async function choose(file){
      const picker=b.waitForEvent('filechooser');await associate.click();await (await picker).setFiles(file);
    }
    await choose({name:'wrong.pkey',mimeType:'application/octet-stream',buffer:Buffer.from(other.raw)});
    await b.waitForSelector('#pairNote.err');assert.ok(await associate.isVisible());
    await choose(file);
    const give=b.getByRole('button',{name:'给朋友解锁',exact:true});
    await give.waitFor();
    await b.reload();await connect(b);await give.waitFor();
    await screenshot(b,'mobile-direct');
    assert.equal(await a.evaluate(()=>window.PactPairing.pendingGrants().length),0);
    console.log('PASS legacy key migration rejects wrong key and requires no repeat import');
    const before=downloads+pickers;
    await b.context().setOffline(true);
    await give.click();
    await b.getByText(/许可等待发送/).waitFor();
    assert.equal(downloads+pickers,before);
    await b.goto('about:blank');
    await b.context().setOffline(false);
    await b.goto(pathToFileURL(require('./local-client.cjs')).href);
    await connect(b);
    await a.waitForFunction(()=>window.PactPairing.pendingGrants().length===1);
    const grant=await a.evaluate(()=>window.PactPairing.pendingGrants()[0].raw);
    await wire.verifyReply(wire.request(lockedRaw),grant);
    await b.locator('#managedRows [data-phase="sent"]').waitFor();
    assert.match(await b.locator('#managedRows').innerText(),/许可已发送/);
    assert.doesNotMatch(await b.locator('#managedRows').innerText(),/已送达|对方已解锁/);
    assert.equal(await b.getByText(/对方已解锁/).count(),0);
    await a.evaluate(id=>window.PactPairing.released(id),id);
    await b.getByText(/对方已解锁/).waitFor();
    assert.equal(await give.count(),0);
    await b.getByRole('button',{name:'解绑',exact:true}).click();await b.click('#agree');
    await b.waitForSelector('#contacts',{state:'hidden'});
    assert.equal(await give.count(),0);
    assert.deepEqual(errors,[]);
    console.log('PASS offline direct grant, restart, owner confirmation and unlink');
  }catch(e){
    for(const page of [a,b])console.error(await page.evaluate(()=>['pairNote','networkProblem','managedRows'].map(id=>document.getElementById(id)?.textContent)).catch(()=>[]));
    throw e;
  }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
