'use strict';
// Android is the authority on installed apps and lock state. The mailbox
// knows only the same public Pact1 messages exchanged by desktop clients.
function androidOwner(box,mode) {
  const bridge=window.AndroidPact;
  if(typeof bridge?.locks!=='function')return null;
  const share=$('shareUsage');
  try{
    share.checked=box.shareUsage=localStorage.getItem('shareUsage')==='1';
    share.onchange=()=>{
      box.shareUsage=share.checked;
      try{localStorage.setItem('shareUsage',share.checked?'1':'0');}
      catch{share.checked=box.shareUsage=false;info('偏好无法保存，统计已关闭。',true);}
      if(box.shareUsage)void box.reportUsage();
    };
    show('usageOptions',true);
    window.addEventListener('pact-lock-completed',()=>void box.reportUsage(true));
  }catch{ /* Leave off when device preferences are unavailable. */ }
  const call=(op,id='',value='')=>{
    const data=JSON.parse(bridge.locks(op,id,value));
    if(data.error)throw Error(data.error);
    return data;
  };
  const info=(value='',warn=false)=>{
    $('localNote').textContent=value;$('localNote').className=warn?'err':'';
    show('localNote',!!value);
  };
  const set=(id,value)=>$(id).textContent=value;
  const action=(text,work,style='')=>{
    const node=document.createElement('button');
    node.textContent=text;node.className=style;
    node.onclick=()=>perform(work,node);
    return node;
  };
  let busy=false,syncing=false,again=false,timer,last='',cache=[],fileId='',shown=false;
  let lastReport='';
  const request=(r,release)=>PactWire.request(release?['Pact1-unlock',r.id,r.name,r.pub].join('|'):
      ['Pact1-request',r.id,r.name].join('|'));
  function linkFor(r,all) {
    const pin=box.data.custody[r.id];
    return pin?all.filter(c=>c.peer===pin.peer):all;
  }
  async function perform(work,node){
    if(busy)return;
    info();busy=true;
    if(node)node.disabled=true;
    try{await work();}
    catch(error){info(error.message||'暂时无法操作，请再试一次。',true);}
    finally{busy=false;if(node)node.disabled=false;refresh();}
  }
  function open(){
    mode(true);shown=true;
    show('remote',false);show('offline',false);show('androidLocal',true);
    for(const id of ['remoteTab','offlineTab'])$(id).setAttribute('aria-pressed','false');
    $('localTab').setAttribute('aria-pressed','true');last='';refresh();
    window.scrollTo(0,0);
  }
  function hide(){
    shown=false;show('androidLocal',false);$('localTab').setAttribute('aria-pressed','false');
  }
  async function importRelease(file){
    const id=fileId;fileId='';
    if(!file)return;
    if(file.size>1024)throw Error('请选择本次委托的 .release。');
    const row=call('state').rows.find(r=>r.id===id&&r.stage==='locked');
    if(!row)throw Error('委托已变化。');
    const raw=(await file.text()).trim();
    await PactWire.verifyReply(request(row,true),raw);
    call('inbox',row.id,raw);info('离线许可验证通过，请确认解锁。');
  }
  function row(r,state,contacts) {
    const element=document.createElement('div');
    element.className='entry phone-lock';
    const title=document.createElement('b'),caption=document.createElement('small'),detail=document.createElement('small');
    const body=document.createElement('div'),tools=document.createElement('div');
    tools.className='actions';title.textContent=r.label.replace(/^Android · /,'');
    caption.textContent=r.pkg+' · '+r.id.slice(0,8);
    body.append(title,caption,detail);element.append(body,tools);
    const draft=['draft','ready'].includes(r.stage);
    const active=!draft;
    const req=request(r,active);
    const prior=box.latest(req.raw),waiting=prior&&['waiting','queued'].includes(prior.state);
    const available=state.usage&&state.overlay;
    if(r.stage==='permitted'||r.stage==='ready'){
      const label=active?'确认解锁':'确认锁定';
      detail.textContent=active?'已收到解锁许可，确认前仍保留防护。':'朋友已保管密钥，请在本机确认。';
      const ok=action(label,()=>call(active?'unlock':'lock',r.id),'primary');
      ok.disabled=!active&&(!available||!r.present);
      tools.append(ok);
    }else{
      let message=active?'已锁定 · 识别原签名的重装应用':'尚未锁定 · 选择朋友保管';
      if(waiting)message=prior.state==='queued'?'等待联网发送':'等待「'+prior.alias+'」回复';
      if(prior?.state==='denied')message='朋友已拒绝本次申请，可稍后重试。';
      if(!waiting){
        const eligible=linkFor(r,contacts);
        if(eligible.length){
          const select=document.createElement('select');
          select.setAttribute('aria-label','选择保管设备');
          for(const c of eligible)select.add(new Option(c.alias+' · '+c.peer.slice(0,6),c.id));
          if(eligible.length>1)tools.append(select);
          tools.append(action(active?'申请解锁':'邀请保管',async()=>{
            const c=eligible.find(p=>p.id===select.value);
            if(!c)throw Error('请先选择设备。');
            if(!await askDecision(active?'向「'+c.alias+'」申请解锁？':'交给「'+c.alias+'」保管？',r,
                active?'收到许可后仍需你在本机确认。':'对方仅收到应用名称和委托编号。你确认后才开始锁定。',
                active?'发送申请':'确认委托'))return;
            if(!call('state').rows.some(x=>x.id===r.id&&x.stage===r.stage))throw Error('委托已变化。');
            await box.request(req.raw,c.id);
          },'primary'));
        }else{
          tools.append(action('打开朋友设备',()=>mode(true),'primary'));
          message=active?'请重新绑定原设备，或导入离线许可。':'先与一台朋友设备配对，再发出邀请。';
        }
      }
      if(active)tools.append(action('导入离线许可',()=>{fileId=r.id;$('phoneRelease').click();},'plain'));
      detail.textContent=message;
    }
    if(draft)tools.append(action('取消委托',async()=>{
      if(!await askDecision('取消这次委托？',r,'将忽略这次邀请的后续回复，不影响已有配对。','取消委托'))return;
      if(waiting)await box.withdraw(prior.id);
      call('drop',r.id);
    },'plain'));
    if(!r.present)detail.textContent+=' · 当前未安装或签名不匹配';
    if(active&&!state.running)detail.textContent+=' · 后台防护已暂停';
    return element;
  }
  function draw(state){
    const rows=state.rows.filter(r=>r.stage!=='done');
    const permits=rows.filter(r=>r.stage==='permitted').length;
    const updates=rows.filter(r=>r.stage==='ready'||r.stage==='permitted').length;
    const active=rows.filter(r=>r.stage==='locked'||r.stage==='permitted').length;
    set('localTab','锁本机'+(updates?' · '+updates:''));
    if(!shown)return;
    const contacts=Object.values(box.data.contacts).filter(c=>c.active);
    const data=JSON.stringify([state,contacts,rows.map(r=>box.latest(request(r,!['ready','draft'].includes(r.stage)).raw)?.state)]);
    if(last===data)return;
    last=data;
    const available=state.usage&&state.overlay;
    const ok=available&&(!active||state.running);
    set('pairState',!available?'需要授权':active?(ok?'防护运行中':'防护已暂停'):'可以锁定');
    $('pairState').classList.toggle('ok',ok);
    set('heroTitle',permits?'等待确认解锁':active?'已委托 '+active+' 个应用':'锁定本机应用');
    set('heroText','选择要限制的应用，交给朋友保管。重装后仍识别包名和签名相同的应用。');
    show('phonePermissions',!ok);
    show('phoneUsage',!state.usage);show('phoneOverlay',!state.overlay);
    show('phoneRetry',available&&active>0&&!state.running);
    set('phonePermissionTitle',available?'恢复后台防护':'允许本机拦截');
    show('phoneRecords',rows.length>0);
    $('phoneRows').replaceChildren(...rows.map(r=>row(r,state,contacts)));
  }
  async function sync(){
    if(syncing){again=true;return;}
    if(!box.data)return;
    syncing=true;
    try{
      let state=call('state'),changed=false;
      for(const r of state.rows){
        if(r.stage==='done'){
          await box.released(r.id);
          call('retire',r.id);changed=true;info('已解锁，可正常使用该应用。');
          continue;
        }
        if(!['draft','locked'].includes(r.stage))continue;
        const release=r.stage==='locked',req=request(r,release);
        const item=box.latest(req.raw);
        const raw=release&&box.data.grants[r.id]?.raw||(item?.state==='accepted'?item.reply:null);
        if(!raw)continue;
        await PactWire.verifyReply(req,raw);
        call('inbox',r.id,raw);changed=true;
      }
      if(changed)state=call('state');
      draw(state);
      const active=state.rows.filter(r=>['locked','permitted'].includes(r.stage));
      const tag=JSON.stringify([active.map(r=>r.id),Object.values(box.data.contacts).filter(c=>c.active).map(c=>c.id),
        Math.floor(PactDevice.now()/86400)]);
      if(tag!==lastReport){
        if(active.length)await box.reportLocks(active.map(r=>({id:r.id,lockedRaw:request(r,true).raw})));
        lastReport=tag;
      }
    }catch(error){info(error.message||'无法核对本机防护。',true);}
    finally{syncing=false;if(again){again=false;refresh();}}
  }
  function refresh(){clearTimeout(timer);timer=setTimeout(sync,60);}
  function listApps(){
    const search=$('appFilter').value.toLowerCase();
    const choices=cache.filter(a=>(a.name+' '+a.pkg).toLowerCase().includes(search));
    $('phoneApps').replaceChildren(...choices.map(a=>{
      const el=action(a.name,async()=>{
        $('appDialog').close();call('draft',a.pkg);
        info('已选择「'+a.name+'」，确认锁定前可以取消。');
      });
      const pkg=document.createElement('small');pkg.textContent=a.pkg;el.append(pkg);return el;
    }));
    show('noPhoneApps',choices.length===0);
  }
  $('appFilter').oninput=listApps;
  $('closeAppDialog').onclick=()=>$('appDialog').close();
  $('choosePhoneApp').onclick=()=>perform(()=>{
    const taken=new Set(call('state').rows.map(r=>r.pkg));
    cache=call('apps').apps.filter(a=>!taken.has(a.pkg)).sort((a,b)=>a.name.localeCompare(b.name,'zh-CN'));
    $('appFilter').value='';listApps();$('appDialog').showModal();
  });
  for(const [id,op] of [['phoneUsage','usage'],['phoneOverlay','overlay'],['phoneRetry','retry']]){
    $(id).onclick=()=>perform(()=>{call(op);if(op==='retry')setTimeout(refresh,1000);});
  }
  $('phoneRelease').onchange=e=>{
    const file=e.target.files[0];e.target.value='';perform(()=>importRelease(file));
  };
  $('localTab').onclick=open;show('localTab',true);
  document.body.classList.add('with-local');
  window.addEventListener('open-pact-local',open);
  window.addEventListener('refresh-pact-local',refresh);
  window.addEventListener('focus',refresh);
  return {refresh,hide};
}
