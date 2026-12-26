'use strict';
const test=require('node:test'), assert=require('node:assert/strict');
const fs=require('node:fs'), path=require('node:path');
const wire=require('../android/ui/protocol');
const label='英雄联盟 · 国服（6 个程序）', name=Buffer.from(label).toString('base64');
const id='bcd01234'.repeat(7), invite='Pact1-request|'+id+'|'+name;

test('the custodian keeps the key and returns a public receipt',async()=>{
  const request=wire.request(invite), key=await wire.generate(request);
  const saved=wire.parse(key.raw);
  assert.equal(saved.label,label);
  assert.equal(saved.ext,'pkey');
  const receipt=await wire.reply(request,saved);
  assert.ok(!receipt.includes(key.raw.split('|').at(-1)));
  assert.ok(await wire.verifyReply(request,receipt));
  const unlock=wire.request('Pact1-unlock|'+saved.header);
  const release=await wire.reply(unlock,saved);
  assert.equal(wire.parse(release).ext,'release');
  assert.ok(await wire.verifyReply(unlock,release));
  await assert.rejects(wire.verifyReply(unlock,receipt));
  await assert.rejects(wire.verifyReply(request,release));
  await assert.rejects(wire.verifyReply(request,key.raw));
  await assert.rejects(wire.generate(unlock));
  await assert.rejects(wire.reply(unlock,await wire.generate(request)));
});
test('signature, record, target and message type must match',async()=>{
  const request=wire.request(invite), key=await wire.generate(request);
  const receipt=await wire.reply(request,key);
  const other=wire.request(invite.replace(id,'0'.repeat(56)));
  const renamed=wire.request(invite.replace(name,Buffer.from('Other.exe').toString('base64')));
  await assert.rejects(wire.reply(other,key));
  await assert.rejects(wire.verifyReply(other,receipt));
  await assert.rejects(wire.verifyReply(renamed,receipt));
  await assert.rejects(wire.verifyReply(request,receipt.slice(0,-6)+'AAAAAA'));
  const unlock=wire.request('Pact1-unlock|'+key.header);
  const savedReceipt=await wire.sign(key,'receipt');
  await assert.rejects(wire.verifyReply(unlock,savedReceipt.raw.replace('receipt','release')));
  assert.throws(()=>wire.request(key.raw));
  assert.throws(()=>wire.request(invite+'|'));
  assert.throws(()=>wire.request('Pact1-request|'+id+'|'+Buffer.from('../demo.exe').toString('base64')));
  assert.throws(()=>wire.request(invite.padEnd(3000,'a')));
});
test('a paired custodian only forwards a matching, signed recovery pair',async()=>{
  // Synthetic payloads. Windows validates the actual signed policies separately.
  const key=await wire.generate(wire.request(invite));
  const req=wire.request('Pact1-unlock|'+key.header);
  const privateKey=await crypto.subtle.importKey('jwk',key.jwk,{name:'ECDSA',namedCurve:'P-256'},false,['sign']);
  const header=['PactWD2',id,crypto.randomUUID(),...['A','B','C','D'].map(c=>c.repeat(64))];
  const pairHash='E'.repeat(64);
  const policy=await wire.digest([...header,pairHash].join('|'));
  async function bundle(kind,hash=pairHash){
    const data=[...header,kind,'QUJD','REVG',hash].join('|');
    const signature=await crypto.subtle.sign({name:'ECDSA',hash:'SHA-256'},privateKey,Buffer.from(data));
    return data+'|'+wire.b64(signature);
  }
  const recovery=await bundle('recovery'),lock=await bundle('lock');
  const archive=['PactRestore2',recovery,lock].join('\n');
  assert.equal(await wire.verifyRecovery(req,policy,archive),await wire.digest(archive));
  for(const contents of [archive.replace('QUJD','QUJE'),archive.replace(lock,recovery),
    archive.replace(lock,await bundle('lock','F'.repeat(64))),archive+'\n']){
    await assert.rejects(wire.verifyRecovery(req,policy,contents));
  }
  await assert.rejects(wire.verifyRecovery(req,'0'.repeat(64),archive));
  await assert.rejects(wire.verifyRecovery({...req,label:'Other.exe'},policy,archive));
  const other=await wire.generate(wire.request(invite));
  await assert.rejects(wire.verifyRecovery(wire.request('Pact1-unlock|'+other.header),policy,archive));
  // A desktop's embedded page must leave these envelopes unacknowledged
  // for its own native worker. A standalone keeper can answer from the
  // existing archive only after verifying the exact release.
  const device={native:true,now:()=>123,validId:()=>true};
  const Mailbox=require('node:vm').runInNewContext(
    fs.readFileSync(path.resolve(__dirname,'../android/ui/network.js'),'utf8')+'\nPactMailbox',
    {PactWire:wire,PactDevice:device});
  const mailbox=Object.create(Mailbox.prototype);
  const contact={active:true,id:'link',peer:'peer'},row={packet:{link:contact.id,id:'msg',expires:456}};
  const item={link:contact.id,peer:contact.peer,raw:'Pact1-unlock|'+key.header,policy,phase:'locked'};
  const state={enabled:true,contacts:{link:contact},managed:{['peer/'+id]:item},outbox:[],
    seen:{},ack:[],incoming:{},sent:{}};
  const proof=await wire.reply(req,key);
  let reads=0;
  const ask={type:'wdac-recovery-request',raw:proof,policy,serial:123};
  mailbox.device={open:async()=>ask,seal:async(c,data)=>({id:'answer',expires:456,data})};
  mailbox.keeper={recovery:async()=>{reads++;return archive;}};
  mailbox.call=async()=>({links:[],messages:[row]});
  mailbox.data=state;
  mailbox.update=async fn=>fn(state);
  mailbox.bindings=async()=>{};
  await mailbox.sync();
  assert.deepEqual(state.ack,[]);
  assert.deepEqual(state.seen,{});
  assert.equal(reads,0);
  device.native=false;
  ask.raw=await wire.reply(wire.request('Pact1-unlock|'+other.header),other);
  await assert.rejects(mailbox.receive(state,row));
  assert.equal(reads,0);
  ask.raw=proof;
  await mailbox.receive(state,row);
  assert.equal(item.phase,'queued');
  assert.equal(state.outbox.map(p=>p.data.text).join(''),archive);
  assert.equal(state.outbox[0].data.raw,proof);
  item.phase='sent';
  await mailbox.receive(state,row);
  assert.equal(reads,1);
});
test('only the Android WebView bundle contains the offline keeper interface',()=>{
  const html=fs.readFileSync(path.resolve(__dirname,'../android/app/src/main/assets/keeper.html'),'utf8');
  assert.equal(html.split('<meta name="pact-request" content="">').length,2);
  assert.doesNotMatch(html,/<script[^>]+src=|<link[^>]+href=/i);
  assert.ok(html.includes('class PactMailbox'));
  assert.ok(html.includes('Copyright (c) 2009 Kazuhiko Arase'));
  assert.match(html,/location\.origin==='https:\/\/pactlock\.invalid'/);
  assert.match(html,/typeof window\.AndroidPact\?\.savePaired==='function'/);
  assert.equal(html,require('../build.js').androidAsset());
});
