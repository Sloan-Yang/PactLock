'use strict';
const $=id=>document.getElementById(id);
const label={registered:'首次联网设备',visitors:'官网每日访客',views:'官网浏览量',downloads:'下载请求',active:'活跃设备',paired:'首次配对设备',pairs:'新增配对',locks:'成功锁定',first_locks:'首次上报锁定的设备'};
const platforms={windows:'Windows',macos:'macOS',android:'Android'};
const number=n=>n.toLocaleString('zh-CN');
const ratio=(n,d)=>d?(n*100/d).toFixed(1)+'%':'—';
const sum=(items,key)=>items.reduce((n,x)=>n+(x[key]||0),0);
const el=(name,text)=>{const node=document.createElement(name);node.textContent=text;return node;};
let stats,series=[],loading=false;
for(const [key,text] of Object.entries(label))$('metric').add(new Option(text,key));
async function api(action,body){
  const res=await fetch('/admin/'+action,{method:'POST',body,cache:'no-store',redirect:'error'});
  if(res.status===401){
    clear();
    throw Error(action==='login'?'登录码已过期或已使用，请获取新码。':'');
  }
  if(!res.ok)throw Error(res.status===429?'操作频繁，请稍后再试。':'服务暂不可用，请稍后重试。');
  return res.json();
}
function clear(){
  stats=null;series=[];$('board').hidden=$('exit').hidden=true;$('login').hidden=false;
  for(const id of ['cards','trend','versions','downloads','funnel','readout','stamp'])$(id).replaceChildren();
  $('code').value='';$('code').focus();
}
async function update(login){
  if(loading)return;
  loading=true;$('refresh').disabled=$('days').disabled=true;$('message').textContent='';
  try{
    if(login){
      const code=$('code').value.trim();$('code').value='';
      await api('login',code);
    }
    stats=await api('report',$('days').value);
    $('board').hidden=$('exit').hidden=false;$('login').hidden=true;
    render();if(!$('github').dataset.done)void github();
  }catch(e){
    $('message').textContent=e.message;
    if(!stats)clear();
    else $('days').value=String(series.length);
  }finally{loading=false;$('refresh').disabled=$('days').disabled=false;}
}
$('login').onsubmit=e=>{e.preventDefault();void update(true);};
$('exit').onclick=async()=>{
  if(loading)return;
  try{await api('logout','');clear();$('message').textContent='已退出登录';}
  catch{$('message').textContent='未能退出，请检查网络并重试。';}
};
$('refresh').onclick=$('days').onchange=()=>update(false);
window.addEventListener('pageshow',e=>{if(e.persisted){clear();void update(false);}});
function row(parent,name,value,max,hint=''){
  const div=el('div','');div.className='row';
  div.append(el('span',name),el('b',number(value)+hint));parent.append(div);
  if(max!==null){
    const bar=el('meter','');bar.max=Math.max(max,1);bar.value=value;bar.setAttribute('aria-label',name);parent.append(bar);
  }
}
function card(title,value,desc){
  const item=el('article','');
  item.append(el('div',title),el('strong',number(value)),el('small',desc));$('cards').append(item);
}
function render(){
  const {start,today,updated,since,items,rows,eligible,retained}=stats;
  const hits=items.filter(x=>['click','link','qr'].includes(x.kind));
  const total=k=>sum(rows,k);
  const count=kind=>sum(hits.filter(x=>x.kind===kind),'hits');
  const downloads=sum(hits,'hits');
  const byDay=new Map(rows.map(x=>[x.day,x]));
  series=[];
  for(let t=Date.parse(start);t<=Date.parse(today);t+=86400000){
    const day=new Date(t).toISOString().slice(0,10);
    const point={day,...byDay.get(day),downloads:sum(hits.filter(x=>x.day===day),'hits')};
    for(const key in label)point[key]??=day<since?null:0;
    if(day<since)point.downloads=null;
    series.push(point);
  }
  const last=series.at(-1);
  $('stamp').textContent=start+' 至 '+today+' · 北京时间 '+updated.slice(11,16)+' 更新';
  $('baseline').textContent='从 '+since+' 开始统计。更早的注册和配对仅来自迁移时仍保留的记录。其余指标未追溯。';
  $('cards').replaceChildren();
  card('首次联网设备',total('registered'),'今日新增 '+last.registered+' 台');
  card('官网下载请求',downloads,'含扫码与固定链接 · 今日 '+last.downloads);
  card('首次配对设备',total('paired'),'共新增 '+total('pairs')+' 组配对');
  card('成功锁定次数',total('locks'),'自愿分享 · 首报 '+total('first_locks')+' 台');
  card('今日独立访客',last.visitors,'期间共 '+total('visitors')+' 访客人日');
  card('官网浏览量',total('views'),'今日 '+last.views+' 次浏览');
  card('今日活跃设备',last.active,'含前台及后台同步');
  card('第 7 日留存率',ratio(retained,eligible),eligible?retained+' / '+eligible+' 台设备返回':'暂无完整观察期样本');
  const flow=$('funnel');flow.replaceChildren();
  row(flow,'官网访客人日',total('visitors'),total('visitors'));
  row(flow,'点击下载的访客人日',total('clickers'),total('visitors'),' · '+ratio(total('clickers'),total('visitors')));
  row(flow,'首次联网设备',total('registered'),total('registered'));
  row(flow,'其中已配对',total('cohort_paired'),total('registered'),' · '+ratio(total('cohort_paired'),total('registered')));
  const channels=$('downloads');channels.replaceChildren();
  for(const [key,name] of Object.entries(platforms))row(channels,name,sum(hits.filter(x=>x.platform===key),'hits'),downloads);
  row(channels,'官网按钮',count('click'),null);
  row(channels,'固定链接 / 二维码',count('link')+' / '+count('qr'),null);
  const v=$('versions');v.replaceChildren();
  const versions=new Map();
  for(const x of items.filter(x=>x.kind==='version')){
    const key=platforms[x.platform]+' · '+x.version;
    versions.set(key,(versions.get(key)||0)+x.hits);
  }
  const reports=[...versions.values()].reduce((a,b)=>a+b,0);
  if(!reports)v.append(el('p','暂无用户分享版本数据。'));
  for(const [key,n] of [...versions].sort((a,b)=>b[1]-a[1]))row(v,key,n,reports,' · '+ratio(n,reports));
  chart();
}
function chart(){
  if(!stats||!series.length)return;
  const key=$('metric').value,values=series.map(r=>r[key]);
  const w=Math.max($('trend').clientWidth,250),height=218;
  const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
  svg.setAttribute('viewBox','0 0 '+w+' '+height);
  function draw(tag,attrs,text=''){
    const node=document.createElementNS(svg.namespaceURI,tag);
    for(const [k,v] of Object.entries(attrs))node.setAttribute(k,v);
    node.textContent=text;svg.append(node);return node;
  }
  const max=Math.max(4,Math.ceil(Math.max(...values)/4)*4),left=16+String(max).length*8;
  const step=(w-left-20)/(series.length-1),x=i=>left+i*step,y=v=>184-v/max*164;
  const describe=i=>series[i].day+' · '+label[key]+' '+(values[i]===null?'未统计':number(values[i]));
  for(let i=0;i<=4;i++){
    const v=i*max/4;
    draw('line',{x1:left,x2:w-16,y1:y(v),y2:y(v)});
    draw('text',{x:left-9,y:y(v)+4,'text-anchor':'end'},v);
  }
  const path=[];
  values.forEach((v,i)=>{
    if(v===null)return;
    path.push((path.length&&values[i-1]!=null?'L':'M')+x(i)+' '+y(v));
    if(series.length<=30||i===values.length-1||values[i-1]==null||values[i+1]==null)draw('circle',{cx:x(i),cy:y(v),r:4});
  });
  draw('path',{d:path.join(' ')});
  const labels=Math.min(series.length-1,Math.floor((w-left)/68));
  for(let j=0;j<=labels;j++){
    const i=Math.round(j*(series.length-1)/labels);
    draw('text',{x:x(i),y:208,'text-anchor':'middle'},series[i].day.slice(5).replace('-','/'));
  }
  values.forEach((_,i)=>{
    const r=draw('rect',{x:Math.max(left-8,x(i)-step/2),y:2,width:Math.min(w,x(i)+step/2)-Math.max(left-8,x(i)-step/2),height:190,'aria-label':describe(i)});
    r.onpointerdown=r.onpointermove=()=>$('readout').textContent=describe(i);
  });
  $('trend').replaceChildren(svg);$('readout').textContent=describe(values.length-1)+' · 图中空白日期未统计';
}
$('metric').onchange=chart;
new ResizeObserver(chart).observe($('trend'));
async function github(){
  const node=$('github');node.dataset.done='1';
  try{
    const res=await fetch('https://api.github.com/repos/Sloan-Yang/PactLock/releases?per_page=100',{credentials:'omit',referrerPolicy:'no-referrer',signal:AbortSignal.timeout(9000)});
    if(!res.ok)throw Error();
    const releases=(await res.json()).filter(r=>!r.draft&&!r.prerelease);
    const files={'PactLock.exe':'Windows','PactLock-macOS.dmg':'macOS','PactLock-Android.apk':'Android'};
    node.replaceChildren();
    for(const [file,name] of Object.entries(files)){
      const counts=releases.map(r=>sum(r.assets.filter(a=>a.name===file),'download_count'));
      row(node,name,counts.reduce((a,b)=>a+b,0),null,' · 最新版 '+(counts[0]||0));
    }
    node.append(el('small','最近 '+releases.length+' 个正式版 · 最新 '+(releases[0]?.tag_name||'—')));
  }catch{node.textContent='暂时无法读取 GitHub，点击刷新重试。';delete node.dataset.done;}
}
$('csv').onclick=()=>{
  const lines=[['日期',...Object.values(label)],...series.map(r=>[r.day,...Object.keys(label).map(k=>r[k])])];
  const url=URL.createObjectURL(new Blob(['\ufeff'+lines.map(r=>r.join(',')).join('\r\n')],{type:'text/csv;charset=utf-8'}));
  const a=el('a','');a.href=url;a.download='PactLock-'+stats.start+'-'+stats.today+'.csv';a.click();
  setTimeout(()=>URL.revokeObjectURL(url),1000);
};
void update(false);
