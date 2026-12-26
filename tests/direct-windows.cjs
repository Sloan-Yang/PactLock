'use strict';
// Run by tests/Windows.ps1 in its own PactInterop-* directory. Both
// directions use the real v2 service and the native background inbox.
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const {once}=require('node:events');
const assert=require('node:assert/strict');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
const {service,setup,bind,send,delivered,errors,connect,openMock,screenshot}=require('./pairing.cjs');
const wire=require('../android/ui/protocol');
const pageUrl=pathToFileURL(require('./local-client.cjs')).href;
const exe=process.argv[2],opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:{channel:'chrome'};

async function fixture(mode,run){
  const child=spawn(exe,['--direct-'+mode],{stdio:['pipe','pipe','inherit']});
  const lines=createInterface({input:child.stdout})[Symbol.asyncIterator]();
  const ended=once(child,'exit');
  const line=async()=>{
    const {value}=await lines.next();
    assert.ok(value,'Windows fixture terminated unexpectedly');
    return value;
  };
  const navigate=async page=>{
    const url=await line();
    assert.match(url,/^http:\/\/127\.0\.0\.1:\d+\/[0-9a-f]{32}\/$/);
    await page.goto(url);
  };
  try{
    await run(navigate,line,value=>child.stdin.write(value+'\n'));
    child.stdin.write('done\n');
    assert.equal((await ended)[0],0);
  }finally{child.kill();}
}
async function client(browser,mode){
  await fixture(mode,async(navigate,line,write)=>{
    const a=await setup(browser),b=await setup(browser,{width:390,height:840});
    await b.goto(pageUrl);await navigate(a);
    const code=await bind(a,b);
    await send(a,b);
    await b.getByRole('button',{name:'直接保管',exact:true}).click();
    await delivered(a,b);
    await a.close();
    assert.equal(await b.isVisible('#managedRows .primary'),false);
    write('next '+code);
    assert.equal(await line(),'locked');
    const give=b.getByRole('button',{name:'给朋友解锁',exact:true});
    await give.waitFor({timeout:24000});
    await b.reload();await connect(b);
    if(mode==='request'){
      const approve=b.getByRole('button',{name:'同意解锁',exact:true});
      await approve.waitFor({timeout:24000});
      await approve.click();
    }else await give.click();
    assert.equal(await line(),'pending');
    const ready=b.locator('#managedRows [data-phase="ready"]');
    await ready.waitFor({timeout:24000});
    assert.match(await ready.innerText(),/等待对方在 Windows 上确认解锁/);
    assert.equal(await b.getByText(/对方已解锁/).count(),0);
    await b.reload();await connect(b);await ready.waitFor();
    assert.equal(await give.count(),0);
    assert.equal(await b.getByRole('button',{name:'同意解锁',exact:true}).count(),0);
    if(mode==='request')await screenshot(b,'mobile-waiting-windows');
    write('confirm');
    assert.equal(await line(),'restored');
    await b.getByText(/对方已解锁/).waitFor({timeout:24000});
    assert.doesNotMatch(await b.locator('#pairNote').textContent(),/等待|已签发解锁许可/);
    await b.close();
  });
  console.log('PASS WebCrypto guardian → Windows tray ('+mode+')');
}
async function guardian(browser){
  await fixture('guardian',async(navigate,line,write)=>{
    const a=await setup(browser,undefined,true),b=await setup(browser);
    const id=require('node:crypto').randomBytes(28).toString('hex');
    const name=Buffer.from('Test.app').toString('base64');
    const initial='Pact1-request|'+id+'|'+name;
    await openMock(a,initial);await navigate(b);
    await bind(a,b);await send(a,b);
    await b.getByRole('button',{name:'直接保管',exact:true}).click();
    await delivered(a,b);
    const receipt=await a.evaluate(()=>window.nativeReplies[0].raw);
    await wire.verifyReply(wire.request(initial),receipt);
    const lockedRaw='Pact1-unlock|'+[id,name,receipt.split('|')[2]].join('|');
    await b.goto('about:blank');write('saved');
    assert.equal(await line(),'closed');
    await a.evaluate(async item=>{
      window.PactPairing.open(null);
      await window.PactPairing.reportLocks([item]);
    },{id,lockedRaw});
    await navigate(b);await connect(b);
    await b.getByRole('button',{name:'给朋友解锁',exact:true}).click();
    await a.waitForFunction(()=>window.PactPairing.pendingGrants().length===1,null,{timeout:24000});
    const grant=await a.evaluate(()=>window.PactPairing.pendingGrants()[0].raw);
    await wire.verifyReply(wire.request(lockedRaw),grant);
    await a.evaluate(id=>window.PactPairing.released(id),id);
    await b.getByText(/对方已解锁/).waitFor({timeout:24000});
    assert.doesNotMatch(await b.locator('#pairNote').textContent(),/等待|已签发解锁许可/);
    await b.close();await a.close();
  });
  console.log('PASS Windows DPAPI guardian → WebCrypto owner');
}
async function both(browser){
  await fixture('owner',async(openOwner,ownerStatus,ownerCommand)=>{
    await fixture('guardian',async(openGuardian,guardianStatus,guardianCommand)=>{
      const a=await setup(browser),b=await setup(browser);
      await openOwner(a);await openGuardian(b);
      const code=await bind(a,b);
      await send(a,b);
      await b.getByRole('button',{name:'直接保管',exact:true}).click();
      await delivered(a,b);
      await a.close();await b.goto('about:blank');
      guardianCommand('saved');
      assert.equal(await guardianStatus(),'closed');
      ownerCommand('next '+code);
      assert.equal(await ownerStatus(),'locked');
      await openGuardian(b);await connect(b);
      await b.getByRole('button',{name:'给朋友解锁',exact:true}).click();
      assert.equal(await ownerStatus(),'pending');
      assert.equal(await b.getByText(/对方已解锁/).count(),0);
      ownerCommand('confirm');
      assert.equal(await ownerStatus(),'restored');
      await b.getByText(/对方已解锁/).waitFor({timeout:24000});
      await b.close();
    });
  });
  console.log('PASS two independent Windows tray workers retained custody with both browser pages closed');
}
async function policy(browser){
  await fixture('policy',async(openOwner,ownerStatus,ownerCommand)=>{
    await fixture('policy-keeper',async(openKeeper,keeperStatus,keeperCommand)=>{
      const a=await setup(browser),b=await setup(browser);
      await openOwner(a);await openKeeper(b);
      const code=await bind(a,b);
      await send(a,b);await b.getByRole('button',{name:'直接保管',exact:true}).click();
      await delivered(a,b);await a.close();
      ownerCommand('next '+code);
      assert.equal(await ownerStatus(),'sent');
      // Give the web UI a chance to sync FIRST. It must leave the native
      // request untouched, including across a page reload.
      await b.reload();await connect(b);await b.evaluate(()=>window.dispatchEvent(new Event('online')));
      await b.waitForFunction(()=>document.getElementById('pairState').textContent==='实时在线');
      keeperCommand('sync');
      assert.equal(await keeperStatus(),'review');
      assert.equal(await ownerStatus(),'review');
      await b.getByText(/已收到签名请求/).waitFor({timeout:20000});
      assert.doesNotMatch(await b.locator('body').innerText(),/PactWD2\||Pact1-key\||PactRestore2/);
      await b.close();
      keeperCommand('decline');
      assert.equal(await ownerStatus(),'declined');
      ownerCommand('retry');
      assert.equal(await keeperStatus(),'review');
      assert.equal(await ownerStatus(),'review');
    });
  });
  console.log('PASS signed policy request, browser/native arbitration, decline and retry with both browsers closed');
  await fixture('policy-web',async(open,status,write)=>{
    const a=await setup(browser),b=await setup(browser);
    await open(a);await b.goto(pageUrl);
    const code=await bind(a,b);
    await send(a,b);await b.getByRole('button',{name:'直接保管',exact:true}).click();
    await delivered(a,b);await a.close();write('next '+code);
    assert.equal(await status(),'windows');
    await b.getByText(/此设备不能签发 WDAC/).waitFor({timeout:14000});
    await b.close();
  });
  console.log('PASS unsupported web keeper explicitly reports Windows signing requirement');
}
(async()=>{
  await service();
  const browser=await chromium.launch(opts);
  try{
    await client(browser,'owner');
    await client(browser,'request');
    await client(browser,'running');
    await guardian(browser);
    await both(browser);
    await policy(browser);
    assert.deepEqual(errors,[]);
  }catch(error){
    for(const c of browser.contexts())for(const page of c.pages())
      console.error('Test status',await page.evaluate(()=>['pairState','networkProblem','pairNote','managedRows'].map(id=>document.getElementById(id)?.textContent)).catch(()=>[]));
    throw error;
  }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
