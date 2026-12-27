'use strict';
// Run in an isolated copy of the repository with server/tests/with_service.py.
// No browser user profiles, external relay, real locks or real keys are used.
const path=require('node:path');
const fs=require('node:fs');
const assert=require('node:assert/strict');
const {randomBytes}=require('node:crypto');
const {chromium}=require('playwright');
assert.ok(!process.argv.includes('--public'),'Run the fallback test against the isolated service');
const wire=require('../android/ui/protocol');
const {setup,service,openMock,observe,bind,send,downloadKey,select,delivered,errors}=require('./pairing.cjs');

// Complete a stale poll after the WebView has already delivered 'offline'.
async function stalePoll(){
  const navigator={onLine:true};
  const Mailbox=require('node:vm').runInNewContext(
    fs.readFileSync(path.join(__dirname,'../android/ui/network.js'),'utf8')+'\nPactMailbox',
    {navigator,setTimeout,clearTimeout,window:{addEventListener(){}}});
  class TestMailbox extends Mailbox {
    async initialize(){this.data={enabled:true,ack:[],outbox:[]};}
    run(work){return work();}
    async check(){}
    async sync(){navigator.onLine=false;this.offline();}
    async flush(){this.unexpectedFlush=true;}
  }
  const box=new TestMailbox(()=>{});
  box.wake();
  await new Promise(resolve=>setTimeout(resolve,25));
  assert.equal(box.connection,'等待联网');
  assert.equal(box.unexpectedFlush,undefined);
  assert.match(box.problem,/当前离线/);
}

async function verifyFallback(browser){
  const a=await setup(browser,{width:800,height:850},true);
  const b=await setup(browser,{width:800,height:890});
  const raw=['Pact1-request',randomBytes(28).toString('hex'),Buffer.from('PactLock 配对测试').toString('base64')].join('|');
  const url=require('node:url').pathToFileURL(require('./local-client.cjs')).href;
  await openMock(a,raw);
  await b.goto(url);
  await bind(a,b,false);
  console.log('通过　一次性码配对与双向指纹确认');

  let block=true,restored=0;
  const blocked=new Set();
  async function limit(context){
    await context.routeWebSocket('**/v2/events',async socket=>{
      if(block){
        blocked.add(context);
        await socket.close({code:1001,reason:'isolated test'});
      }else{
        restored++;
        socket.connectToServer();
      }
    });
  }
  async function waitForPolling(page){
    await page.waitForFunction(()=>document.querySelector('#pairState').textContent==='定时同步');
    await expectBlocked(page.context());
  }
  async function expectBlocked(context){
    for(let i=0;i<80&&!blocked.has(context);i++)await new Promise(resolve=>setTimeout(resolve,50));
    assert.ok(blocked.has(context),'expected this profile to lose its websocket');
  }

  await limit(b.context());await b.reload();await waitForPolling(b);
  await send(a);
  await b.waitForSelector('#inbox .primary',{timeout:55000});
  console.log('通过　保管端无法建立 WebSocket 时自动收取委托');

  const {file,key}=await downloadKey(b);
  const secret=fs.readFileSync(file);
  await a.context().setOffline(true);
  await b.context().setOffline(true);
  await select(b,file);
  await b.waitForFunction(()=>document.querySelector('#activity').textContent.includes('等待发送'));
  await b.waitForSelector('#networkProblem');
  assert.equal(await a.evaluate(()=>window.nativeReplies.length),0);
  console.log('通过　两端离线时保管端保留待发回执，申请端没有收到许可');

  const guardian=b.context();
  await b.close();await guardian.setOffline(false);
  const b2=observe(await guardian.newPage());
  await b2.goto(url);
  await b2.waitForFunction(()=>document.querySelector('#activity').textContent.includes('已发送'));
  await a.context().setOffline(false);
  await delivered(a,b2);
  const responses=await a.evaluate(()=>window.nativeReplies);
  assert.equal(responses.length,1);
  await wire.verifyReply(wire.request(raw),responses[0].raw);
  console.log('通过　保管端退出再启动，申请端上线补收并验证一次回执');

  const unlock='Pact1-unlock|'+key.header;
  await limit(a.context());
  await a.reload();await a.evaluate(u=>window.PactPairing.open(u),unlock);
  await waitForPolling(a);
  assert.equal(blocked.size,2);
  await send(a);
  await b2.waitForSelector('#inbox .primary',{timeout:55000});
  await select(b2,{name:'test.pkey',mimeType:'application/octet-stream',buffer:secret});
  secret.fill(0);
  await a.waitForFunction(()=>document.querySelector('#pairState').textContent==='签名已验证',null,{timeout:55000});
  const result=await a.evaluate(()=>window.nativeReplies);
  assert.equal(result.length,1);
  await wire.verifyReply(wire.request(unlock),result[0].raw);
  console.log('通过　两台设备均无法建立 WebSocket 时完成解锁申请、签发与验签');

  block=false;
  await b2.waitForFunction(()=>document.querySelector('#pairState').textContent==='实时在线',null,{timeout:99000});
  assert.ok(restored>0);
  assert.equal(await a.evaluate(()=>window.nativeReplies.length),1);
  assert.deepEqual(errors,[]);
  console.log('通过　自动恢复实时连接，未检测到重复许可或明文私钥');
}

(async()=>{
  await stalePoll();\n  await service();
  const browser=await chromium.launch(process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:{});
  try{await verifyFallback(browser);}finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
