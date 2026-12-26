'use strict';
// Exercise both directions with the production Windows transport and the
// shared mobile/Mac client protocol. Only the loopback URL is a fixture.
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const {once}=require('node:events');
const {randomBytes}=require('node:crypto');
const assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
const {setup,send,connect,errors,service}=require('./pairing.cjs');
const wire=require('../android/ui/protocol');
async function run(){
  await service();
  const browser=await chromium.launch(process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:{channel:'chrome'});
  const child=spawn(process.argv[2],['--native-client'],{stdio:['pipe','pipe','inherit']});
  const read=createInterface({input:child.stdout})[Symbol.asyncIterator]();
  const end=once(child,'exit');
  const line=async()=>{
    const {value}=await read.next();
    assert.ok(value,'Native peer terminated unexpectedly');
    return value.trim();
  };
  try{
    const page=await setup(browser,{width:390,height:840},true);
    await page.goto(pathToFileURL(require('./local-client.cjs')).href);
    await connect(page);
    const code=await line();
    assert.match(code,/^[A-HJ-NP-Z2-9]{12}$/);
    await page.fill('#joinCode',code);
    await page.click('#join');
    await page.waitForSelector('#approve');
    const mark=(await page.textContent('#fingerprint')).replaceAll(' ','');
    assert.equal(mark,await line());
    child.stdin.write(mark+'\n');
    await page.click('#approve');
    await page.waitForSelector('#contacts');
    await page.getByRole('button',{name:'直接保管',exact:true}).click();
    await page.getByRole('button',{name:'同意测试解锁',exact:true}).click();
    assert.equal(await line(),'received');
    const id=randomBytes(28).toString('hex'),label=Buffer.from('PactLock 配对测试').toString('base64');
    let raw=['Pact1-request',id,label].join('|');
    for(let i=0;i<2;i++){
      await page.evaluate(request=>window.PactPairing.open(request),raw);
      await send(page);
      await page.waitForFunction(n=>window.nativeReplies.length===n,i+1);
      const reply=await page.evaluate(()=>window.nativeReplies.at(-1).raw);
      await wire.verifyReply(wire.request(raw),reply);
      if(!i)raw=['Pact1-unlock',id,label,reply.split('|')[2]].join('|');
    }
    assert.equal(await line(),'done');
    assert.equal((await end)[0],0);
    assert.deepEqual(errors,[]);
    console.log('PASS Windows and mobile/Mac protocol, paired custody and signed release in both directions');
  }finally{
    if(child.exitCode==null)child.kill();
    await browser.close();
  }
}
run().catch(e=>{console.error(e);process.exitCode=1;});
