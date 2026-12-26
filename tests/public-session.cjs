'use strict';
// Opt-in only. Two disposable profiles and a synthetic request on the official service.
// Run from the repo root: node tests/public-session.cjs --public 120
const {chromium}=require('playwright');
const {randomBytes}=require('node:crypto');
const assert=require('node:assert/strict');
const t=require('./pairing.cjs'),wire=require('../android/ui/protocol.js');
const duration=Number(process.argv[3]);
if(process.argv[2]!=='--public'||!Number.isSafeInteger(duration)||duration<60||duration>7200){
  console.error('需要明确指定 --public 与等待秒数（60 至 7200）。');process.exit(2);
}
const target=Date.now()+duration*1000;
const log=(...args)=>console.log(new Date().toISOString(),...args);
const results={},endpoint='https://api.sloan-yang.com/v2/';
function inspect(page,name){
  const count=results[name]={opened:0,ready:0,closed:0,sync:0,serverError:0,offline:0,pageError:0};
  page.setDefaultTimeout(180000);
  page.on('websocket',ws=>{
    if(ws.url()!=='wss://api.sloan-yang.com/v2/events')return;
    count.opened++;
    ws.on('framereceived',ev=>{
      try{if(JSON.parse(ev.payload).event==='ready'){count.ready++;log(name,'WebSocket ready');}}catch{}
    });
    ws.on('close',()=>{count.closed++;log(name,'WebSocket closed');});
  });
  page.on('response',r=>{
    if(!r.url().startsWith(endpoint))return;
    if(r.url().endsWith('/sync')&&r.request().method()==='POST'&&r.status()===200)count.sync++;
    if(r.status()>=500){count.serverError++;log(name,'HTTP',r.status());}
  });
  page.on('requestfailed',r=>{
    if(r.url().startsWith(endpoint)){count.offline++;log(name,'HTTP unavailable');}
  });
  page.on('pageerror',()=>count.pageError++);
}
async function main(){
  const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:
    process.platform==='win32'?{channel:'chrome'}:{};
  const b=await chromium.launch(opts);
  let linked=false,app;
  try{
    const owner=await t.setup(b,undefined,true);
    const c=await b.newContext({acceptDownloads:true,viewport:{width:940,height:820}});
    await c.addInitScript(()=>window.showSaveFilePicker=undefined);
    app=await c.newPage();
    inspect(owner,'owner');inspect(app,'guardian');
    const raw='Pact1-request|'+randomBytes(28).toString('hex')+'|'+Buffer.from('PactLock 配对测试').toString('base64');
    await app.goto(require('node:url').pathToFileURL(require('./local-client.cjs')).href);
    await t.openMock(owner,raw);await t.bind(owner,app,true);linked=true;
    await t.send(owner,app);
    const {key,file}=await t.downloadKey(app);
    await t.select(app,file);await t.delivered(owner,app);
    const receipt=await owner.evaluate(()=>window.nativeReplies);
    assert.equal(receipt.length,1);
    assert.ok(await wire.verifyReply(wire.request(raw),receipt[0].raw));
    const unlock='Pact1-unlock|'+key.header;
    await owner.evaluate(v=>PactPairing.open(v),unlock);
    await owner.waitForSelector('#sendRequest');
    log('PASS paired by QR and fingerprints, receipt verified. Next request',new Date(target).toISOString());
    while(Date.now()<target){
      await app.waitForTimeout(Math.max(0,Math.min(120000,target-Date.now())));
      log('watch',JSON.stringify(results));
    }
    log('Testing refusal over the same binding');
    await t.send(owner,app);
    await app.getByRole('button',{name:'拒绝',exact:true}).click();await app.click('#agree');
    await owner.waitForFunction(()=>document.querySelector('#ownerTitle').textContent.includes('已拒绝'));
    assert.equal(await owner.evaluate(()=>nativeReplies.length),1);
    log('PASS refusal, no authorization');
    await app.waitForTimeout(60000);
    await t.send(owner,app);await t.select(app,file);await t.delivered(owner,app);
    const responses=await owner.evaluate(()=>window.nativeReplies);
    assert.equal(responses.length,2);
    assert.ok(await wire.verifyReply(wire.request(unlock),responses[1].raw));
    await app.waitForFunction(()=>document.querySelector('#pairState').textContent==='实时在线');
    assert.equal(t.errors.length+results.owner.pageError+results.guardian.pageError,0);
    log('PASS sole original-key approval verified',JSON.stringify(results));
  }finally{
    try{
      if(linked){
        await app.getByRole('button',{name:'解绑',exact:true}).click();await app.click('#agree');
        await app.waitForSelector('#contacts',{state:'hidden'});
        log('Test binding removed');
      }
    }finally{await b.close();}
  }
}
main().catch(e=>{log('FAIL',e.name,e.stack.split('\n').filter(s=>s.includes('.cjs:')).slice(0,2));process.exitCode=1;});
