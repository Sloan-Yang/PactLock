'use strict';
(()=>{
  const mac=window.PactMac,pair=window.PactPairing;
  const text=(name,value)=>{$(name).textContent=value;};
  const states={
    draft:['等待保管','邀请朋友保管','首次使用须配对，之后可直接邀请。朋友同意后，回执会自动送达。','邀请朋友保管'],
    offline:['等待回执','导入朋友的回执','请把 .pkey 交给朋友并移除本机副本，再导入对方发回的 .receipt。若密钥已丢失，可重新生成。','导入回执并锁定'],
    ready:['已收到回执','朋友已保管密钥','请先退出此应用。确认后将限制当前账户启动它，重启后仍然有效。','确认锁定'],
    locking:['待复核','锁定操作需要继续','上次操作没有完成。将再次核对原文件和回执，确认启动权限。','继续锁定'],
    locked:['已锁定','离线解锁','请朋友用原来的 .pkey 签发许可，再导入朋友发来的 .release 文件。','导入解锁许可'],
    permitted:['已收到许可','朋友已同意解锁','已验证解锁签名，确认后将恢复这份应用的启动权限。','确认解锁'],
    unlocking:['待复核','解锁操作需要继续','上次操作没有完成。将再次核对原文件和解锁许可。','继续解锁']
  };
  let state={items:[]},current=null,busy=false,view='local',returnAfterAction=false;
  $('macSubbar').append($('modeTabs'));
  function note(value='',error=false){
    text('macNote',value);$('macNote').className=error?'err':'';show('macNote',!!value);
  }
  function tabs(next){
    view=next;
    show('macRegenerate',false);
    if(next==='local')$('macDiscard').before($('macRegenerate'));
    $('macOwner').setAttribute('aria-pressed',String(next!=='friend'));
    $('macFriend').setAttribute('aria-pressed',String(next==='friend'));
    show('macSubbar',next!=='local');
    show('macBack',next==='invite');
    show('macLocal',next==='local');show('macFoot',next==='local');
    if(next==='local'){show('offline',false);show('remote',false);show('modeTabs',false);}
  }
  function mailStatus(item){
    if(!item||!['draft','locked'].includes(item.phase))return null;
    const release=item.phase==='locked',what=release?'解锁许可':'保管回执';
    const state=pair.localStatus(item.id,release);
    if(state==='accepted')return ['已收到'+what,'朋友已回复，请查看签名','在本机核对回复后，仍需你确认才能更改应用权限。','查看'+what,true];
    if(state==='queued')return ['等待发送','申请已保存在本机','连接恢复后将自动发送，无需再次提交。','查看申请',false];
    if(state==='waiting')return ['等待回复','申请已发送','等待朋友确认。关闭应用后，重新打开会同步未过期的回复。','查看申请',false];
    if(state==='denied')return ['朋友已拒绝','本次申请已被拒绝','应用权限未改变。请与朋友沟通后再试。','重新申请',true];
    if(state==='expired')return ['申请已过期','上次申请已过期','新的申请仍需要朋友确认。','重新申请',false];
    if(release&&item.lockedRaw)return ['已锁定','朋友可以直接为你解锁',
      '朋友在「我代管的程序」点「给朋友解锁」后，本机会自动恢复应用。你也可以主动发送申请。','申请解锁'];
    return null;
  }
  function render(id){
    current=state.items.find(x=>x.id===id)||state.items[0]||null;
    const phase=current?.phase;
    const [status,title,description,button]=mailStatus(current)||states[phase]||
      ['尚未选择','选择要锁定的应用','选择当前账户拥有的第三方 .app 应用。选择后还要经过朋友保管和你的确认。','选择应用'];
    text('pairState',status);
    $('pairState').classList.toggle('ok',phase==='locked'||phase==='ready');
    text('heroTitle',current?current.label:'锁定本机程序');
    text('heroText',current?current.bundle:'选择一个应用，把解锁权交给信任的人。');
    show('macToolbar',!!current);
    $('macApps').replaceChildren(...state.items.map(item=>new Option(item.label+' · '+(mailStatus(item)||states[item.phase])[0],item.id)));
    if(current)$('macApps').value=current.id;
    text('macHeading',title);text('macDescription',description);text('macAction',button);
    show('macLinks',['draft','offline','ready','locked'].includes(phase));
    show('macFile',phase==='draft'||phase==='locked'&&!!current.lockedRaw);
    const requested=phase==='draft'&&!!mailStatus(current);
    show('macRegenerate',requested||phase==='offline'||phase==='ready');
    if(requested)show('macFile',false);
    text('macFile',phase==='locked'?'导入解锁许可文件':'导出 .pkey 文件');
    show('macDiscard',['draft','offline','ready'].includes(phase));
    const saved=state.trial?.phase==='locked',passed=state.trial?.phase==='passed';
    text('macTrialLabel',passed?'测试通过':saved?'保管成功':'首次使用？');
    text('macTrialDescription',passed?'朋友的许可已通过验证，未更改应用权限。':saved?
      '请朋友同意测试解锁，不会改动应用。':'和朋友试一次保管与解锁，不会锁定应用。');
    text('macTrial',saved?'申请测试解锁':passed?'再次测试':'测试异地配对');
    const trialMail=mailStatus(state.trial);
    if(trialMail){
      text('macTrialLabel',trialMail[0]);text('macTrialDescription',trialMail[2]);text('macTrial',trialMail[3]);
    }
    $('macOwner').classList.toggle('unread',state.items.some(item=>mailStatus(item)?.[4])||!!trialMail?.[4]);
    if(state.invalid)note('部分委托记录异常，已保留原文件。请核对本机记录。',true);
  }
  async function home(id=current?.id,notification=''){
    pair.open(null);tabs('local');note(notification);
    state=await mac.localState();
    await report();
    if(!state.invalid){
      const active=state.items.filter(x=>x.phase==='draft').map(x=>x.id);
      pair.keepDrafts(active).catch(()=>note('无法更新待发申请，请重新打开应用后检查连接。',true));
    }
    render(id);
  }
  async function report(){
    if(state.invalid)return;
    try{
      await pair.reportLocks(state.items);
      // A completed record stays on disk until the acknowledgement is in
      // the durable outbox, including across a quit or loss of connectivity.
      for(const id of state.completed||[]){
        await pair.released(id);
        await mac.finish(id);
      }
      state.completed=[];
    }catch{note('本机状态已保留，请检查配对连接后重试同步。',true);}
  }
  const failed=new Set();
  let draining=false;
  async function drain(){
    if(draining||busy||pair.active())return;
    draining=true;
    try{
      for(const permit of pair.pendingGrants()){
        if(busy||pair.active())break;
        if(failed.has(permit.raw)||!state.items.some(x=>x.id===permit.id&&x.lockedRaw))continue;
        await run(async()=>{
          let result;
          try{result=await mac.releaseFromFriend(permit.id,permit.raw);}
          catch(e){failed.add(permit.raw);throw e;}
          if(result?.phase!=='released')return;
          state=await mac.localState();
          await report();
          if(view==='local'||view==='invite'&&current?.id===permit.id){
            pair.open(null);tabs('local');render(current?.id);
            note('朋友已为你解锁 '+result.label+'。');
          }
        });
      }
    }finally{draining=false;}
  }
  async function leave(){
    if(pair.active())throw Error('请先完成当前的文件操作。');
    return true;
  }
  async function run(action){
    if(busy)return;
    busy=true;note();
    const controls=[...document.querySelectorAll('#macLocal button,#macApps,#macTabs button,#macBack,#macRegenerate')];
    for(const el of controls)el.disabled=true;
    try{await action();}
    catch(err){
      const detail=err.message.split('Error: ').at(-1);
      if(view==='local'){
        try{state=await mac.localState();render(current?.id);}catch{}
        note(detail,true);
      }else{
        text('pairNote',detail);show('pairNote',true);
      }
    }finally{
      busy=false;
      for(const el of controls)el.disabled=false;
      if(returnAfterAction){
        returnAfterAction=false;
        if(view==='invite')queueMicrotask(()=>run(()=>home()));
      }
      queueMicrotask(drain);
    }
  }
  async function pick(){
    const selected=await mac.pickApp();
    if(selected)await home(selected.id);
  }
  async function invite(id){
    const raw=await mac.invite(id);
    pair.open(raw);tabs('invite');
    if(id===current?.id&&current.phase==='draft'){
      $('macSubbar').append($('macRegenerate'));
      show('macRegenerate',true);
    }
  }
  async function apply(item){
    const changed=await mac.apply(item.id);
    await home(item.id,changed?.phase==='released'?item.label+' 已解锁。':changed?'锁定已生效。':'已取消，未更改应用权限。');
    if(changed?.offerStar)showStarPrompt();
  }
  async function imported(){
    const item=await mac.importReply(current.id);
    if(item)await apply(item);
  }
  $('macApps').onchange=()=>{note();render($('macApps').value);};
  $('macOwner').onclick=$('macBack').onclick=()=>run(async()=>{
    if(view==='local'||await leave())await home();
  });
  $('macFriend').onclick=()=>run(async()=>{
    if(view!=='friend'&&await leave()){pair.open(null);tabs('friend');}
  });
  let lastMail='';
  window.addEventListener('pact-mail',()=>{
    queueMicrotask(drain);
    const items=state.items.concat(state.trial||[]);
    const change=items.map(item=>[item.id,mailStatus(item)?.[0]].join('/')).join(',');
    if(change===lastMail)return;
    lastMail=change;
    // Opening an invitation paints the remote panel synchronously before the
    // tab change finishes. Its connection label belongs to that panel.
    if(view==='local'&&$('remote').hidden)render(current?.id);
    else $('macOwner').classList.toggle('unread',items.some(item=>mailStatus(item)?.[4]));
  });
  setInterval(()=>{if(!busy&&!draining&&!pair.active())report();},60000);
  window.addEventListener('pact-return',()=>{
    if(view!=='invite')return;
    if(busy)returnAfterAction=true;
    else run(()=>home());
  });
  $('macPickMore').onclick=()=>run(pick);
  $('macTrial').onclick=()=>run(async()=>{
    const item=['locked','draft'].includes(state.trial?.phase)?state.trial:await mac.testPair();
    await invite(item.id);
  });
  $('macAction').onclick=()=>run(async()=>{
    if(!current)return pick();
    if(current.phase==='locked'&&!current.lockedRaw)return imported();
    if(current.phase==='draft'||current.phase==='locked')return invite(current.id);
    if(current.phase==='offline')return imported();
    await apply(current);
  });
  $('macFile').onclick=()=>run(async()=>{
    if(current.phase==='locked')return imported();
    if(await mac.exportKey(current.id))await home(current.id,'密钥已保存。请通过可信渠道交给朋友。');
  });
  $('macRegenerate').onclick=()=>run(async()=>{
    await leave();
    const next=await mac.regenerate(current.id);
    if(!next)return;
    await home(next.id,'新委托 '+next.id.slice(0,8)+' 已生成。请让朋友只处理这个编号。');
    if(next.phase==='draft')await invite(next.id);
  });
  $('macDiscard').onclick=()=>run(async()=>{await mac.discard(current.id);await home();});
  tabs('local');
  run(()=>home());
})();
