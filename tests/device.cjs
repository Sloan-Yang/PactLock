'use strict';
// Test device encryption, pin checks and crash-safe profile updates without a server.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const wire=require('../android/ui/protocol');
const pageUrl=pathToFileURL(require('./local-client.cjs')).href;
const opts=process.env.PACT_BROWSER?{executablePath:process.env.PACT_BROWSER}:process.platform==='win32'?{channel:'chrome'}:{};

(async()=>{
  const browser=await chromium.launch(opts);
  async function profile(){
    const ctx=await browser.newContext({offline:true});
    const p=await ctx.newPage();
    await p.goto(pageUrl);
    await p.waitForFunction(()=>document.querySelector('#deviceId').textContent.length>0);
    const info=await p.evaluate(async()=>{
      const {device}=await PactDevice.load(null);
      const {id,signing,agreement}=device;
      const states=await new Promise(resolve=>{
        const req=indexedDB.open('PactLockDevices');
        req.onsuccess=()=>{
          const get=req.result.transaction('vault').objectStore('vault').get('main');
          get.onsuccess=()=>resolve([get.result.key.extractable,get.result.dh.extractable]);
        };
      });
      if(states.some(Boolean))throw Error('Private keys are exportable');
      return {id,signing,agreement};
    });
    return {p,info};
  }
  try{
    const [a,b,c]=await Promise.all([profile(),profile(),profile()]);
    assert.notEqual(a.info.id,b.info.id);
    const pair={id:'19c4'.repeat(8),owner:a.info.id,guest:b.info.id,invitation:'ab'.repeat(32),
      active:true,deadline:Math.floor(Date.now()/1000)+200};
    const prove=d=>d.p.evaluate(async p=>(await PactDevice.load(null)).device.proof(p),pair);
    [pair.owner_proof,pair.guest_proof]=await Promise.all([prove(a),prove(b)]);
    const row=(d,other)=>d.p.evaluate(async ([link,peer])=>(await PactDevice.load(null)).device.inspect({
      ...link,signing:peer.signing,agreement:peer.agreement}),[pair,other.info]);
    const ab=await row(a,b),ba=await row(b,a);
    assert.equal(ab.fingerprint,ba.fingerprint);
    await assert.rejects(row(a,c));
    pair.guest_proof=pair.owner_proof;await assert.rejects(row(a,b));
    const raw='Pact1-request|'+'1'.repeat(56)+'|'+Buffer.from('本地授权测试').toString('base64');
    const key=await wire.generate(wire.request(raw));
    const states=await a.p.evaluate(async({raw,header})=>{
      const mailbox=Object.create(PactMailbox.prototype);
      const requests={
        old:{raw,state:'queued'},waiting:{raw,state:'waiting'},
        live:{raw:raw.replace('1'.repeat(56),'2'.repeat(56)),state:'queued'},
        trial:{raw:'Pact1-request|'+'3'.repeat(56)+'|'+PactWire.b64(new TextEncoder().encode('PactLock 配对测试')),state:'queued'},
        permit:{raw:'Pact1-unlock|'+header,state:'queued'},approved:{raw,state:'accepted'}
      };
      for(const [id,entry] of Object.entries(requests))entry.id=id;
      const outbox=['old','live','trial','permit','friendReply'].map(id=>({id}));
      mailbox.data={sent:requests,outbox};
      let writes=0;
      mailbox.write=async()=>{writes++;};mailbox.paint=()=>{};
      await mailbox.keepDrafts(['2'.repeat(56)]);
      await mailbox.keepDrafts(['2'.repeat(56)]);
      return {states:Object.values(mailbox.data.sent).map(item=>item.state),
        queued:mailbox.data.outbox.map(x=>x.id),writes};
    },{raw,header:key.header});
    assert.deepEqual(states,{states:['withdrawn','withdrawn','queued','queued','queued','accepted'],
      queued:['live','trial','permit','friendReply'],writes:1});
    console.log('PASS superseded custody is withdrawn without touching unlocks, trials, friend replies or current drafts');
    const seal=payload=>a.p.evaluate(async ([contact,data])=>(await PactDevice.load(null)).device.seal(contact,data),[ab,payload]);
    await assert.rejects(seal({type:'request',raw:key.raw}));
    await assert.rejects(seal({type:'response',ref:'b'.repeat(32),raw:key.raw}));
    for(const type of ['locked','grant','released']){
      await assert.rejects(seal({type,raw:key.raw}));
      await assert.rejects(seal({type,raw}));
    }
    const locked='Pact1-unlock|'+key.header;
    const grant=await wire.reply(wire.request(locked),key);
    await assert.rejects(seal({type:'grant',raw:grant,key:key.raw}));
    const invalid=await wire.generate(wire.request(raw));
    const mismatch=(await wire.sign(invalid,'release')).raw;
    const checks=await a.p.evaluate(async({ab,key,locked,grant,mismatch})=>{
      const mailbox=Object.create(PactMailbox.prototype);
      const req=PactWire.request(locked),id=req.id;
      const s={managed:{},grants:{},announced:{},custody:{[id]:{peer:ab.peer,pub:req.pub}}};
      const give=(raw=grant,contact=ab)=>mailbox.direct(s,contact,{type:'grant',raw});
      const result=[];
      await give();result.push(!s.grants[id]);
      s.announced[id]={link:ab.id,peer:ab.peer,raw:locked,phase:'locked'};
      await give(grant,{...ab,peer:'0'.repeat(64)});
      await give(grant,{...ab,id:'0'.repeat(32)});
      result.push(!s.grants[id]);
      try{await give(mismatch);result.push(false);}catch{result.push(!s.grants[id]);}
      await give();result.push(s.grants[id]?.raw===grant);
      result.push(await give()===undefined);
      s.announced[id].phase='released';delete s.grants[id];
      await give();result.push(!s.grants[id]);
      await mailbox.direct(s,ab,{type:'locked',raw:locked});
      const item=Object.values(s.managed)[0];
      result.push(!item.hasKey&&item.phase==='locked');
      const vault=await PactDevice.load(null);
      await vault.keeper.remember(ab,PactWire.parse(key));
      result.push((await vault.keeper.read(ab,id))?.raw===key);
      result.push(!await vault.keeper.read({...ab,peer:'0'.repeat(64)},id));
      return result;
    },{ab,key:key.raw,locked,grant,mismatch});
    assert.deepEqual(checks,Array(9).fill(true));
    console.log('PASS direct release pin, phase, signed key, replay and separate custodian vault checks');
    const p=await seal({type:'request',raw}),q=await seal({type:'request',raw});
    assert.notEqual(p.id,q.id);assert.notEqual(p.ephemeral,q.ephemeral);assert.notEqual(p.box,q.box);
    assert.ok(!JSON.stringify(p).includes(raw));
    const open=(d,packet,contact=ba)=>d.p.evaluate(async ([contact,row])=>
      (await PactDevice.load(null)).device.open(contact,row),[contact,{sender:a.info.id,packet}]);
    assert.deepEqual(await open(b,p),{type:'request',raw});
    const ref='f'.repeat(32),ready={type:'unlock-ready',raw:locked,ref};
    for(const type of ['unlock-ready','unlock-watch']){
      const data={...ready,type};
      assert.deepEqual(await open(b,await seal(data)),data);
      for(const bad of [{...data,ref:'no'},{...data,raw:grant},{...data,key:key.raw},{...data,raw}])
        await assert.rejects(seal(bad));
    }
    const receipts=await b.p.evaluate(async({contact,packets,from,locked,ref})=>{
      const mailbox=Object.create(PactMailbox.prototype);
      mailbox.device=(await PactDevice.load(null)).device;
      const id=PactWire.request(locked).id,slot=contact.peer+'/'+id;
      const item={link:contact.id,peer:contact.peer,raw:locked,packet:ref,phase:'sent'};
      const s={managed:{[slot]:item},contacts:{[contact.id]:contact},incoming:{},outbox:[]};
      const results=[];
      for(const packet of packets){
        await mailbox.receive(s,{sender:from,packet});
        const x=s.managed[slot];results.push([x.phase,!!x.ready]);
      }
      return results;
    },{contact:ba,from:a.info.id,locked,ref,packets:[
      await seal({...ready,ref:'b'.repeat(32)}),await seal(ready),await seal(ready),
      await seal({type:'locked',raw:locked}),await seal({type:'released',raw:locked}),await seal(ready)
    ]});
    assert.deepEqual(receipts,[['sent',false],['sent',true],['sent',true],['sent',true],['released',false],['released',false]]);
    console.log('PASS a delivery receipt is scoped to the current grant, cannot release, and cannot undo completion');
    const ticket='PactWD2|'+'aB'.repeat(28)+'|5c1d6692-7009-4fab-8e7e-4c7ca2179234|'+'D'.repeat(64);
    const ask={type:'wdac-request',raw:ticket,serial:2};
    const guard={...ask,type:'wdac-guard',part:0,count:2,digest:'1'.repeat(64),text:'X'.repeat(4800)};
    const recoveryAsk={type:'wdac-recovery-request',policy:'1'.repeat(64),raw:grant,serial:Math.floor(Date.now()/1000)};
    for(const data of [ask,guard,recoveryAsk,...['review','declined','saved','windows'].map(status=>({...ask,type:'wdac-status',status}))]){
      const packet=await seal(data);
      assert.deepEqual(await open(b,packet),data);
      assert.ok(!JSON.stringify(packet).includes(ticket));
      assert.ok(!JSON.stringify(packet).includes(grant));
      await assert.rejects(open(c,packet));
    }
    for(const bad of [{...ask,serial:0},{...ask,serial:2147483648},{...ask,serial:1.5},{...ask,key:key.raw},
      {...recoveryAsk,serial:0},{...recoveryAsk,raw:key.raw},{...recoveryAsk,policy:''},{...recoveryAsk,key:key.raw},
      {...ask,type:'wdac-status',status:'granted'},{...ask,raw:grant},{...ask,raw:ticket.toLowerCase()},
      {...guard,count:111},{...guard,part:2},{...guard,text:'short'},{...guard,count:1,text:'PactRestore2\nabc'},
      {...guard,count:1,text:key.raw},{...guard,count:1,text:'a|recovery|b'},{...guard,count:1,text:'XX\n'}]){
      await assert.rejects(seal(bad));
    }
    console.log('PASS paired policy grammar, bounded encrypted guards and separate recovery messages');
    await assert.rejects(open(c,p));
    for(const field of ['id','iv','ephemeral','signature','box']){
      await assert.rejects(open(b,{...p,[field]:q[field]}));
    }
    await assert.rejects(open(b,{...p,expires:1}));
    await assert.rejects(open(b,{...p,link:'ab'.repeat(16)}));
    await assert.rejects(open(b,p,{...ba,signing:c.info.signing}));
    await assert.rejects(open(b,p,{...ba,active:false}));
    assert.ok(await b.p.evaluate(async()=>{
      const first=await PactDevice.load(null),stale=await PactDevice.load(null);
      await first.save({...first.data,flag:'commit'});
      try{await stale.save({...stale.data,flag:'lost'});}catch(e){
        return e.stale&&(await PactDevice.load(null)).data.flag==='commit';
      }
      return false;
    }));
    console.log('PASS non-exportable device keys, proof pinning, envelope tamper rejection, no private wire messages and revision checks');
  }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
