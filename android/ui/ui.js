'use strict';
const $=id=>document.getElementById(id), show=(id,v)=>$(id).hidden=!v;

// Use the same deliberate, cancel-by-default choice in every companion.
function askDecision(title,item,detail,action){
  const box=$('decision'),subject=item?item.label+' · '+item.id.slice(0,8):'';
  if(box.open)return Promise.resolve(false);
  if(!box.showModal)return Promise.resolve(confirm([title,subject,detail].filter(Boolean).join('\n')));
  $('decisionTitle').textContent=title;
  $('decisionSubject').textContent=subject;
  show('decisionSubject',!!subject);
  $('decisionDetail').textContent=detail;
  $('agree').textContent=action;
  box.returnValue='';
  $('decline').onclick=()=>box.close('cancel');
  $('agree').onclick=()=>box.close('agree');
  return new Promise(resolve=>{
    box.addEventListener('close',()=>{
      $('decisionSubject').textContent='';
      resolve(box.returnValue==='agree');
    },{once:true});
    box.showModal();
  });
}
function dismissDecision(){
  if($('decision').open)$('decision').close('cancel');
}

// Android uses the system document picker. The test host captures a local
// download. This function never sends a file.
function save(item){
  const name='Pact-'+item.id.slice(0,8)+'.'+item.ext;
  if(window.PactMac?.saveDocument)return window.PactMac.saveDocument(name,item.raw);
  if(window.AndroidPact){AndroidPact.save(name,item.raw);return;}
  if(window.webkit?.messageHandlers?.pact){
    window.webkit.messageHandlers.pact.postMessage({name,raw:item.raw});return;
  }
  const a=document.createElement('a');
  a.href=URL.createObjectURL(new Blob([item.raw],{type:'application/octet-stream'}));
  a.download=name;
  a.click();
  setTimeout(()=>URL.revokeObjectURL(a.href),30000);
}

const closeOfflineFile=(()=>{
  let current,selection=0;
  function note(message='',error=false){
    $('note').textContent=message;
    $('note').className=error?'err':'';
    show('note',!!message);
  }
  function display(item){
    current=item;
    $('title').textContent=item?.label||'';
    $('desc').textContent=item?'委托 '+item.id.slice(0,8)+' · .'+item.ext:'';
    show('emptyFile',!item);show('item',!!item);
    show('sign',item?.ext==='pkey');
    $('receipt').disabled=$('release').disabled=false;
    note();
  }
  function close(){
    selection++;
    $('file').value='';
    display(null);
  }
  $('choose').onclick=()=>$('file').click();
  $('forget').onclick=close;
  $('file').onchange=async e=>{
    const file=e.target.files[0];
    e.target.value='';
    if(!file)return;
    const ticket=++selection;
    try{
      if(file.size>8192)throw Error('文件超过大小限制。');
      const item=PactWire.parse(await file.text());
      if(ticket===selection)display(item);
    }catch(error){if(ticket===selection)note(error.message,true);}
  };
  $('save').onclick=async()=>{
    if(!current)return;
    try{note(await save(current)===false?'已取消保存。':'请确认文件副本已保存到安全位置。');}
    catch(error){note(error.message,true);}
  };
  for(const type of ['receipt','release']){
    $(type).onclick=async()=>{
      const item=current;
      if(item?.ext!=='pkey')return;
      const release=type==='release';
      const accepted=await askDecision(release?'同意朋友解锁？':'确认保管这份密钥？',item,
        release?'请核对程序和委托编号。许可交给朋友后无法撤回。':'请先保存并备份私钥。朋友收到回执后可以锁定程序。',
        release?'签发解锁许可':'签发保管回执');
      if(!accepted||current!==item)return;
      $('receipt').disabled=$('release').disabled=true;
      try{
        const signed=await PactWire.sign(item,type);
        if(item!==current)return;
        if(await save(signed)===false){note('已取消保存。');return;}
        note('请确认 .'+signed.ext+' 文件已保存。只将这份'+signed.label+'交给朋友。');
      }catch(error){if(item===current)note(error.message,true);}
      finally{if(item===current)$('receipt').disabled=$('release').disabled=false;}
    };
  }
  return close;
})();

// Manual and first-lock invitations share one dialog. No remote request
// is made until the user chooses the GitHub button in the dialog.
function showStarPrompt(){
  const box=$('starPrompt');
  if(box.open)return;
  box.returnValue='';
  box.showModal();
}
(()=>{
  const box=$('starPrompt'),project='https://github.com/Sloan-Yang/PactLock';
  $('starEntry').onclick=async()=>{
    if(window.PactMac?.star)await window.PactMac.star('prompt');
    showStarPrompt();
  };
  $('starSkip').onclick=()=>box.close('skip');
  box.onclick=e=>{
    const r=box.getBoundingClientRect();
    if(e.target===box&&(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom))box.close('skip');
  };
  $('starProject').onclick=()=>{
    box.close('open');
    if(window.PactMac?.star)window.PactMac.star(true).catch(()=>alert('请在浏览器中打开 '+project));
    else if(window.AndroidPact?.openProject)AndroidPact.openProject();
    else if(window.webkit?.messageHandlers?.pact)window.webkit.messageHandlers.pact.postMessage({action:'open-project'});
    else window.open(project,'_blank','noopener,noreferrer');
  };
  box.onclose=()=>{
    if(box.returnValue!=='open'&&window.PactMac?.star)window.PactMac.star(false).catch(()=>{});
  };
})();
