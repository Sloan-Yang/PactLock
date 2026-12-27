'use strict';
// The WebSocket only wakes this durable mailbox. All mutations are authenticated
// HTTP requests. Missed events, reconnects and duplicate messages are safe.
class PactMailbox {
  constructor(paint,notify){
    this.paint=paint;this.notify=notify;
    this.tail=Promise.resolve();
    this.connection='未连接';
    this.delays=0;
    this.nextSocket=0;
    this.fullUntil=new Map();
    this.reportedLocks=new Set();
    this.start=this.initialize();
    this.resume=event=>{if(event.type==='online')this.fullUntil.clear();this.nextSocket=0;this.wake();};
    this.offline=()=>{
      this.closeSocket();
      this.connection='等待联网';
      this.problem='当前离线，联网后自动同步。';
      if(this.data)this.paint();
    };
    window.addEventListener('offline',this.offline);
    window.addEventListener('online',this.resume);
    window.addEventListener('focus',this.resume);
  }
  async initialize(){
    const vault=await PactDevice.load({
      endpoint:'public',enabled:true,intent:null,pending:null,contacts:{},
      incoming:{},sent:{},custody:{},outbox:[],seen:{},ack:[]
    });
    this.device=vault.device;
    this.keeper=vault.keeper;
    this.write=vault.save;
    this.data=vault.data;
    // Keep the local identity, confirmed contacts, replies, and encrypted
    // queues. A short-lived code created on a different service cannot work.
    if(this.data.endpoint!=='public'||!this.data.enabled){
      const data={...this.data,endpoint:'public',enabled:true};
      if(this.data.endpoint!=='public'){data.intent=null;data.pending=null;}
      await this.write(data);
      this.data=data;
    }
    // Public metadata only. Custodial keys have a separate local vault.
    this.data.managed??={};
    this.data.announced??={};
    this.data.grants??={};
    if(PactDevice.native&&this.pendingCustody().length){
      const drafts=(await PactDevice.desktop('drafts')).split('\n');
      await this.keepDrafts(drafts);
    }
    this.paint();
    if(navigator.onLine===false)this.offline();
    else this.wake();
  }
  get live(){return this.connection==='实时在线';}
  get endpoint(){return 'https://api.sloan-yang.com';}
  error(e){
    const messages={
      clock_skew:'设备时间相差超过两分钟，请开启自动校时。',
      invite_unavailable:'配对码已过期、已使用或属于本机，请让朋友重新生成。',
      already_linked:'已与这台设备配对或正在等待确认，请查看设备列表。',
      link_unavailable:'绑定已取消或过期，请重新配对。',
      device_limit:'设备数量已达上限，请先解除不再使用的绑定。',
      mailbox_full:'朋友的收件箱已满，稍后会自动重试。',
      rate_limited:'请求过于频繁，稍后将自动重试。',
      invalid_signature:'设备签名校验失败，请检查本机设备资料。',
      try_later:'服务暂不可用，正在自动重连。'
    };
    if(messages[e.code])return messages[e.code];
    if(e.network||e.code)return '暂时无法连接，联网后会自动重试。已有锁定不受影响。';
    return e.message||'操作未完成。';
  }
  run(task){
    const work=this.tail.then(async()=>{
      await this.start;
      if(this.stopped)throw Error('本页已停止同步，请重新打开。');
      return task();
    });
    this.tail=work.catch(e=>{
      if(e.stale){
        this.stop();this.connection='同步已停止';this.problem=e.message;this.paint();
      }
    });
    return work;
  }
  async update(change){
    const draft=JSON.parse(JSON.stringify(this.data));
    const result=await change(draft);
    if(JSON.stringify(draft)!==JSON.stringify(this.data)){
      await this.write(draft);
      this.data=draft;
      this.paint();
    }
    return result;
  }
  async fetchJson(path,options={}){
    const abort=new AbortController(),timer=setTimeout(()=>abort.abort(),10000);
    let response,body;
    try{
      response=await fetch(this.endpoint+path,{redirect:'error',credentials:'omit',cache:'no-store',
        referrerPolicy:'no-referrer',signal:abort.signal,...options});
      if(!response.headers.get('content-type')?.includes('application/json'))throw Error();
      body=await response.json();
    }catch{
      throw Object.assign(Error('服务暂不可用。'),{network:true});
    }finally{clearTimeout(timer);}
    if(!response.ok)throw Object.assign(Error('服务器未接受请求。'),{code:body.detail||'error'});
    return body;
  }
  async call(action,data={},retry=true){
    const path='/v2/'+action,body=JSON.stringify(data);
    const headers=await this.device.auth(path,body);
    try{return await this.fetchJson(path,{method:'POST',body,headers});}
    catch(error){
      if(error.code!=='not_registered'||!retry)throw error;
      const {signing,agreement,id}=this.device;
      const result=await this.call('register',{signing,agreement},false);
      if(result.id!==id)throw Error('服务器返回了错误的设备编号。');
      return this.call(action,data,false);
    }
  }
  async check(){
    if(!this.verified){
      this.connection='连接中';this.paint();
      const health=await this.fetchJson('/healthz');
      if(health.service!=='pactlock'||health.protocol!==2)throw Object.assign(Error(),{network:true});
      this.verified=true;
    }
  }
  async online(action){
    if(!this.data.enabled)await this.update(s=>{s.enabled=true;});
    try{
      await this.check();
      return await action();
    }catch(e){
      if(e.network||e.code==='try_later')this.failed(e);
      throw e;
    }finally{this.wake();}
  }
  invite(){
    return this.run(()=>this.online(async()=>{
      if(this.data.pending)throw Error('请先处理待确认的绑定。');
      const code=PactDevice.newCode(),digest=await PactDevice.digestCode(code);
      const result=await this.call('invite',{digest});
      if(!Number.isSafeInteger(result.expires))throw Error('配对码未生效。');
      await this.update(s=>{s.intent={code,digest,expires:result.expires,owner:true};});
    }));
  }
  claim(source){
    return this.run(()=>this.online(async()=>{
      if(this.data.pending)throw Error('请先处理待确认的绑定。');
      const code=PactDevice.parseCode(source),digest=await PactDevice.digestCode(code);
      if(this.data.intent?.owner)throw Error('请先取消本机配对码。');
      // The claim may commit even if the network drops before the response.
      await this.update(s=>{s.intent={digest,owner:false,expires:PactDevice.now()+300};});
      try{await this.call('claim',{digest});}
      catch(e){
        if(e.code&&e.code!=='try_later')await this.update(s=>{s.intent=null;});
        throw e;
      }
    }));
  }
  confirm(link,alias){
    return this.run(()=>this.online(async()=>{
      const row=this.data.pending;
      if(!row||row.id!==link||row.deadline<=PactDevice.now())throw Error('配对已过期。');
      // Make the local decision durable BEFORE disclosing this device's proof.
      const proof=await this.device.proof(row);
      await this.update(s=>{s.contacts[link]={...row,alias:this.label(alias,row.peer)};});
      await this.call('confirm',{link,proof});
    }));
  }
  label(value,id){
    return value.replace(/[\p{Cc}\p{Cf}]/gu,'').trim().slice(0,32)||'设备 '+id.slice(0,8);
  }
  rename(link,value){
    return this.run(()=>this.update(s=>{
      const contact=s.contacts[link];
      if(!contact?.active)throw Error('这台设备尚未绑定。');
      contact.alias=this.label(value,contact.peer);
    }));
  }
  unlink(link){
    return this.run(()=>this.online(async()=>{
      const intent=this.data.intent;
      const pending=link===this.data.pending?.id;
      try{
        if(link)await this.call('unlink',{link});
        else if(intent)await this.call('cancel',{digest:intent.digest});
      }catch(e){if(e.code!=='link_unavailable')throw e;}
      await this.update(s=>{
        if(link)this.remove(s,link);
        if(!link||pending){s.intent=null;s.pending=null;}
      });
    }));
  }
  remove(s,link){
    delete s.contacts[link];
    s.outbox=s.outbox.filter(x=>x.link!==link);
    for(const item of Object.values(s.incoming))if(item.link===link)delete s.incoming[item.id];
    for(const item of Object.values(s.sent)){
      if(item.link===link&&['queued','waiting'].includes(item.state))item.state='revoked';
    }
    for(const item of Object.values(s.managed))if(item.link===link)item.phase='revoked';
    for(const [id,item] of Object.entries(s.announced))if(item.link===link){
      delete s.announced[id];delete s.grants[id];
    }
    // Old application public-key pins are deliberately retained after unlinking.
  }
  latest(raw){
    return Object.values(this.data.sent).reverse().find(x=>x.raw===raw);
  }
  pendingCustody(){
    return Object.values(this.data.sent).filter(item=>{
      if(!['queued','waiting'].includes(item.state))return false;
      const req=PactWire.request(item.raw);
      return !req.release&&req.label!=='PactLock 配对测试';
    });
  }
  // Only retire invitations. Releases and signed answers to other owners
  // have their own lifetimes and must survive a local key replacement.
  async keepDrafts(ids){
    const keep=new Set(ids);
    const stale=new Set(this.pendingCustody().filter(item=>
      !keep.has(PactWire.request(item.raw).id)).map(item=>item.id));
    if(stale.size)await this.update(s=>{
      for(const id of stale)s.sent[id].state='withdrawn';
      s.outbox=s.outbox.filter(item=>!stale.has(item.id));
    });
  }
  request(raw,link){
    return this.run(async()=>{
      const req=PactWire.request(raw);
      const contact=this.data.contacts[link],custodian=this.data.custody[req.id];
      if(!contact?.active)throw Error('请选择一台已确认的设备。');
      if(custodian&&(custodian.peer!==contact.peer||!req.release||custodian.pub!==req.pub))
        throw Error('当前委托只允许原保管设备处理。也可以使用离线许可。');
      const old=this.latest(raw);
      if(old&&['queued','waiting','accepted'].includes(old.state))throw Error('此申请已经发送。');
      const packet=await this.device.seal(contact,{type:'request',raw});
      await this.update(s=>{
        s.sent[packet.id]={id:packet.id,link,raw,expires:packet.expires,state:'queued',alias:contact.alias};
        s.outbox.push(packet);s.enabled=true;
      });
      this.wake();
    });
  }
  // Abandoning a specific ref prevents delayed answers from replacing a new choice.
  withdraw(id){
    return this.run(()=>this.update(s=>{
      const item=s.sent[id];
      if(!item||!['queued','waiting'].includes(item.state))throw Error('申请状态已更新。');
      item.state='withdrawn';
      s.outbox=s.outbox.filter(x=>x.id!==id);
    }));
  }
  respond(ref,raw,key,keepTrial=false){
    return this.run(async()=>{
      const item=this.data.incoming[ref],contact=this.data.contacts[item?.link];
      if(!item||item.done||!contact?.active||item.expires<=PactDevice.now())throw Error('此申请已处理或过期。');
      const req=PactWire.request(item.raw);
      if(raw!==null)await PactWire.verifyReply(req,raw);
      const rehearsal=req.label==='PactLock 配对测试';
      const retain=raw!==null&&!req.release&&(!rehearsal||keepTrial);
      if(retain){
        if(key?.header!==[req.id,req.name,raw.split('|')[2]].join('|'))throw Error('请使用本次委托的密钥。');
        await this.keeper.remember(contact,key);
      }
      const packet=await this.device.seal(contact,raw===null?{type:'deny',ref}:{type:'response',ref,raw});
      const approval=raw!==null&&req.release&&!rehearsal&&!PactDevice.native;
      const watch=approval?await this.watchApproval(contact,req,packet):null;
      await this.update(s=>{
        if(retain&&!PactDevice.native){
          const slot=contact.peer+'/'+req.id;
          s.managed[slot]={id:req.id,link:contact.id,peer:contact.peer,alias:contact.alias,
            raw:'Pact1-unlock|'+key.header,phase:rehearsal?'test':'waiting',hasKey:true};
        }
        s.incoming[ref].done=raw===null?'denied':'accepted';
        s.incoming[ref].reply=packet.id;
        if(approval){
          const slot=contact.peer+'/'+req.id;
          const stored=s.managed[slot]??={id:req.id,link:contact.id,peer:contact.peer,alias:contact.alias,
            raw:req.raw,hasKey:false};
          if(stored.raw!==req.raw||stored.link!==contact.id||stored.phase==='released')throw Error('委托状态已更新。');
          this.queueApproval(s,stored,[packet],watch);
        }else s.outbox.push(packet);
        s.enabled=true;
      });
      this.wake();
    });
  }
  async approveStored(item,request){
    const contact=this.data.contacts[item.link];
    if(!contact?.active||contact.peer!==item.peer||request.link!==item.link||request.raw!==item.raw||
       !item.hasKey||!['waiting','test'].includes(item.phase))throw Error('请重新核对委托。');
    // Rehearsals and older owners use a response to their explicit request.
    const raw=PactDevice.native?await PactDevice.desktop('keeper-reply',item.link+'\n'+request.id):
      await PactWire.reply(PactWire.request(request.raw),await this.keeper.read(contact,item.id));
    return this.respond(request.id,raw);
  }
  // Only a local desktop can announce that a signed custody actually took
  // effect. An ordinary request (including a test) never enables this button.
  reportLocks(items){
    return this.run(async()=>{
      if(!this.data.enabled)return;
      await this.update(async s=>{
        for(const item of items){
          if(!item.lockedRaw)continue;
          const {id,raw,pub,release}=PactWire.request(item.lockedRaw),pin=s.custody[id];
          if(!release||item.id!==id||pin?.pub!==pub)continue;
          const contact=Object.values(s.contacts).find(c=>c.active&&c.peer===pin.peer);
          if(!contact)continue;
          const old=s.announced[id];
          if(old&&(old.raw!==raw||old.phase==='released'))continue;
          // An older custodian could acknowledge an unrecognized notice.
          // On owner restart re-announce active locks, reusing queued mail.
          if(old?.link===contact.id&&old.refresh>PactDevice.now()&&
             (this.reportedLocks.has(id)||s.outbox.some(p=>p.id===old.packet))){
            this.reportedLocks.add(id);
            continue;
          }
          if(old)s.outbox=s.outbox.filter(p=>p.id!==old.packet);
          const packet=await this.device.seal(contact,{type:'locked',raw});
          s.announced[id]={link:contact.id,peer:contact.peer,raw,phase:'locked',
            refresh:packet.expires-2*86400,packet:packet.id};
          s.outbox.push(packet);
        }
      });
      for(const row of items)if(this.data.announced[row.id]?.phase==='locked')this.reportedLocks.add(row.id);
      if(this.data.outbox.length)this.wake();
    });
  }
  released(id){
    return this.run(async()=>{
      await this.update(async s=>{
        delete s.grants[id];
        const item=s.announced[id],contact=s.contacts[item?.link];
        if(!item||item.phase==='released'||!contact?.active||item.peer!==contact.peer)return;
        item.phase='released';
        s.outbox=s.outbox.filter(p=>p.id!==item.packet);
        s.outbox.push(await this.device.seal(contact,{type:'released',raw:item.raw}));
        for(const request of Object.values(s.sent))if(request.raw===item.raw&&['waiting','queued'].includes(request.state)){
          s.outbox=s.outbox.filter(p=>p.id!==request.id);request.state='withdrawn';
        }
      });
      this.wake();
    });
  }
  async direct(s,contact,{type,raw,policy}){
    // Windows receives these through its native tray worker even when the
    // browser is closed. Leave ciphertext unacknowledged for that worker.
    if(PactDevice.native)return 'native';
    if(type==='recovery')throw Error('签名恢复仅适用于 Windows 锁定端。');
    if(type==='grant'){
      const {id}=PactWire.parse(raw),item=s.announced[id],pin=s.custody[id];
      if(!item||item.phase!=='locked'||item.link!==contact.id||item.peer!==contact.peer||
        pin?.peer!==contact.peer)return;
      const req=PactWire.request(item.raw);
      if(!req.release||pin.pub!==req.pub)throw Error('委托不匹配。');
      await PactWire.verifyReply(req,raw);
      if(s.grants[id])return;
      s.grants[id]={id,link:contact.id,peer:contact.peer,raw};
      return type;
    }
    const {id}=PactWire.request(raw),slot=contact.peer+'/'+id;
    const item=s.managed[slot];
    if(item&&(item.raw!==raw||item.phase==='released'))return;
    if(type==='released'){
      // A completion can arrive ahead of a delayed announcement.
      if(item?.packet)s.outbox=s.outbox.filter(p=>p.id!==item.packet&&!item.packets?.includes(p.id));
      for(const x of Object.values(s.incoming))if(x.link===contact.id&&x.raw===raw&&!x.done)x.done='released';
    }else if(item&&item.link===contact.id&&!['waiting','revoked'].includes(item.phase)&&
       (item.policy||!policy))return;
    s.managed[slot]={id,link:contact.id,peer:contact.peer,alias:contact.alias,raw,phase:type,hasKey:!!item?.hasKey,
      policy,needsRecovery:!!policy&&(item?.policy!==policy||item.needsRecovery)};
    return type;
  }
  current(item){
    const contact=this.data.contacts[item.link],key=item.peer+'/'+item.id,stored=this.data.managed[key];
    if(!contact?.active||contact.peer!==item.peer||(!PactDevice.native&&
      (stored?.raw!==item.raw||stored.link!==item.link||stored.policy!==item.policy||!['locked','sent'].includes(stored.phase))))
      throw Error('这项委托已更新，请重新查看。');
    return {contact,key,stored};
  }
  associate(item,doc){
    return this.run(async()=>{
      const {contact,key}=this.current(item);
      const req=PactWire.request(item.raw);
      if(!req.release||'Pact1-unlock|'+doc.header!==req.raw)throw Error('请选择本次委托的原密钥。');
      await PactWire.sign(doc,'receipt'); // validate the key without issuing a release
      await this.keeper.remember(contact,doc);
      if(!PactDevice.native)await this.update(s=>{s.managed[key].hasKey=true;});
    });
  }
  associateRecovery(item,text){
    return this.run(async()=>{
      const {contact,key,stored}=this.current(item);
      if(!stored.hasKey||!stored.needsRecovery)throw Error('请重新核对委托。');
      await this.keeper.recovery(contact,stored,text);
      await this.update(s=>{s.managed[key].needsRecovery=false;});
    });
  }
  async recoveryPackets(contact,stored,raw){
    const req=PactWire.request(stored.raw);
    await PactWire.verifyReply(req,raw);
    const text=await this.keeper.recovery(contact,stored);
    const digest=await PactWire.verifyRecovery(req,stored.policy,text);
    const count=Math.ceil(text.length/4800),packets=[];
    for(let part=0;part<count;part++)packets.push(await this.device.seal(contact,
      {type:'recovery',raw,digest,part,count,text:text.slice(4800*part,4800*(part+1))}));
    return packets;
  }
  // Ask only Windows owners for a delivery receipt. Keep it separate from
  // the original grant so older owners can still process an unchanged Pact1
  // authorization, even if they do not support the additional status.
  async watchApproval(contact,req,last){
    if(!/\.exe$/i.test(req.label)&&req.label!=='英雄联盟 · 国服（6 个程序）')return null;
    return this.device.seal(contact,{type:'unlock-watch',raw:req.raw,ref:last.id});
  }
  queueApproval(s,stored,packets,watch){
    const last=packets.at(-1),out=watch?[...packets,watch]:packets;
    Object.assign(stored,{phase:'queued',packet:last.id,packets:out.map(p=>p.id),expires:last.expires,ready:false});
    s.outbox.push(...out);
  }
  give(item){
    return this.run(async()=>{
      const {contact,key,stored}=this.current(item);
      if(!this.data.enabled)throw Error('设备尚未就绪。');
      if(PactDevice.native)return PactDevice.desktop('keeper-grant',item.link+'\n'+item.id);
      if(!stored.hasKey||stored.phase==='sent'&&stored.retry>PactDevice.now())throw Error('请稍后查看朋友的解锁状态。');
      const keyDoc=await this.keeper.read(contact,item.id);
      if(!keyDoc){
        await this.update(s=>{s.managed[key].hasKey=false;});
        throw Error('本机未找到保管密钥，请关联原密钥。');
      }
      const req=PactWire.request(item.raw);
      if(!req.release)throw Error('此程序尚未锁定。');
      const raw=await PactWire.reply(req,keyDoc);
      const packets=[];
      if(stored.policy){
        try{
          packets.push(...await this.recoveryPackets(contact,stored,raw));
        }catch{
          await this.update(s=>{s.managed[key].needsRecovery=true;});
          throw Error('请关联本次委托的原恢复包。');
        }
      }else packets.push(await this.device.seal(contact,{type:'grant',raw}));
      const watch=await this.watchApproval(contact,req,packets.at(-1));
      await this.update(s=>{this.queueApproval(s,s.managed[key],packets,watch);});
      this.wake();
    });
  }
  async bindings(s,links){
    const known=new Set(),intent=s.intent;
    let pending=null;
    for(const source of links){
      const pin=s.contacts[source.id];
      const match=intent&&intent.digest===source.invitation&&intent.owner===(source.owner===this.device.id);
      if(!pin&&!match)continue;
      const row=await this.device.inspect(source);
      if(pin&&(pin.peer!==row.peer||pin.invitation!==row.invitation||pin.owner!==row.owner))
        throw Error('绑定身份发生变化，已暂停处理。请重新核对设备。');
      if(row.active){
        if(!pin)continue;
        s.contacts[row.id]={...row,alias:pin.alias};
        if(match)s.intent=null;
      }else if(match&&row.deadline>PactDevice.now()){
        if(row.confirmed&&!pin)continue;
        pending=row;
        s.intent={digest:row.invitation,owner:intent.owner,expires:row.deadline};
      }
      known.add(row.id);
    }
    for(const id of Object.keys(s.contacts))if(!known.has(id))this.remove(s,id);
    if(!pending&&s.pending&&s.intent?.digest===s.pending.invitation)s.intent=null;
    if(s.intent&&s.intent.expires<=PactDevice.now())s.intent=null;
    s.pending=pending;
  }
  async receive(s,row){
    const packet=row.packet,contact=s.contacts[packet.link];
    if(!contact?.active)throw Error('消息没有对应的绑定。');
    const data=await this.device.open(contact,row);
    if(data.type==='unlock-watch')return PactDevice.native?'native':undefined;
    if(data.type==='unlock-ready'){
      const {id}=PactWire.request(data.raw),item=s.managed[contact.peer+'/'+id];
      if(!item||item.link!==contact.id||item.peer!==contact.peer||item.raw!==data.raw||
          item.packet!==data.ref||!['queued','sent'].includes(item.phase)||item.ready)return;
      item.ready=true;
      return 'unlock-ready';
    }
    if(data.type==='wdac-recovery-request'){
      if(PactDevice.native)return 'native';
      const {id}=PactWire.parse(data.raw),item=s.managed[contact.peer+'/'+id];
      if(!s.enabled||!item||item.link!==contact.id||item.peer!==contact.peer||item.policy!==data.policy||
         !['locked','sent'].includes(item.phase)||item.needsRecovery||data.serial<= (item.recoverySerial||0)||
         data.serial>PactDevice.now()+120)return;
      // Verify the already issued release before opening the associated
      // archive. No new release is signed for a recovery request.
      const packets=await this.recoveryPackets(contact,item,data.raw);
      item.recoverySerial=data.serial;
      const watch=await this.watchApproval(contact,PactWire.request(item.raw),packets.at(-1));
      this.queueApproval(s,item,packets,watch);
      return;
    }
    if(['wdac-request','wdac-status','wdac-guard'].includes(data.type)){
      // Never claim a native delivery on behalf of the Windows tray.
      if(PactDevice.native)return 'native';
      if(data.type!=='wdac-request')return;
      const id=data.raw.split('|')[1],stored=s.managed[contact.peer+'/'+id];
      if(!stored?.hasKey||stored.link!==contact.id||stored.phase!=='waiting'||
         PactWire.request(stored.raw).label!=='英雄联盟 · 国服（6 个程序）'||(stored.policySerial||0)>=data.serial)return;
      const packet=await this.device.seal(contact,{type:'wdac-status',raw:data.raw,serial:data.serial,status:'windows'});
      stored.policySerial=data.serial;
      stored.signing='windows';
      s.outbox.push(packet);
      return 'wdac-request';
    }
    if(['locked','released','grant','recovery'].includes(data.type))return this.direct(s,contact,data);
    if(data.type==='request'){
      s.incoming[packet.id]={id:packet.id,raw:data.raw,link:packet.link,expires:packet.expires};
    }else{
      const item=s.sent[data.ref];
      if(!item||item.link!==packet.link||!['waiting','queued'].includes(item.state)||item.expires<=PactDevice.now())return;
      if(data.type==='deny'){item.state='denied';return 'denied';}
      const req=PactWire.request(item.raw);
      await PactWire.verifyReply(req,data.raw);
      if(!req.release)s.custody[req.id]={peer:contact.peer,pub:data.raw.split('|')[2]};
      item.state='accepted';item.reply=data.raw;
    }
    return data.type;
  }
  async reportUsage(locked=false){
    try{
      if(!this.shareUsage||!this.data?.enabled||(!locked&&Date.now()<this.nextReport))return;
      this.nextReport=Date.now()+86400000;
      const data={platform:'android',version:document.querySelector('meta[name="pact-version"]').content};
      if(locked)data.lock=Array.from(crypto.getRandomValues(new Uint8Array(16)),x=>x.toString(16).padStart(2,'0')).join('');
      await this.call('usage',data,false);
    }catch{ /* No retry and no impact on custody. */ }
  }
  async sync(){
    const ack=this.data.ack.slice(0,64);
    const {links,messages}=await this.call('sync',{ack});
    void this.reportUsage();
    if(!Array.isArray(links)||!Array.isArray(messages)||links.length>32||messages.length>32)
      throw Error('服务器返回的列表无效。');
    const alerts=[];
    await this.update(async s=>{
      const now=PactDevice.now();
      s.ack=s.ack.slice(ack.length);
      await this.bindings(s,links);
      for(const [id,expiry] of Object.entries(s.seen))if(expiry<=now)delete s.seen[id];
      for(const table of [s.incoming,s.sent]){
        for(const [id,item] of Object.entries(table)){
          if(item.expires>now)continue;
          if(['queued','waiting'].includes(item.state))item.state='expired';
          if(!item.state||item.expires<now-7*86400)delete table[id];
        }
      }
      s.outbox=s.outbox.filter(p=>p.expires>now);
      for(const item of Object.values(s.managed))if(item.phase==='queued'&&item.expires<=now)item.phase='locked';
      for(const row of messages){
        const id=row.packet?.id;
        if(!PactDevice.validId(id))throw Error('消息编号无效。');
        if(!s.seen[id]){
          try{
            const alert=await this.receive(s,row);
            if(alert==='native')continue;
            if(alert)alerts.push(alert);
          }catch{
            // A malformed message must never authorize a change or block later mail.
            alerts.push('invalid');
          }
          const expiry=row.packet.expires;
          s.seen[id]=Number.isSafeInteger(expiry)&&expiry>now&&expiry<=now+30*86400+120?
            expiry+120:now+31*86400;
        }
        if(!s.ack.includes(id))s.ack.push(id);
      }
    });
    // This call only returns after an atomic IndexedDB or DPAPI commit.
    // Until then the server keeps the unread ciphertext.
    if(alerts.length)this.notify(alerts);
  }
  canSend(packet){
    return !(this.fullUntil.get(packet.to)>Date.now());
  }
  async flush(){
    // A full recipient queue must not block unrelated devices or tear down
    // a healthy notification connection. Retry the original sealed packet.
    for(const [peer,until] of this.fullUntil)if(until<=Date.now())this.fullUntil.delete(peer);
    let attempts=0;
    for(const packet of this.data.outbox){
      if(!this.canSend(packet))continue;
      if(attempts++>=8)break;
      let result;
      try{result=await this.call('send',packet);}
      catch(e){
        if(e.code!=='mailbox_full')throw e;
        this.fullUntil.set(packet.to,Date.now()+30000);
        continue;
      }
      if(result.id!==packet.id)throw Error('服务器没有确认消息编号。');
      await this.update(s=>{
        s.outbox=s.outbox.filter(x=>x.id!==packet.id);
        const item=s.sent[packet.id];
        if(item?.state==='queued')item.state='waiting';
        for(const x of Object.values(s.managed))if(x.packet===packet.id&&x.phase==='queued'){
          x.phase='sent';x.retry=PactDevice.now()+30;
        }
      });
    }
  }
  closeSocket(){
    const socket=this.socket;
    this.socket=null;clearTimeout(this.readyTimer);
    if(socket)socket.close();
  }
  async subscribe(){
    if(this.socket||this.stopped||this.nextSocket>Date.now())return;
    const {ticket}=await this.call('ticket');
    if(this.stopped||navigator.onLine===false||!/^[A-Za-z0-9_-]{43}$/.test(ticket))return;
    const socket=new WebSocket(this.endpoint.replace(/^http/,'ws')+'/v2/events');
    this.socket=socket;
    this.readyTimer=setTimeout(()=>socket.close(),10000);
    socket.onopen=()=>{if(this.socket===socket)socket.send(ticket);};
    socket.onmessage=e=>{
      if(this.socket!==socket)return;
      let value;
      try{value=JSON.parse(e.data).event;}catch{socket.close();return;}
      if(value==='ready'){
        clearTimeout(this.readyTimer);
        this.connection='实时在线';this.delays=0;this.paint();
      }
      if(value==='sync'||value==='ready')this.wake();
    };
    socket.onclose=()=>{
      if(this.socket!==socket)return;
      this.socket=null;clearTimeout(this.readyTimer);
      this.connection='定时同步';this.paint();
      const delay=this.delay();
      this.nextSocket=Date.now()+delay;
      this.wake(delay);
    };
  }
  delay(){return Math.min(60000,1000*2**Math.min(this.delays++,6))+Math.floor(Math.random()*600);}
  failed(error){
    this.closeSocket();this.verified=false;
    this.connection='等待重连';this.problem=this.error(error);this.paint();
  }
  wake(delay=0){
    if(!this.data?.enabled||this.stopped||navigator.onLine===false)return;
    const due=Date.now()+delay;
    if(this.timer&&this.due<=due)return;
    clearTimeout(this.timer);this.due=due;
    this.timer=setTimeout(()=>{
      this.timer=null;
      if(this.pulling){this.again=true;return;}
      this.pulling=true;
      this.run(async()=>{
        if(!this.data.enabled||navigator.onLine===false)return;
        await this.check();
        await this.sync();
        // Going offline can race with a completed fetch and a pending local
        // write. Never let the old poll clear the offline banner or resend.
        if(navigator.onLine===false)return this.offline();
        await this.flush();
        if(navigator.onLine===false)return this.offline();
        if(!this.live)this.connection='定时同步';
        this.problem=this.data.outbox.some(p=>!this.canSend(p))?this.error({code:'mailbox_full'}):'';
        this.paint();
        await this.subscribe();
      }).then(()=>{
        this.pulling=false;
        const immediate=this.again||this.data.ack.length||this.data.outbox.some(p=>this.canSend(p));
        this.again=false;
        this.wake(immediate?100:this.data.intent?4000:30000);
      },e=>{
        this.pulling=false;
        if(this.stopped)return;
        if(navigator.onLine===false)return this.offline();
        this.failed(e);this.again=false;this.wake(e.code==='rate_limited'?61000:this.delay());
      });
    },delay);
  }
  stop(){
    this.stopped=true;clearTimeout(this.timer);this.closeSocket();
    window.removeEventListener('offline',this.offline);
    window.removeEventListener('online',this.resume);
    window.removeEventListener('focus',this.resume);
  }
}
