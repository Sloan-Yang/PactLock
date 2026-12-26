'use strict';
// Device identity (v2) is distinct from every Pact1 application key.
// Only the two public points, request signatures and sealed packets go to the API.
const PactDevice = (()=>{
  const enc=new TextEncoder(), dec=new TextDecoder('utf-8',{fatal:true});
  const ecdsa={name:'ECDSA',namedCurve:'P-256'}, ecdh={name:'ECDH',namedCurve:'P-256'};
  const algorithm={name:'ECDSA',hash:'SHA-256'};
  const alphabet='ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
  const native=typeof document!=='undefined' && location.hostname==='127.0.0.1' &&
    document.querySelector('meta[name="pact-desktop"]')?.content==='windows';
  const random=n=>crypto.getRandomValues(new Uint8Array(n));
  const hex=raw=>Array.from(new Uint8Array(raw),x=>x.toString(16).padStart(2,'0')).join('');
  const b64=raw=>PactWire.b64(raw).replaceAll('+','-').replaceAll('/','_').replace(/=+$/,'');
  const hash=async text=>hex(await crypto.subtle.digest('SHA-256',enc.encode(text)));
  const lines=(...values)=>values.join('\n');
  const digestCode=value=>hash(lines('PactLock/v2/code',value));
  const identity=(signing,agreement)=>hash(lines('PactLock/v2/device',signing,agreement));
  const binding=(link,id)=>lines('PactLock/v2/bind',link.id,link.owner,link.guest,link.invitation,id);
  const aad=(p,sender)=>lines('PactLock/v2/seal',p.link,p.id,sender,p.to,p.ephemeral,p.iv,p.expires);
  const validId=(id,n=32)=>typeof id==='string'&&id.length===n&&/^[0-9a-f]+$/.test(id);
  const now=()=>Math.floor(Date.now()/1000);
  const conflict=()=>Object.assign(Error('另一个窗口已更新本机设备，请关闭多余页面后重新打开。'),{stale:true});
  function check(ok){if(!ok)throw Error('设备或消息校验未通过。');}
  function bytes(raw,n){
    check(typeof raw==='string' && /^[a-zA-Z0-9_-]+$/.test(raw));
    const value=PactWire.un64(raw.replaceAll('-','+').replaceAll('_','/'));
    check((!n||value.length===n) && b64(value)===raw);
    return value;
  }
  function parseCode(source){
    const value=source.toUpperCase().replace(/[\s-]/g,'').replace(/^PACTLOCK:2:/,'');
    if(!/^[A-HJ-NP-Z2-9]{12}$/.test(value))throw Error('请输入新的 12 位配对码，或选择 PactLock 二维码。');
    return value;
  }
  const newCode=()=>Array.from(random(12),n=>alphabet[n&31]).join('');
  function point(key,algorithm,usage){
    const raw=bytes(key,65);
    check(raw[0]===4);
    return crypto.subtle.importKey('raw',raw,algorithm,false,usage);
  }
  async function sign(key,text){
    return b64(await crypto.subtle.sign(algorithm,key,enc.encode(text)));
  }
  async function verify(key,text,sig){
    const pub=await point(key,ecdsa,['verify']);
    check(await crypto.subtle.verify(algorithm,pub,bytes(sig,64),enc.encode(text)));
  }
  async function inspect(me,link){
    check(validId(link.id)&&validId(link.invitation,64)&&validId(link.guest,64)&&validId(link.owner,64));
    check(link.owner!==link.guest && (link.owner===me.id||link.guest===me.id));
    check(typeof link.active==='boolean'&&Number.isSafeInteger(link.deadline));
    const owner=link.owner===me.id;
    const peer=owner?link.guest:link.owner;
    check(link.signing!==link.agreement && await identity(link.signing,link.agreement)===peer);
    await point(link.agreement,ecdh,[]);
    await point(link.signing,ecdsa,['verify']);
    const own=owner?link.owner_proof:link.guest_proof;
    const other=owner?link.guest_proof:link.owner_proof;
    if(own)await verify(me.signing,binding(link,me.id),own);
    if(other)await verify(link.signing,binding(link,peer),other);
    check(link.active===!!(own&&other));
    const fingerprint=await hash(lines('PactLock/v2/pair',link.id,link.owner,link.guest,link.invitation));
    return {id:link.id,owner:link.owner,guest:link.guest,invitation:link.invitation,
      peer,signing:link.signing,agreement:link.agreement,active:link.active,confirmed:!!own,
      otherConfirmed:!!other,fingerprint:fingerprint.slice(0,16).toUpperCase(),deadline:link.deadline};
  }
  // This narrow grammar is enforced both before encryption and after decryption.
  function payload(data){
    check(data&&Object.getPrototypeOf(data)===Object.prototype);
    const fields=Object.keys(data).sort().join(',');
    if(data.type==='wdac-recovery-request'){
      check(fields==='policy,raw,serial,type'&&typeof data.raw==='string'&&data.raw.length<=160&&
        PactWire.parse(data.raw).ext==='release'&&typeof data.policy==='string'&&/^[A-F0-9]{64}$/.test(data.policy)&&
        Number.isSafeInteger(data.serial)&&data.serial>0);
      return data;
    }
    if(['wdac-request','wdac-status','wdac-guard'].includes(data.type)){
      check(typeof data.raw==='string'&&data.raw.length===166&&
        /^PactWD2\|[A-Fa-f0-9]{56}\|[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\|[A-F0-9]{64}$/.test(data.raw)&&
        Number.isInteger(data.serial)&&data.serial>0&&data.serial<=2147483647);
      if(data.type==='wdac-request')check(fields==='raw,serial,type');
      if(data.type==='wdac-status')check(fields==='raw,serial,status,type'&&['review','declined','saved','windows'].includes(data.status));
      if(data.type==='wdac-guard'){
        check(fields==='count,digest,part,raw,serial,text,type'&&
          typeof data.text==='string'&&data.text.length<=4800&&/^[a-zA-Z0-9+\/=|-]+$/.test(data.text)&&
          !/Pact1-key\||PactRestore2|\|recovery\|/.test(data.text)&&/^[A-F0-9]{64}$/.test(data.digest)&&
          Number.isInteger(data.part)&&Number.isInteger(data.count)&&data.part>=0&&data.part<data.count&&data.count<=110&&
          data.part*4800+data.text.length<=524288&&(data.part===data.count-1||data.text.length===4800));
      }
      return data;
    }
    // Only the signed Windows policy handler can consume a recovery part.
    if(data.type==='recovery'){
      check(fields==='count,digest,part,raw,text,type'&&PactWire.parse(data.raw).ext==='release'&&
        typeof data.text==='string'&&data.text.length<=4800&&/^[a-zA-Z0-9+\/=|\n-]+$/.test(data.text)&&
        !data.text.includes('Pact1-key|')&&/^[A-F0-9]{64}$/.test(data.digest)&&
        Number.isInteger(data.part)&&Number.isInteger(data.count)&&data.part>=0&&data.count<=110&&data.part<data.count&&
        data.part*4800+data.text.length<=524288&&(data.part===data.count-1||data.text.length===4800));
      return data;
    }
    if(data.type==='unlock-watch'||data.type==='unlock-ready'){
      check(fields==='raw,ref,type'&&validId(data.ref));
      const req=PactWire.request(data.raw);
      check(req.release&&req.label!=='PactLock 配对测试');
      return data;
    }
    if(['request','locked','released','grant'].includes(data.type)){
      check(fields==='raw,type'||(data.type==='locked'&&fields==='policy,raw,type'&&/^[A-F0-9]{64}$/.test(data.policy)));
      if(data.type==='grant'){
        check(typeof data.raw==='string'&&data.raw.length<=160&&PactWire.parse(data.raw).ext==='release');
      }else{
        const req=PactWire.request(data.raw);
        check(data.type==='request'||(req.release&&req.label!=='PactLock 配对测试'));
      }
    }else{
      check(validId(data.ref));
      if(data.type==='response'){
        check(fields==='raw,ref,type'&&typeof data.raw==='string'&&data.raw.length<=1024&&
          /^Pact1-(paired|release)\|[A-Fa-f0-9]{56}\|[A-Za-z0-9+/=|]+$/.test(data.raw));
      }else check(data.type==='deny' && fields==='ref,type');
    }
    return data;
  }
  async function aes(key,peer,iv,header){
    const pub=await point(peer,ecdh,[]);
    const shared=await crypto.subtle.deriveBits({name:'ECDH',public:pub},key,256);
    const base=await crypto.subtle.importKey('raw',shared,'HKDF',false,['deriveKey']);
    new Uint8Array(shared).fill(0);
    return crypto.subtle.deriveKey({name:'HKDF',hash:'SHA-256',salt:iv,info:enc.encode(header)},base,
      {name:'AES-GCM',length:256},false,['encrypt','decrypt']);
  }
  function cryptoDevice(pub,key,dh){
    const me={...pub,inspect:link=>inspect(pub,link),proof:link=>sign(key,binding(link,pub.id)),
      async auth(path,body){
        const time=now(),nonce=b64(random(16));
        const message=lines('PactLock/v2/http','POST',path,pub.id,time,nonce,await hash(body));
        return {'Content-Type':'application/json','X-Pact-Device':pub.id,'X-Pact-Time':String(time),
          'X-Pact-Nonce':nonce,'X-Pact-Signature':await sign(key,message)};
      },
      async seal(contact,data){
        check(contact.active && validId(contact.id) && validId(contact.peer,64));
        const raw=enc.encode(JSON.stringify(payload(data)));
        const e=await crypto.subtle.generateKey(ecdh,false,['deriveBits']),iv=random(12);
        const p={link:contact.id,id:hex(random(16)),to:contact.peer,
          ephemeral:b64(await crypto.subtle.exportKey('raw',e.publicKey)),iv:b64(iv),expires:now()+7*86400};
        const header=aad(p,pub.id),secret=await aes(e.privateKey,contact.agreement,iv,header);
        p.box=b64(await crypto.subtle.encrypt({name:'AES-GCM',iv,additionalData:enc.encode(header)},secret,raw));
        p.signature=await sign(key,lines(header,p.box));
        return p;
      },
      async open(contact,{sender,packet:p}){
        check(contact.active&&sender===contact.peer&&p.link===contact.id&&p.to===pub.id&&validId(p.id));
        check(Number.isSafeInteger(p.expires)&&p.expires>now()&&p.expires<=now()+30*86400+120);
        check(typeof p.box==='string'&&p.box.length<=8192);
        const header=aad(p,sender);
        await verify(contact.signing,lines(header,p.box),p.signature);
        const iv=bytes(p.iv,12),secret=await aes(dh,p.ephemeral,iv,header);
        const raw=await crypto.subtle.decrypt({name:'AES-GCM',iv,additionalData:enc.encode(header)},secret,bytes(p.box));
        return payload(JSON.parse(dec.decode(raw)));
      }
    };
    return Object.freeze(me);
  }

  // Windows opens a fresh random loopback origin. Its per-user DPAPI vault
  // outlives that origin. No path or URL is accepted from the server.
  async function desktop(action,body='-'){
    if(!native)throw Error('需要 Windows 客户端。');
    const res=await fetch(location.pathname,{method:'POST',mode:'same-origin',cache:'no-store',
      keepalive:action==='pair-view',redirect:'error',credentials:'omit',headers:{'X-PactLock':action,'Content-Type':'text/plain'},body});
    if(res.status===409)throw conflict();
    if(!res.ok)throw Error('PactLock 本机操作未完成，请从 Windows 重新打开。');
    return res.text();
  }
  async function vault(){
    if(native)return {
      read:async()=>JSON.parse(await desktop('profile-read')),
      write:async item=>desktop('profile-write',(item.version-1)+'\n'+JSON.stringify(item))
    };
    const db=await new Promise((resolve,reject)=>{
      const r=indexedDB.open('PactLockDevices',1);
      r.onupgradeneeded=()=>r.result.createObjectStore('vault');
      r.onerror=()=>reject(r.error);
      r.onsuccess=()=>resolve(r.result);
    });
    const access=item=>new Promise((resolve,reject)=>{
      const tx=db.transaction('vault',item?'readwrite':'readonly',{durability:'strict'});
      const store=tx.objectStore('vault');
      const r=store.get('main');
      let stale=false;
      r.onsuccess=()=>{
        if(!item)return;
        if((r.result?.version||0)!==item.version-1){stale=true;tx.abort();return;}
        store.put(item,'main');
      };
      tx.oncomplete=()=>resolve(r.result);
      tx.onabort=()=>reject(stale?conflict():tx.error);
    });
    // Application keys are local to the custodian. They never enter the
    // JSON mailbox, which is copied on every sync. Keep each backup encrypted
    // at rest with a non-exportable key and bind it to this device, peer and ID.
    const entry=(slot,value)=>new Promise((resolve,reject)=>{
      const tx=db.transaction('vault',value?'readwrite':'readonly',{durability:'strict'});
      const store=tx.objectStore('vault');
      const r=value?store.add(value,slot):store.get(slot);
      tx.oncomplete=()=>resolve(r.result);
      tx.onabort=()=>reject(tx.error||Error('无法保存本机保管密钥。'));
    });
    return {read:()=>access(),write:access,entry};
  }
  function keeper(db,device){
    const slot=(contact,id)=>{
      check(validId(contact?.peer,64)&&/^[a-f0-9]{56}$/i.test(id));
      return 'guardian/'+device.id+'/'+contact.peer+'/'+id;
    };
    async function decrypt(name){
      const item=await db.entry(name);
      if(!item)return null;
      const bytes=await crypto.subtle.decrypt({name:'AES-GCM',iv:item.iv,additionalData:enc.encode(name)},item.key,item.box);
      try{return dec.decode(bytes);}finally{new Uint8Array(bytes).fill(0);}
    }
    async function read(contact,id){
      const raw=await decrypt(slot(contact,id));
      if(!raw)return null;
      const doc=PactWire.parse(raw);
      check(doc.ext==='pkey'&&doc.id===id);
      return doc;
    }
    async function remember(contact,doc){
      check(contact?.active&&doc.ext==='pkey');
      if(native){
        await desktop('keeper-save',contact.id+'\n'+doc.raw);
        return;
      }
      const name=slot(contact,doc.id);
      const original=await read(contact,doc.id);
      if(original){
        if(original.header!==doc.header)throw Error('此委托已经保管了另一份密钥。');
        return;
      }
      await encrypt(name,doc.raw);
      check((await read(contact,doc.id))?.raw===doc.raw);
    }
    async function encrypt(name,text){
      const key=await crypto.subtle.generateKey({name:'AES-GCM',length:256},false,['encrypt','decrypt']);
      const iv=random(12),raw=enc.encode(text);
      try{
        const box=await crypto.subtle.encrypt({name:'AES-GCM',iv,additionalData:enc.encode(name)},key,raw);
        await db.entry(name,{iv,key,box});
      }finally{raw.fill(0);}
    }
    async function recovery(contact,item,text){
      check(!native&&contact.active&&contact.peer===item.peer&&/^[A-F0-9]{64}$/.test(item.policy));
      const name=slot(contact,item.id)+'/'+item.policy;
      if(text!==undefined){
        await PactWire.verifyRecovery(PactWire.request(item.raw),item.policy,text);
        if(!await decrypt(name))await encrypt(name,text);
      }
      const saved=await decrypt(name);
      check(saved&&(text===undefined||saved===text));
      return saved;
    }
    return {remember,read,recovery};
  }
  async function load(initial){
    if(!crypto.subtle)throw Error('此环境不支持本机加密，请更新 Android 系统 WebView 后重试。');
    const db=await vault();
    let record=await db.read();
    if(!record){
      const keys=await crypto.subtle.generateKey(ecdsa,native,['sign','verify']);
      const dh=await crypto.subtle.generateKey(ecdh,native,['deriveBits']);
      const keep=pair=>native?crypto.subtle.exportKey('jwk',pair.privateKey):pair.privateKey;
      record={version:1,data:initial,signing:b64(await crypto.subtle.exportKey('raw',keys.publicKey)),
        agreement:b64(await crypto.subtle.exportKey('raw',dh.publicKey)),
        key:await keep(keys),dh:await keep(dh)};
      await db.write(record);
    }
    const {signing,agreement}=record,id=await identity(signing,agreement);
    const restore=(value,alg,usage)=>native?crypto.subtle.importKey('jwk',value,alg,false,[usage]):value;
    const key=await restore(record.key,ecdsa,'sign'), dh=await restore(record.dh,ecdh,'deriveBits');
    check(!key.extractable&&!dh.extractable);
    const device=cryptoDevice({id,signing,agreement},key,dh);
    return {device,keeper:keeper(db,device),data:record.data,async save(data){
      const next={...record,data,version:record.version+1};
      await db.write(next);
      record=next;
    }};
  }
  return Object.freeze({native,load,desktop,now,parseCode,newCode,digestCode,validId});
})();
