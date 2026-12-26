'use strict';
(()=>{
  const win=PactDevice.native,mac=!!window.PactMac?.localState;
  const embedded=document.querySelector('meta[name="pact-request"]').content;
  const text=(id,value)=>$(id).textContent=value;
  const group=s=>s.match(/.{1,4}/g).join(' ');
  const trial=req=>req?.label==='PactLock 配对测试';
  let request=win&&embedded?PactWire.request(atob(embedded)):null;
  let mailbox,adding=false,picking,pendingNative,saving=false,delivering=false,deliveryError='';
  let complete=false,watch,previous='',displayQueue=Promise.resolve(),renderedCode,renderedLink;
  let cachedKey,editId,closed=false;
  let nativeManaged=[],phone;
  const originalTitle=document.title;
  function note(message='',error=false){
    text('pairNote',message);show('pairNote',!!message);
    $('pairNote').className=error?'err':'';
  }
  async function act(fn,button){
    if(button?.disabled)return;
    if(button)button.disabled=true;
    note();
    try{await fn();}
    catch(e){
      // The connection banner clears automatically on recovery.
      if(!mailbox.problem||mailbox.problem!==mailbox.error(e))
        note(e.name==='AbortError'?'操作已取消。':mailbox.error(e),true);
    }
    finally{if(button)button.disabled=false;paint();}
  }
  function bind(id,fn){$(id).onclick=()=>act(fn,$(id));}
  function button(label,fn,style=''){
    const el=document.createElement('button');
    el.className=style;el.textContent=label;
    el.onclick=()=>act(fn,el);
    return el;
  }
  function entry(title,detail,actions=[],compact=false){
    const el=document.createElement('div'),body=document.createElement('div');
    const name=document.createElement('b'),subtitle=document.createElement('small');
    el.className=compact?'entry compact':'entry';
    name.textContent=title;subtitle.textContent=detail;
    body.append(name,subtitle);el.append(body);
    if(actions.length){
      const tools=document.createElement('div');tools.className=compact?'actions compact':'actions';
      tools.append(...actions);el.append(tools);
    }
    return el;
  }
  function mirror(state){
    if(!win||closed||state===previous)return;
    previous=state;
    displayQueue=displayQueue.then(()=>PactDevice.desktop('pair-view',state)).catch(()=>{});
  }
  async function watchDesktop(){
    if(closed||complete||!win)return;
    let alive=false;
    try{
      const r=await fetch(location.pathname,{method:'HEAD',mode:'same-origin',redirect:'error',
        credentials:'omit',cache:'no-store',headers:{'X-PactLock':'status'}});
      alive=r.status===204;
    }catch{}
    if(complete||closed)return;
    if(!alive&&!delivering){
      closed=true;mailbox.stop();PactQr.stop();closeOfflineFile();dismissDecision();cachedKey=null;
      show('remote',false);show('offline',false);show('modeTabs',false);
      text('pairState','本页已关闭');text('heroTitle','请回到 Windows');
      text('heroText','如需继续同步，请从 PactLock 重新打开朋友设备。');
    }else{
      if(!request&&mailbox.data)await refreshManaged().catch(()=>{});
      watch=setTimeout(watchDesktop,2500);
    }
  }
  function notify(alerts){
    if(alerts.includes('invalid'))note('已忽略一条校验失败的消息。本机锁定状态未改变。',true);
    if(alerts.every(x=>x==='invalid'))return;
    if(mac)window.PactMac.notify?.().catch(()=>{});
    else if(window.AndroidPact?.notice)window.AndroidPact.notice();
    else if(win)PactDevice.desktop('pair-view','notice').catch(()=>{});
    else if(document.hidden&&window.Notification?.permission==='granted'){
      new Notification('PactLock',{body:'有新的申请或回复，请在本机查看。',tag:'pactlock'});
    }
  }
  function hero(){
    if($('remote').hidden)return;
    text('pairState',complete?'签名已验证':mailbox.connection);
    $('pairState').classList.toggle('ok',complete||mailbox.live);
    text('heroTitle',request?(trial(request)?'异地配对测试':request.release?'向朋友申请解锁':'邀请朋友保管密钥'):'代管朋友程序');
    text('heroText',request?request.label+' · '+request.id.slice(0,8):'配对后可直接保管。朋友锁定应用后，你就能在这里为对方解锁。');
  }
  function pairingPanel(s,contacts){
    const p=s.pending,i=s.intent;
    const active=i?.expires>PactDevice.now();
    const visible=!complete&&(adding||!contacts.length||active||!!p);
    show('pairCard',visible);show('addDevice',!visible);
    if(!visible)return;
    show('pairChoice',!p&&!active);show('scanTools',!p&&!active);
    show('cancelPair',!!p||active||adding&&contacts.length>0);
    show('invitation',!p&&active&&!!i.code);show('comparison',!!p);
    if(p){
      text('pairTitle','核对两台设备的指纹');
      text('pairText','请通过电话或当面逐组核对。双方看到的指纹必须完全一致，不一致请取消。');
      text('fingerprint',group(p.fingerprint));
      text('peerState',p.confirmed?'你已确认，正在等待朋友确认。':p.otherConfirmed?'朋友已确认，请核对后完成绑定。':'备注仅保存在本机。');
      show('approve',!p.confirmed);show('alias',!p.confirmed);
      if(p.id!==renderedLink){$('alias').value='';renderedLink=p.id;}
      countdown();
    }else if(active){
      text('pairTitle',i.code?'把配对码告诉朋友':'等待配对信息');
      text('pairText',i.code?'朋友打开「朋友设备」，输入下面的配对码或识别二维码。请勿公开分享。':'正在同步另一台设备的指纹。');
      if(i.code){
        text('pairNumber',group(i.code));
        if(renderedCode!==i.code){PactQr.draw(i.code);renderedCode=i.code;}
        countdown();
      }
    }else{
      text('pairTitle','添加朋友设备');
      text('pairText','只需绑定一次。两人任选一方生成配对码，另一方输入或扫码。');
    }
    if(!active||p){
      renderedCode='';text('pairNumber','');
      $('codeImage').width=0;
    }
  }
  function countdown(){
    const i=mailbox?.data?.intent;
    if(!i)return;
    const left=Math.max(0,i.expires-PactDevice.now());
    const time=Math.floor(left/60)+' 分 '+String(left%60).padStart(2,'0')+' 秒';
    if(mailbox.data.pending){
      text('confirmExpires',left?'请在 '+time+'内完成确认':'本次确认已过期，请重新配对。');
      if(!left){show('approve',false);show('alias',false);}
      return;
    }
    if(!i.code)return;
    text('expires',left?time+'后过期':'配对码已过期');
    if(!left&&renderedCode)paint();
  }
  const countTimer=setInterval(countdown,1000);
  function rename(c){
    editId=c.id;$('newAlias').value=c.alias;
    $('edit').showModal();$('newAlias').select();
  }
  async function unlink(c){
    if(!await askDecision('解除与「'+c.alias+'」的绑定？',null,
      '双方将停止收发消息，未送达的申请会被清除。已有锁定不会解除，请保留原密钥，以便离线签发许可。','解除绑定'))return;
    await mailbox.unlink(c.id);
    note('已解除绑定，已有锁定和离线密钥仍然有效。');
  }
  function listContacts(contacts){
    show('contacts',!complete&&contacts.length>0);
    $('contactList').replaceChildren(...contacts.map(c=>entry(c.alias,'设备 '+c.peer.slice(0,12),[
      button('备注',()=>rename(c),'plain'),button('解绑',()=>unlink(c),'plain')
    ],true)));
  }
  function activity(s){
    const statuses={queued:'等待发送',waiting:'等待回复',denied:'朋友已拒绝',accepted:'签名已验证',
      withdrawn:'已停止等待',revoked:'已解绑',expired:'已过期'};
    const items=Object.values(s.sent).map(x=>{
      const req=PactWire.request(x.raw);
      return {time:x.expires,title:req.label+' · '+(req.release?'申请解锁':'委托保管'),
        detail:x.alias+' · 委托 '+req.id.slice(0,8)+' · '+statuses[x.state]};
    });
    for(const x of Object.values(s.incoming).filter(x=>x.done)){
      const req=PactWire.request(x.raw),queued=s.outbox.some(p=>p.id===x.reply);
      const action=x.done==='released'?'已解锁':x.done==='denied'?'已拒绝':req.release?'已签发许可':'已签发回执';
      items.push({time:x.expires,title:req.label+' · '+action,
        detail:s.contacts[x.link]?.alias+' · 委托 '+req.id.slice(0,8)+' · '+(queued?'等待发送':'已发送')});
    }
    show('recent',!complete&&items.length>0);
    $('activity').replaceChildren(...items.sort((a,b)=>b.time-a.time).slice(0,12).map(x=>entry(x.title,x.detail)));
  }
  async function refreshManaged(){
    if(!win)return;
    const items=JSON.parse(await PactDevice.desktop('keeper-list'));
    if(JSON.stringify(nativeManaged)!==JSON.stringify(items)){
      nativeManaged=items;
      managed(mailbox.data);
      inbox(mailbox.data);
    }
  }
  async function backup(item){
    if(win)return PactDevice.desktop('keeper-backup',item.link+'\n'+item.id);
    const doc=await mailbox.keeper.read(item,item.id);
    if(!doc||'Pact1-unlock|'+doc.header!==item.raw)throw Error('无法读取原密钥。');
    if(await save(doc)!==false)note('请把密钥备份保存在安全的位置。');
  }
  async function give(item){
    await mailbox.give(item);
    await refreshManaged();
    // The row is the live source of truth through delivery and completion.
    // Don't leave a one-time “waiting” toast above an already released app.
    showApproval(item.link,item.raw);
  }
  function showApproval(link,raw){
    const req=PactWire.request(raw);
    $('managedRows').querySelector('[data-pact="'+link+'-'+req.id+'"]')?.scrollIntoView({block:'nearest'});
  }
  function managed(s){
    const states={waiting:'等朋友锁定应用',locked:'已锁定',queued:'许可等待发送',sent:'许可已发送',
      released:'对方已解锁',revoked:'已解绑，可备份密钥'};
    const list=(win?nativeManaged:Object.values(s.managed)).filter(x=>!trial(PactWire.request(x.raw))&&(x.phase!=='revoked'||x.hasKey));
    const priority=x=>['locked','queued','sent','waiting','revoked','released'].indexOf(x.phase);
    list.sort((a,b)=>priority(a)-priority(b));
    show('managed',!!list.length&&!complete&&!request);
    $('managedRows').replaceChildren(...list.map(item=>{
      const req=PactWire.request(item.raw),c=s.contacts[item.link],actions=[];
      const live=c?.active&&c.peer===item.peer;
      let status=states[item.phase];
      if(item.phase==='sent')status=item.ready?'已送达，等待对方在 Windows 上确认解锁':
        /\.exe$/i.test(req.label)||item.policy?'许可已发送，等待电脑接收':'已发送，等对方设备解锁';
      if(item.signing&&['waiting','locked'].includes(item.phase))status=({
        review:'已收到签名请求，请回到 Windows 的「代管朋友程序」签发并回传',
        returning:'防护包正在回传',returned:'防护包已发送，等待对方接收',
        saved:'对方已收到防护包，等待确认锁定',declined:'已拒绝签名申请',
        expired:'签名请求已过期',windows:'此设备不能签发 WDAC，请由保管人在独立 Windows 上签发'
      })[item.signing]||status;
      if(item.hasKey&&item.phase!=='released')actions.push(button('备份密钥',()=>backup(item),'plain'));
      if(live&&(item.phase==='locked'||item.phase==='sent'&&!item.ready&&item.retry<=PactDevice.now())){
        if(item.hasKey&&item.needsRecovery){
          status='首次使用请在本机关联签发时留存的 .plrestore';
          actions.push(button('关联恢复包',()=>win?PactDevice.desktop('keeper-restore',item.link+'\n'+item.id):
            selectKey({...item,recovery:true}),'primary'));
        }else if(item.hasKey){
          if(item.policy&&item.phase==='locked')status='已关联恢复包，发送后需在 Windows 上确认解锁';
          actions.push(button(item.phase==='sent'?'重新发送许可':'给朋友解锁',()=>give(item),'primary'));
        }else{
          status='首次使用需在本机关联原密钥';
          actions.push(button('关联原密钥',()=>selectKey({...item,associate:true}),'primary'));
        }
      }
      const row=entry((live?c.alias:item.alias)+' · '+req.label,'委托 '+req.id.slice(0,8)+' · '+status,actions);
      row.dataset.pact=item.link+'-'+req.id;
      row.dataset.phase=item.phase==='sent'&&item.ready?'ready':item.phase;
      return row;
    }));
  }
  function inbox(s){
    const managed=win?nativeManaged:Object.values(s.managed);
    const list=Object.values(s.incoming).filter(x=>!x.done&&x.expires>PactDevice.now()&&
      !managed.some(k=>k.link===x.link&&k.raw===x.raw&&['queued','sent','released'].includes(k.phase)));
    $('macFriend')?.classList.toggle('unread',!!list.length);
    $('remoteTab').classList.toggle('unread',!!list.length);
    document.title=(list.length?'('+list.length+') ':'')+originalTitle;
    show('inbox',!!list.length&&!complete);
    text('inboxTitle','待处理申请 · '+list.length);
    $('inboxRows').replaceChildren(...list.map(x=>{
      const req=PactWire.request(x.raw);
      const actions=[button('拒绝',()=>deny(x,req),'plain')];
      if(!req.release)actions.push(button('已有密钥',()=>selectKey(x),'plain'));
      if(req.release){
        const stored=managed.find(k=>k.link===x.link&&k.raw===x.raw&&k.hasKey);
        const available=stored&&!stored.needsRecovery&&['waiting','locked','test'].includes(stored.phase);
        actions.push(button('选择密钥并审核',()=>selectKey(x),available?'plain':'primary'));
        if(available)actions.push(button(trial(req)?'同意测试解锁':'同意解锁',async()=>{
          if(stored.phase==='locked')return give(stored);
          await mailbox.approveStored(stored,x);
          if(trial(req))note('已签发测试许可，没有更改应用权限。');
          else if(win)note('已签发许可，请在电脑上查看进度。');
          else showApproval(x.link,x.raw);
        },'primary'));
      }
      else{
        actions.push(button(trial(req)?'保存密钥并回传回执':'另存密钥',
          ()=>accept(x,req),'plain save-key'));
        actions.push(button('直接保管',()=>accept(x,req,true),'primary'));
      }
      return entry(req.label+' · '+(req.release?'申请解锁':'邀请保管'),
        s.contacts[x.link].alias+' · 委托 '+req.id.slice(0,8),actions);
    }));
    return list.length;
  }
  function owner(s,contacts){
    const item=request&&mailbox.latest(request.raw),status=item?.state;
    const waiting=status==='queued'||status==='waiting';
    const pin=request&&s.custody[request.id];
    const eligible=pin?contacts.filter(c=>c.peer===pin.peer):contacts;
    show('ownerCard',!!request&&(!!item||!!contacts.length||!!pin));
    if(!request)return '';
    const accepted=status==='accepted',action=request.release?'申请解锁':'委托保管';
    const select=$('friendSelect'),last=select.value;
    if(select.dataset.ids!==JSON.stringify(eligible.map(c=>[c.id,c.alias]))){
      select.replaceChildren(...eligible.map(c=>new Option(c.alias+' · '+c.peer.slice(0,6),c.id)));
      if(eligible.length>1){
        const prompt=new Option('选择一台保管设备','',true,true);
        prompt.disabled=true;select.prepend(prompt);select.value='';
      }
      select.dataset.ids=JSON.stringify(eligible.map(c=>[c.id,c.alias]));
      if(eligible.some(c=>c.id===last))select.value=last;
    }
    show('friendSelect',!!eligible.length&&!waiting&&!accepted);
    show('sendRequest',!!eligible.length&&!waiting&&!accepted);
    show('withdraw',waiting);
    show('macReturn',mac&&complete);
    show('retryNative',accepted&&!!deliveryError&&!complete);
    text('sendRequest',action);
    if(accepted){
      const what=request.release?'解锁许可':'保管回执';
      text('ownerTitle',complete?(trial(request)?(request.release?'测试解锁许可已验证':'测试密钥保管成功'):what+'已验证'):'正在交给本机验证');
      text('ownerText',deliveryError||(!complete?'已收到加密回复。':trial(request)?
        (request.release?'两次签名验证均通过，没有更改应用权限。':'回到本机发起测试解锁，朋友可直接用刚保存的密钥签名。'):
        win&&!request.release&&request.label==='英雄联盟 · 国服（6 个程序）'?
          '请回到 PactLock 查看自动签名申请的进度。收到防护包后，还需在本机确认锁定。':
        (mac?'返回本机':'请回到 Windows')+(request.release?'确认解锁。':'选择「导入回执并锁定」确认。')));
      if(!complete&&!deliveryError&&!delivering)deliver(request,item.reply);
    }else if(waiting){
      text('ownerTitle',status==='queued'?'等待联网发送':'等待「'+item.alias+'」回复');
      text('ownerText',status==='queued'?'已保存到本机，将在连接恢复后自动发送。':
        '朋友上线后可以处理。关闭后重新打开同一委托即可继续，申请有效期 7 天。');
    }else if(pin&&!eligible.length){
      text('ownerTitle','需要原保管设备');
      text('ownerText','请重新绑定原保管设备，或请朋友用原密钥签发离线 .release 许可。');
    }else{
      text('ownerTitle',({denied:'朋友已拒绝本次申请',withdrawn:'已停止等待',revoked:'原设备已解绑',
        expired:'上次申请已过期'})[status]||'选择保管设备');
      text('ownerText',trial(request)?'只验证保管和解锁签名，不会锁定任何程序。':request.release?
        '朋友可以在「我代管的程序」直接为你解锁。也可以发送申请提醒对方。':
        '朋友点「直接保管」后，回执会自动传回。请回到本机确认锁定。');
    }
    return waiting?'paired':status==='denied'?'denied':'';
  }
  function localStatus(id,release){
    if(!id||!mailbox?.data)return null;
    const latest=Object.values(mailbox.data.sent).reverse().find(item=>{
      const req=PactWire.request(item.raw);
      return req.id===id&&req.release===release;
    });
    return latest?.state||null;
  }
  function paint(){
    if(!mailbox?.data||closed)return;
    const s=mailbox.data,contacts=Object.values(s.contacts).filter(c=>c.active);
    hero();
    show('deviceInfo',!complete&&!request);
    text('deviceId','本机设备 · '+mailbox.device.id.slice(0,16));
    show('networkProblem',!!mailbox.problem&&!complete);text('networkProblem',mailbox.problem||'');
    managed(s);
    const count=inbox(s);
    if(mac)window.dispatchEvent(new Event('pact-mail'));
    phone?.refresh();
    const progress=owner(s,contacts);
    pairingPanel(s,contacts);
    listContacts(contacts);activity(s);
    if(!complete)mirror(s.pending?'compare':s.intent?.code&&s.intent.expires>PactDevice.now()?s.intent.code:
      progress||(mailbox.problem?'error':count?'notice':contacts.length?'bound':'connecting'));
  }
  async function deliver(req,raw){
    delivering=true;
    try{
      await PactWire.verifyReply(req,raw);
      if(request?.raw!==req.raw)return;
      if(mac)await window.PactMac.receiveReply(req.id,raw);
      else await PactDevice.desktop('signed-reply',raw);
      if(request?.raw!==req.raw)return;
      complete=true;clearTimeout(watch);
      if(win)mailbox.stop();
    }catch{deliveryError='签名仍保存在这里。请检查本机委托是否已处理或已撤销。';}
    finally{delivering=false;paint();}
    if(mac&&complete&&request?.raw===req.raw&&$('macOwner'))window.dispatchEvent(new Event('pact-return'));
  }
  function mode(remote){
    if(!remote&&request)return;
    phone?.hide();
    PactQr.stop();closeOfflineFile();
    $('remoteTab').setAttribute('aria-pressed',String(remote));
    $('offlineTab').setAttribute('aria-pressed',String(!remote));
    show('remote',remote);show('offline',!remote);
    if(!remote){
      text('pairState','离线文件');$('pairState').classList.remove('ok');
      text('heroTitle','离线管理密钥');text('heroText','打开 .pkey 文件，签发保管回执或解锁许可。');
    }else paint();
  }
  async function submit(x,key,direct=false){
    const req=PactWire.request(x.raw);
    const reply=await PactWire.reply(req,key);
    await mailbox.respond(x.id,reply,key,direct);
    cachedKey=null;
    await refreshManaged();
    if(req.release&&!trial(req)&&!win){showApproval(x.link,x.raw);return;}
    note(req.release?'已签发解锁许可，将自动发送。':trial(req)?(direct?
      '测试密钥已保存在本机。收到测试解锁申请后，可直接同意。':'已签发测试回执，请保留测试密钥。'):
      '已在本机保管，回执将自动发送。朋友锁定后可直接为其解锁。');
  }
  // Only native save completion, a successful write + readback, or choosing
  // the saved file can trigger signing. A download click is not proof of save.
  window.pactSaved=ok=>{
    if(!pendingNative)return;
    const done=pendingNative;pendingNative=null;done(ok);
  };
  async function saveConfirmed(key){
    const name='Pact-'+key.id.slice(0,8)+'.pkey';
    if(window.PactMac?.saveDocument){
      if(!await save(key))throw Error('密钥尚未保存，未发送回执。');
      return true;
    }
    if(window.AndroidPact?.savePaired || window.webkit?.messageHandlers?.pact){
      const ok=await new Promise((resolve,reject)=>{
        pendingNative=resolve;
        try{
          if(window.AndroidPact)AndroidPact.savePaired(name,key.raw);
          else window.webkit.messageHandlers.pact.postMessage({name,raw:key.raw,paired:'yes'});
        }catch(e){pendingNative=null;reject(e);}
      });
      if(!ok)throw Error('密钥尚未保存，未发送回执。');
      return true;
    }
    if(window.showSaveFilePicker){
      let handle;
      try{handle=await showSaveFilePicker({suggestedName:name});}
      catch(e){
        if(!['SecurityError','NotSupportedError'].includes(e.name))throw e;
        save(key);return false;
      }
      if((await handle.getFile()).size)throw Error('请选择新的空文件，避免覆盖已有密钥。');
      const output=await handle.createWritable();
      await output.write(key.raw);await output.close();
      if(await (await handle.getFile()).text()!==key.raw)throw Error('保存后的密钥未通过复核，请重新保存。');
      return true;
    }
    save(key);
    return false;
  }

  async function accept(x,req,direct=false){
    if(saving||pendingNative)return;
    saving=true;
    try{
      const key=cachedKey?.id===x.id?cachedKey.key:await PactWire.generate(req);
      cachedKey={id:x.id,key};
      if(direct||await saveConfirmed(key))await submit(x,key,direct);
      else note('请点「已有密钥」，选回刚下载的 .pkey。文件核对无误后才能回传回执。');
    }finally{saving=false;}
  }
  function selectKey(x){
    if(saving)return;
    picking=x;
    $('custodyFile').value='';$('custodyFile').click();
  }
  $('custodyFile').onchange=e=>act(async()=>{
    const f=e.target.files[0],x=picking;
    e.target.value='';picking=null;
    if(!f||!x||saving)return;
    if(f.size>(x.recovery?524288:8192))throw Error('文件过大。');
    saving=true;
    try{
      if(x.recovery){
        await mailbox.associateRecovery(x,await f.text());
        note('恢复包已关联。点击「给朋友解锁」后，许可和配套恢复包会一起发送。');return;
      }
      const req=PactWire.request(x.raw),key=PactWire.parse(await f.text());
      if(key.ext!=='pkey'||key.id!==req.id||key.label!==req.label||
        (req.release&&key.header!==[req.id,req.name,req.pub].join('|'))||
        (cachedKey?.id===x.id&&cachedKey.key.raw!==key.raw))throw Error('请选择此次委托的原密钥。');
      const alias=mailbox.data.contacts[x.link]?.alias;
      if(!alias)throw Error('绑定已取消。');
      if(x.associate){
        await mailbox.associate(x,key);
        await refreshManaged();
        note('已在本机关联原密钥。需要解锁时，请点「给朋友解锁」。');return;
      }
      if(await askDecision(req.release?'同意「'+alias+'」解锁？':'确认保管「'+alias+'」的密钥？',req,
        req.release?'请先核实朋友的申请。许可一旦签发，朋友就能解除这次锁定。':'请备份私钥。朋友收到签名后可以锁定应用。',
        req.release?'同意并签发许可':'回传回执'))await submit(x,key);
      else note(req.release?'已取消，未签发解锁许可。':'已取消，未发送回执。');
    }finally{saving=false;}
  });
  async function deny(x,req){
    if(saving||!await askDecision('拒绝这次申请？',req,'朋友会收到拒绝通知，现有锁定不变。','拒绝申请'))return;
    await mailbox.respond(x.id,null);
    if(cachedKey?.id===x.id)cachedKey=null;
    note('已拒绝本次申请。');
  }
  show('notifications',!!window.AndroidPact?.enableNotifications||(!mac&&!win&&!!window.Notification));
  bind('notifications',async()=>{
    if(window.AndroidPact?.enableNotifications)window.AndroidPact.enableNotifications();
    else note(await Notification.requestPermission()==='granted'?'已开启系统通知。':'未启用系统通知，仍可在应用内查看申请。');
  });
  bind('sendRequest',async()=>{
    const req=request,c=mailbox.data.contacts[$('friendSelect').value];
    if(!req)return;
    if(!c)throw Error('请先选择一台保管设备。');
    if(!await askDecision(req.release?'向「'+c.alias+'」申请解锁？':'交给「'+c.alias+'」保管？',req,
      '设备 '+c.peer.slice(0,12)+' · '+(trial(req)?'只验证测试签名。':req.release?
        '朋友也可以直接为你解锁。':'朋友会在自己的设备上保管密钥，锁定后可以直接为你解锁。'),
      req.release?'发送申请':'确认委托'))return;
    if(req===request)await mailbox.request(req.raw,c.id);
  });
  bind('withdraw',async()=>{
    const item=mailbox.latest(request.raw);
    if(await askDecision('停止等待这次回复？',request,'已经送达的申请无法撤回。本机会忽略它之后的回复，现有锁定不变。','停止等待'))
      await mailbox.withdraw(item.id);
  });
  bind('retryNative',()=>{deliveryError='';});
  $('macReturn').onclick=()=>window.dispatchEvent(new Event('pact-return'));
  $('addDevice').onclick=()=>{adding=true;paint();$('pairCard').scrollIntoView({block:'nearest'});};
  bind('createPair',()=>mailbox.invite());
  $('joinForm').onsubmit=e=>{
    e.preventDefault();
    act(async()=>{await mailbox.claim($('joinCode').value);$('joinCode').value='';},$('join'));
  };
  bind('copyNumber',async()=>{
    try{await navigator.clipboard.writeText($('pairNumber').textContent);note('已复制，仅发给要绑定的朋友。');}
    catch{note('请手动选择并复制配对码。');}
  });
  bind('approve',async()=>{await mailbox.confirm(mailbox.data.pending.id,$('alias').value);adding=false;});
  bind('cancelPair',async()=>{
    if(mailbox.data.intent||mailbox.data.pending)await mailbox.unlink(mailbox.data.pending?.id);
    adding=false;$('joinCode').value='';
  });
  $('cancelEdit').onclick=()=>$('edit').close();
  bind('saveAlias',async()=>{await mailbox.rename(editId,$('newAlias').value);$('edit').close();});
  const filled=code=>{$('joinCode').value=group(code);$('join').focus();note('已在本机识别二维码，请点「连接朋友」。');};
  $('chooseQr').onclick=()=>$('qrFile').click();
  $('qrFile').onchange=e=>act(async()=>{
    const file=e.target.files[0];e.target.value='';
    if(file)filled(await PactQr.decode(file));
  });
  show('scanQr',!mac&&!window.webkit?.messageHandlers?.pact&&!!navigator.mediaDevices?.getUserMedia);
  bind('scanQr',()=>PactQr.camera(filled));
  $('remoteTab').onclick=()=>mode(true);
  $('offlineTab').onclick=()=>mode(false);
  window.addEventListener('pagehide',()=>{
    if(win&&!complete&&!closed)PactDevice.desktop('pair-view','closed').catch(()=>{});
    clearTimeout(watch);clearInterval(countTimer);
    mailbox.stop();PactQr.stop();cachedKey=null;dismissDecision();closeOfflineFile();
  });
  window.addEventListener('pageshow',e=>{if(e.persisted)location.reload();});
  if(mac)window.PactPairing=Object.freeze({
    active:()=>saving||delivering,
    localStatus,
    reportLocks:items=>mailbox.reportLocks(items),
    pendingGrants:()=>mailbox.data?.enabled?Object.values(mailbox.data.grants):[],
    released:id=>mailbox.released(id),
    keepDrafts:ids=>mailbox.run(()=>mailbox.keepDrafts(ids)),
    open:raw=>{
      if(saving||delivering)throw Error('请先完成本次文件操作。');
      cachedKey=null;complete=false;deliveryError='';dismissDecision();note();
      if(raw!==request?.raw){
        $('friendSelect').replaceChildren();
        delete $('friendSelect').dataset.ids;
      }
      request=raw?PactWire.request(raw):null;
      show('modeTabs',!request);mode(true);
    }
  });
  show('desktopTag',win&&!!request);show('modeTabs',!request);
  mailbox=new PactMailbox(paint,notify);
  if(!mac&&!win)phone=androidOwner(mailbox,mode);
  mailbox.start.catch(e=>{
    note(e.stale?e.message:'无法打开本机设备资料。请检查本地存储权限，仍可使用离线文件。',true);
    text('pairState','设备资料不可用');
  });
  if(win)watchDesktop();
})();
