'use strict';
// Run via server/tests/with_service.py. This exercises the real protocol,
// device vault, mailbox, UI and two independent profiles. Native verifier
// and foreground protection are checked separately on the emulator.
const {chromium}=require('playwright');
const {setup,bind,service,errors,connect,screenshot}=require('./pairing.cjs');
const {pathToFileURL}=require('node:url');
const assert=require('node:assert/strict');
const url=pathToFileURL(require('./local-client.cjs')).href;
const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:{};
const button=(p,name)=>p.getByRole('button',{name,exact:true});
async function exercise(){
  await service();
  const browser=await chromium.launch(opts);
  try{
    const owner=await setup(browser,{width:360,height:732});
    const friend=await setup(browser);
    await owner.addInitScript(()=>{
      window.AndroidPact={locks(op,id,raw){
        let data=JSON.parse(localStorage.testPhone||'{"rows":[],"running":false,"usage":false,"overlay":false}');
        const r=data.rows.find(x=>x.id===id);
        const app={name:'Focus Sample',pkg:'org.pactfixture.target'};
        if(op==='state')return JSON.stringify(data);
        if(op==='apps')return JSON.stringify({apps:[app]});
        if(op==='usage'||op==='overlay')data[op]=true;
        else if(op==='draft'){
          const label='Android · '+app.name;
          data.rows.push({id:crypto.randomUUID().replaceAll('-','')+'9'.repeat(24),label,name:btoa(unescape(encodeURIComponent(label))),pkg:id,stage:'draft',present:true});
        }else if(op==='drop'&&['draft','ready'].includes(r.stage)||op==='retire'&&r.stage==='done')data.rows=[];
        else if(op==='inbox'&&r.stage==='draft'){r.pub=raw.split('|')[2];r.receipt=raw;r.stage='ready';}
        else if(op==='inbox'&&r.stage==='locked'){r.release=raw;r.stage='permitted';}
        else if(op==='lock'&&r.stage==='ready'&&data.usage&&data.overlay){r.stage='locked';data.running=true;}
        else if(op==='unlock'&&r.stage==='permitted'){r.stage='done';data.running=false;}
        else throw Error('Unexpected local operation '+op);
        localStorage.testPhone=JSON.stringify(data);
        return '{}';
      }};
    });
    await owner.goto(url);await friend.goto(url);await bind(owner,friend);
    const choose=async()=>{await owner.click('#choosePhoneApp');await owner.click('#phoneApps button');};
    const state=()=>owner.evaluate(()=>JSON.parse(localStorage.testPhone).rows[0]);
    await owner.click('#localTab');
    await choose();
    const first=(await state()).id;
    await button(owner,'取消委托').click();await owner.click('#agree');
    await owner.waitForSelector('#phoneRows .entry',{state:'hidden'});
    await choose();assert.notEqual((await state()).id,first);
    await button(owner,'邀请保管').click();await owner.click('#agree');
    await button(friend,'直接保管').click();
    const lock=button(owner,'确认锁定');
    await lock.waitFor();
    assert.equal(await lock.isDisabled(),true);
    await owner.click('#phoneUsage');await owner.click('#phoneOverlay');
    await lock.click();
    await button(friend,'给朋友解锁').waitFor();
    console.log('PASS Android owner selection, cancel, fresh delegation, verified receipt and required permissions');
    await owner.reload();await connect(owner);await owner.click('#localTab');
    await button(owner,'申请解锁').waitFor();
    for(const width of [320,360,390,530,670]){
      await owner.setViewportSize({width,height:790});
      assert.ok(await owner.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'must fit width '+width);
    }
    await owner.setViewportSize({width:390,height:844});
    await screenshot(owner,'android-local');
    await owner.setInputFiles('#phoneRelease',{name:'wrong.release',mimeType:'application/octet-stream',buffer:Buffer.from('Pact1-release|'+first+'|invalid')});
    await owner.waitForSelector('#localNote.err');assert.equal((await state()).stage,'locked');
    await button(owner,'申请解锁').click();await owner.click('#agree');
    await friend.waitForSelector('#inbox');
    await button(friend,'拒绝').click();await friend.click('#agree');
    await owner.locator('#phoneRows').getByText(/朋友已拒绝/).waitFor();
    assert.equal((await state()).stage,'locked');
    await button(friend,'给朋友解锁').click();
    await button(owner,'确认解锁').waitFor();
    assert.equal((await state()).stage,'permitted');
    assert.ok(await owner.evaluate(()=>JSON.parse(localStorage.testPhone).running));
    await owner.context().setOffline(true);
    await button(owner,'确认解锁').click();
    await owner.waitForSelector('#phoneRows .entry',{state:'hidden'});
    await owner.context().setOffline(false);
    await friend.getByText(/对方已解锁/).first().waitFor();
    assert.deepEqual(errors,[]);
    console.log('PASS Android offline release after verified grant, refusal, replay rejection, narrow screens and delivered completion');
  }finally{await browser.close();}
}
exercise().catch(e=>{console.error(e);process.exitCode=1;});
