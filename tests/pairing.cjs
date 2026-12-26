'use strict';
// End-to-end tests use an isolated client profile per device and the real v2 API.
// The default is a disposable fixture compiled for the local service.
// Only --public sends synthetic test data to the production mailbox.
const {chromium}=require('playwright');
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const {once}=require('node:events');
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {pathToFileURL}=require('node:url');
const wire=require('../android/ui/protocol');
const publicTest=process.argv.includes('--public');
const endpoint=publicTest?'https://api.sloan-yang.com':'http://127.0.0.1:18761';
const events=endpoint.replace(/^http/,'ws')+'/v2/events';
const pageUrl=pathToFileURL(require('./local-client.cjs')).href;
const out=path.resolve(__dirname,'../dist/previews');
const errors=[],sent=[];
const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:process.platform==='win32'?{channel:'chrome'}:{};
async function service(){
  const health=await fetch(endpoint+'/healthz',{redirect:'error',signal:AbortSignal.timeout(15000)});
  assert.equal(health.status,200,'PactLock health endpoint');
  assert.deepEqual(await health.json(),{service:'pactlock',protocol:2});
}
function observe(page){
  page.setDefaultTimeout(publicTest?45000:12000);
  page.on('pageerror',e=>errors.push(e.message));
  page.on('request',r=>{
    if(!/^https?:/.test(r.url()))return;
    if(!r.url().startsWith('http://127.0.0.1:')&&new URL(r.url()).origin!==endpoint)errors.push('unexpected remote URL');
    if(r.url().startsWith(endpoint+'/v2/')){
      const text=r.postData()||'';
      if(/Pact1-|[.]pkey|"key":|"dh":|"d":/.test(text))errors.push('private payload on API');
      if(r.url().endsWith('/send')&&text)sent.push(JSON.parse(text));
    }
  });
  page.on('websocket',ws=>{
    if(ws.url()!==events)errors.push('unexpected socket');
    ws.on('framesent',frame=>{if(!/^[A-Za-z0-9_-]{43}$/.test(frame.payload))errors.push('unexpected frame');});
  });
  return page;
}
async function setup(browser,viewport={width:1000,height:790},owner=false){
  const context=await browser.newContext({viewport,acceptDownloads:true});
  await context.addInitScript(isOwner=>{
    window.showSaveFilePicker=undefined;
    if(isOwner){
      window.nativeReplies=[];
      window.PactMac={localState:()=>({}),receiveReply:async(id,raw)=>{window.nativeReplies.push({id,raw});}};
    }
  },owner);
  return observe(await context.newPage());
}
async function screenshot(page,name){
  fs.mkdirSync(out,{recursive:true});
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'must fit '+name);
  await page.screenshot({path:path.join(out,name+'.png'),fullPage:true,mask:[
    page.locator('#pairNumber:visible'),page.locator('#codeImage:visible'),page.locator('#fingerprint:visible')
  ],maskColor:'#d9eee4'});
}
async function connect(page){
  await page.waitForFunction(()=>document.querySelector('#deviceId')?.textContent.length>0);
  assert.equal(await page.locator('#serviceOpen,#servicePanel,#refresh,#pauseService').count(),0);
  await page.waitForFunction(()=>document.querySelector('#pairState').textContent==='实时在线');
}
async function bind(a,b,qr=false){
  await connect(a);await connect(b);
  if(await a.isVisible('#addDevice')&&!(await a.isVisible('#createPair')))await a.click('#addDevice');
  await a.click('#createPair');
  await a.waitForSelector('#copyNumber');
  const code=(await a.textContent('#pairNumber')).replaceAll(' ','');
  assert.match(code,/^[A-HJ-NP-Z2-9]{12}$/);
  if(qr){
    const image=await a.locator('#codeImage').screenshot();
    await b.setInputFiles('#qrFile',{name:'test.png',mimeType:'image/png',buffer:image});
    await b.waitForFunction(()=>document.querySelector('#joinCode').value.length>10);
    assert.equal((await b.inputValue('#joinCode')).replaceAll(' ',''),code);
  }else await b.fill('#joinCode',code.toLowerCase());
  await b.click('#join');
  await Promise.all([a.waitForSelector('#approve'),b.waitForSelector('#approve')]);
  const finger=await a.textContent('#fingerprint');
  assert.match(finger,/^[A-F0-9]{4}( [A-F0-9]{4}){3}$/);
  assert.equal(finger,await b.textContent('#fingerprint'));
  await a.fill('#alias','远程保管设备');
  await b.fill('#alias','本机申请方');
  await a.click('#approve');
  await a.waitForSelector('#approve',{state:'hidden'});
  assert.equal(await b.isVisible('#inbox'),false);
  await b.click('#approve');
  await Promise.all([a.waitForSelector('#contacts'),b.waitForSelector('#contacts')]);
  await a.waitForSelector('#pairCard',{state:'hidden'});
  return code;
}
async function send(a,b){
  await a.click('#sendRequest');
  await a.click('#agree');
  if(b)await b.waitForSelector('#inbox .primary');
}
async function downloadKey(b){
  const pending=b.waitForEvent('download');
  await b.locator('#inbox .save-key').first().click();
  const file=await (await pending).path();
  const key=wire.parse(fs.readFileSync(file,'utf8'));
  await b.waitForSelector('#pairNote');
  assert.match(await b.textContent('#pairNote'),/已有密钥/);
  return {file,key};
}
async function select(b,file,agree=true){
  const picker=b.waitForEvent('filechooser');
  const saved=b.getByRole('button',{name:'已有密钥'});
  if(await saved.isVisible())await saved.click();
  else await b.getByRole('button',{name:'选择密钥并审核',exact:true}).first().click();
  await (await picker).setFiles(file);
  if(agree!==null)await b.click(agree?'#agree':'#decline');
  if(agree===false)await b.waitForFunction(()=>document.querySelector('#pairNote').textContent.includes('已取消'));
}
async function delivered(a,b){
  await a.waitForFunction(()=>document.querySelector('#macOwner') ?
    document.querySelector('#macLocal')?.getClientRects().length&&document.querySelector('#macAction:enabled') :
    document.querySelector('#pairState').textContent==='签名已验证');
  await b.waitForSelector('#inbox',{state:'hidden'});
  await b.waitForFunction(()=>document.querySelector('#activity').textContent.includes('已发送'));
}
async function openMock(a,request){
  await a.goto(pageUrl);
  await a.evaluate(raw=>window.PactPairing.open(raw),request);
  await connect(a);
}
async function exercise(browser){
  const a=await setup(browser,undefined,true),b=await setup(browser,{width:390,height:844});
  const raw=['Pact1-request',require('node:crypto').randomBytes(28).toString('hex'),Buffer.from('签名恢复测试.exe').toString('base64')].join('|');
  await openMock(a,raw);await b.goto(pageUrl);
  await screenshot(b,'mobile-bind');
  // Both commands commit on the server, then the HTTP response disappears.
  // Reconnect must recover the same pending/accepted binding automatically.
  const lost=[];
  for(const action of ['claim','confirm']){
    await b.context().route('**/v2/'+action,async route=>{
      const response=await route.fetch();
      if(response.ok())lost.push(action);
      await route.abort();
    },{times:1});
  }
  await bind(a,b,true);
  await connect(b);
  assert.deepEqual(lost,['claim','confirm']);
  assert.equal(await b.isVisible('#networkProblem'),false);
  assert.equal(await b.isVisible('#pairNote.err'),false);
  console.log('PASS restored pairing after lost claim and confirmation responses');
  const aId=await a.textContent('#deviceId'),bId=await b.textContent('#deviceId');
  assert.notEqual(aId,bId);
  await screenshot(a,'owner-bound');
  const untouched=await a.evaluate(async()=>{
    const {device,data}=await PactDevice.load(null),contact=Object.values(data.contacts)[0];
    let errors=0;
    for(const value of [{type:'request',raw:'Pact1-key|bad'},{type:'deny',ref:'a'.repeat(32),extra:'secret'}]){
      try{await device.seal(contact,value);}catch{errors++;}
    }
    return errors;
  });
  assert.equal(untouched,2);
  await b.close();
  await send(a);
  await a.waitForFunction(()=>document.querySelector('#ownerTitle').textContent.includes('等待「'));
  const b2=observe(await b.context().newPage());
  await b2.goto(pageUrl);await connect(b2);
  assert.equal(await b2.textContent('#deviceId'),bId);
  await b2.waitForSelector('#inbox');
  await screenshot(b2,'mobile-request');
  const {file,key}=await downloadKey(b2);
  assert.ok(await a.isVisible('#withdraw'),'download alone cannot create a receipt');
  await a.close();
  await select(b2,file);
  await b2.waitForFunction(()=>document.querySelector('#activity').textContent.includes('已发送'));
  const a2=observe(await a.context().newPage());
  await a2.goto(pageUrl);await a2.evaluate(req=>window.PactPairing.open(req),raw);
  await delivered(a2,b2);
  assert.equal(await a2.textContent('#deviceId'),aId);
  const received=await a2.evaluate(()=>window.nativeReplies);
  assert.equal(received.length,1);await wire.verifyReply(wire.request(raw),received[0].raw);
  const unlock='Pact1-unlock|'+key.header;
  await a2.evaluate(req=>window.PactPairing.open(req),unlock);
  await send(a2,b2);
  await b2.getByRole('button',{name:'拒绝',exact:true}).click();
  await b2.click('#agree');
  await a2.waitForFunction(()=>document.querySelector('#ownerTitle').textContent.includes('已拒绝'));
  assert.equal(await a2.evaluate(()=>window.nativeReplies.length),1);
  await send(a2,b2);
  const wrong=await wire.generate(wire.request(raw));
  await select(b2,{name:'wrong.pkey',mimeType:'application/octet-stream',buffer:Buffer.from(wrong.raw)},null);
  await b2.waitForSelector('#pairNote.err');
  await select(b2,file,false);
  assert.equal(await b2.isVisible('#inbox'),true);
  // Drop the successful HTTP response once. A new session must re-send the
  // exact same sealed envelope, and the native owner must see one reply.
  let dropped=false;
  await b2.context().route('**/v2/send',async route=>{
    if(!dropped){dropped=true;await route.fetch();await route.abort();return;}
    await route.continue();
  });
  await select(b2,file);
  await b2.waitForSelector('#networkProblem');
  await b2.reload();await connect(b2);
  await delivered(a2,b2);
  await b2.waitForFunction(()=>!document.querySelector('#activity').textContent.includes('等待发送'));
  const responses=await a2.evaluate(()=>window.nativeReplies);
  assert.equal(responses.length,2);
  await wire.verifyReply(wire.request(unlock),responses[1].raw);
  assert.ok(dropped&&new Set(sent.map(m=>m.id)).size<sent.length);
  assert.ok(sent.every(m=>!JSON.stringify(m).includes(key.id)&&!JSON.stringify(m).includes(key.raw.split('|').at(-1))));
  console.log('PASS QR, two-sided fingerprint, durable restart on both sides, denial, wrong key and idempotent signed approval');
  await a2.evaluate(()=>window.PactPairing.open(null));
  const c=await setup(browser);await c.goto(pageUrl);
  await bind(a2,c);
  await a2.waitForFunction(()=>document.querySelectorAll('#contactList .entry').length===2);
  await a2.evaluate(req=>window.PactPairing.open(req),unlock);
  assert.equal(await a2.locator('#friendSelect option').count(),1,'only the original custodian is eligible');
  // One full inbox must not block delivery to a different friend.
  const peers=await a2.evaluate(async()=>Object.values((await PactDevice.load(null)).data.contacts).map(c=>c.id));
  const fake=i=>['Pact1-request',String(i).repeat(56),Buffer.from('合成测试 '+i).toString('base64')].join('|');
  const full=async route=>{
    if(route.request().postDataJSON().link===peers[0]){
      await route.fulfill({status:409,contentType:'application/json',body:'{"detail":"mailbox_full"}'});
    }else await route.continue();
  };
  await a2.context().route('**/v2/send',full);
  for(const i of [0,1]){
    await a2.evaluate(req=>window.PactPairing.open(req),fake(i+1));
    assert.equal(await a2.inputValue('#friendSelect'),'','select a recipient explicitly');
    await a2.selectOption('#friendSelect',peers[i]);
    await send(a2);
    if(!i)await a2.waitForFunction(()=>document.querySelector('#networkProblem').textContent.includes('收件箱已满'));
  }
  await c.waitForSelector('#inbox .primary');
  assert.match(await c.textContent('#inbox'),/合成测试 2/);
  assert.equal(await b2.isVisible('#inbox'),false);
  await a2.context().unroute('**/v2/send',full);
  await a2.evaluate(()=>window.dispatchEvent(new Event('online')));
  await b2.waitForSelector('#inbox .primary');
  assert.match(await b2.textContent('#inbox'),/合成测试 1/);
  console.log('PASS queued per-recipient retry without blocking another device');
  await c.getByRole('button',{name:'备注',exact:true}).click();
  await c.fill('#newAlias','临时设备');await c.click('#saveAlias');
  await c.waitForSelector('#edit',{state:'hidden'});
  await c.reload();await connect(c);
  assert.match(await c.textContent('#contactList'),/临时设备/);
  await c.getByRole('button',{name:'解绑',exact:true}).click();await c.click('#agree');
  await a2.waitForFunction(()=>document.querySelectorAll('#contactList .entry').length===1);
  await b2.getByRole('button',{name:'解绑',exact:true}).click();await b2.click('#agree');
  await b2.waitForSelector('#contacts',{state:'hidden'});
  await a2.waitForFunction(()=>document.querySelectorAll('#contactList .entry').length===0);
  console.log('PASS device list, persistent rename, original custodian pin and unbinding');
}
async function interop(browser,exe){
  const trial=process.argv.includes('--trial'),fixtures=process.argv.includes('--fixtures');
  const notify=process.argv.includes('--notify');
  const child=spawn(exe,trial?(notify?['--trial','--notify']:['--trial']):fixtures?['--fixtures']:[],{stdio:['pipe','pipe','inherit']});
  const lines=createInterface({input:child.stdout})[Symbol.asyncIterator]();
  const ended=once(child,'exit');
  try{
    const b=await setup(browser,undefined,notify);await b.goto(pageUrl);
    const a=await setup(browser);
    async function next(){
      const {value}=await lines.next();
      assert.match(value,/^http:\/\/127\.0\.0\.1:\d+\/[0-9a-f]{32}\/$/);
      await a.goto(value);
    }
    await next();
    const code=await bind(a,b),id=await a.textContent('#deviceId');
    await send(a,b);
    const {file}=await downloadKey(b);
    await select(b,file);await delivered(a,b);
    child.stdin.write('next '+code+'\n');
    if(notify){
      await a.goto('about:blank');
      assert.equal((await lines.next()).value,'watching');
      assert.equal((await lines.next()).value,'ready');
      const offer='Pact1-request|'+require('node:crypto').randomBytes(28).toString('hex')+'|'+Buffer.from('提醒测试').toString('base64');
      await b.evaluate(raw=>window.PactPairing.open(raw),offer);
      await send(b);
    }
    await next();await connect(a);
    if(notify){
      await a.waitForSelector('#inbox .primary');
      await a.getByRole('button',{name:'拒绝',exact:true}).click();await a.click('#agree');
      await b.waitForFunction(()=>document.querySelector('#ownerTitle').textContent.includes('已拒绝'));
      await b.evaluate(()=>window.PactPairing.open(null));
    }
    assert.equal(await a.textContent('#deviceId'),id);
    await a.waitForSelector('#contacts');
    await send(a,b);await select(b,file);await delivered(a,b);
    child.stdin.write('done bound\n');
    assert.equal((await ended)[0],0,'native fixture result');
    await b.getByRole('button',{name:'解绑',exact:true}).click();await b.click('#agree');
    await b.waitForSelector('#contacts',{state:'hidden'});
    console.log('PASS Windows CNG, persistent device across random ports and two signed replies');
  }finally{child.kill();}
}
async function main(){
  await service();
  const browser=await chromium.launch({...opts,headless:true});
  try{
    const exe=process.argv.slice(2).find(x=>x.toLowerCase().endsWith('.exe'));
    if(exe)await interop(browser,exe);
    else await exercise(browser);
    assert.deepEqual(errors,[]);
  }catch(e){
    for(const c of browser.contexts())for(const p of c.pages()){
      const status=await p.evaluate(()=>['pairState','pairTitle','ownerTitle','networkProblem','pairNote'].map(id=>document.getElementById(id)?.textContent)).catch(()=>[]);
      console.error('Device status',status);
    }
    console.error('Page errors',errors);throw e;
  }finally{await browser.close();}
}
module.exports={openMock,observe,setup,bind,delivered,send,select,downloadKey,errors,screenshot,connect,service};
if(require.main===module)main().catch(e=>{console.error(e);process.exitCode=1;});
