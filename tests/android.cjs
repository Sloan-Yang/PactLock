'use strict';
// Run only with an isolated API and a fresh Android 15 emulator (AOSP,
// English system UI). Uses the installed APK, including DocumentsUI. Does not
// enable WebView debugging, read .pkey bytes or click through permissions.
const {execFileSync}=require('node:child_process');
const assert=require('node:assert/strict');
const {randomBytes}=require('node:crypto');
const {chromium}=require('playwright');
const {openMock,setup,send,service,errors}=require('./pairing.cjs');
const wire=require('../android/ui/protocol');
const serial=process.env.PACT_ANDROID_SERIAL;
const pkg='org.pactlock';
assert.ok(/^emulator-\d+$/.test(serial||'')&&process.env.PACT_TEST_DSN,
  'Use server/tests/with_service.py and set PACT_ANDROID_SERIAL to a disposable emulator');
const adb=(...args)=>execFileSync('adb',['-s',serial,...args.map(String)],
  {encoding:'utf8',maxBuffer:4e6,timeout:20000}).trim();
const shell=(...args)=>adb('shell',...args);
const start=()=>{
  shell('am','force-stop',pkg);
  shell('am','start','-W','-n',pkg+'/.MainActivity');
};
function tree(){
  const xml=adb('exec-out','uiautomator','dump','/dev/tty');
  const rows=[];
  for(const match of xml.matchAll(/<node\b[^>]+>/g)){
    const attr=Object.fromEntries([...match[0].matchAll(/([\w-]+)="([^"]*)"/g)].map(m=>[m[1],m[2]]));
    const [x,y,right,bottom]=attr.bounds.match(/-?\d+/g).map(Number);
    rows.push({name:attr.text||attr['content-desc'],id:attr['resource-id'].split('/').pop(),
      kind:attr.class.split('.').pop(),app:attr.package,
      x:Math.floor((x+right)/2),y:Math.floor((y+bottom)/2),visible:right>x&&bottom-y>12});
  }
  return rows;
}
function find(test,{last=false,tap=false,system=false}={}){
  const {width,height}=size;
  let dir=1,list;
  for(let i=0;i<8;i++){
    list=tree();
    if(list.length<7)continue; // WebView enables its accessibility tree on demand.
    const candidates=list.filter(n=>test(n)&&
      (system?/^(com\.(android|google\.android)\.documentsui)$/.test(n.app):n.app===pkg));
    const node=last?candidates.at(-1):candidates[0];
    if(node&&(!tap||node.visible)){
      if(tap)shell('input','tap',node.x,node.y);
      return node.name;
    }
    if(!tap||(!node&&!system))continue;
    if(node?.y>0)dir=node.y>height/2?1:-1;
    const pos=p=>Math.round(p*height),x=Math.round(width*.80);
    shell('input','swipe',x,pos(dir>0 ? .73 : .34),x,pos(dir>0 ? .4 : .67),360);
    if(!node||node.y===0)dir*=-1;
  }
  // Never print the actual pairing code, device ID, fingerprint or key filename.
  const visible=(list||[]).filter(n=>n.visible&&n.kind==='Button').map(n=>n.id||n.name.replace(/[a-zA-Z0-9]{4,}/g,'…'));
  throw Error('Missing emulator element '+String(test)+' buttons='+visible.join(','));
}
const button=(value,last=false)=>find(n=>n.name===value&&n.kind==='Button',{tap:true,last});
const text=pattern=>find(n=>pattern.test(n.name));
let size;
async function exercise(browser){
  const [w,h]=shell('wm','size').match(/\d+x\d+/)[0].split('x').map(Number);
  size={width:w,height:h};
  const id=randomBytes(28).toString('hex'),label=Buffer.from('PactLock 配对测试').toString('base64');
  const raw=['Pact1-request',id,label].join('|');
  const owner=await setup(browser,undefined,true);
  await openMock(owner,raw);
  start();
  const identity=text(/^本机设备 · /);
  text(/^实时在线$/);
  button('生成配对码');
  const code=text(/^[A-HJ-NP-Z2-9]{4}( [A-HJ-NP-Z2-9]{4}){2}$/);
  await owner.fill('#joinCode',code);
  await owner.click('#join');await owner.waitForSelector('#approve');
  const fingerprint=text(/^[A-F0-9]{4}( [A-F0-9]{4}){3}$/);
  assert.ok((await owner.textContent('#fingerprint'))===fingerprint);
  await owner.click('#approve');
  button('指纹一致，确认绑定');
  await owner.waitForSelector('#contacts');
  console.log('PASS Android WebView, WebSocket, one-use code and both device proofs');
  shell('am','force-stop',pkg);
  await send(owner);
  await owner.waitForFunction(()=>document.querySelector('#ownerTitle').textContent.includes('等待「'));
  start();
  text(/待处理申请/);
  assert.ok(identity===text(/^本机设备 · /));
  if(shell('dumpsys','package',pkg).includes('android.permission.POST_NOTIFICATIONS: granted=true')){
    assert.ok(/NotificationRecord[^\n]*pkg=org\.pactlock/.test(shell('dumpsys','notification')));
    console.log('PASS Android system notification');
  }
  button('保存密钥并回传回执');
  find(n=>/^(save|保存)$/i.test(n.name)&&n.kind==='Button',{tap:true,system:true});
  await owner.waitForFunction(()=>window.nativeReplies.length===1);
  const receipt=await owner.evaluate(()=>window.nativeReplies[0].raw);
  await wire.verifyReply(wire.request(raw),receipt);
  console.log('PASS Android restart, offline queue, local key save/readback and verified receipt');
  const unlock=['Pact1-unlock',id,label,receipt.split('|')[2]].join('|');
  await owner.evaluate(req=>window.PactPairing.open(req),unlock);
  await send(owner);
  button('拒绝');
  button('拒绝申请');
  await owner.waitForFunction(()=>document.querySelector('#ownerTitle').textContent.includes('已拒绝'));
  assert.equal(await owner.evaluate(()=>window.nativeReplies.length),1);
  await send(owner);
  button('选择密钥并审核');
  const filename='Pact-'+id.slice(0,8)+'.pkey';
  find(n=>n.name.startsWith(filename),{tap:true,system:true});
  button('同意并签发许可');
  await owner.waitForFunction(()=>window.nativeReplies.length===2);
  await wire.verifyReply(wire.request(unlock),await owner.evaluate(()=>window.nativeReplies[1].raw));
  const real=randomBytes(28).toString('hex'),name=Buffer.from('Example.exe').toString('base64');
  const request='Pact1-request|'+real+'|'+name;
  await owner.evaluate(raw=>window.PactPairing.open(raw),request);
  await send(owner);
  button('直接保管');
  await owner.waitForFunction(()=>window.nativeReplies.length===3);
  const approved=await owner.evaluate(()=>window.nativeReplies[2].raw);
  await wire.verifyReply(wire.request(request),approved);
  const lockedRaw=['Pact1-unlock',real,name,approved.split('|')[2]].join('|');
  shell('am','force-stop',pkg);
  await owner.evaluate(async item=>{
    window.PactPairing.open(null);
    await window.PactPairing.reportLocks([item]);
  },{id:real,lockedRaw});
  start();
  button('给朋友解锁');
  await owner.waitForFunction(()=>window.PactPairing.pendingGrants().length===1);
  await wire.verifyReply(wire.request(lockedRaw),await owner.evaluate(()=>window.PactPairing.pendingGrants()[0].raw));
  text(/许可已发送/);
  await owner.evaluate(id=>window.PactPairing.released(id),real);
  text(/对方已解锁/);
  console.log('PASS Android direct custody across restart, one tap and confirmed release');
  await owner.evaluate(()=>window.PactPairing.open(null));
  await owner.getByRole('button',{name:'解绑',exact:true}).click();await owner.click('#agree');
  await owner.waitForSelector('#contacts',{state:'hidden'});
  assert.deepEqual(errors,[]);
  console.log('PASS Android refusal and explicit approval, owner verifies the original Pact1 signature');
}
(async()=>{
  assert.equal(shell('getprop','ro.kernel.qemu'),'1');
  await service();
  adb('reverse','tcp:18761','tcp:18761');
  const browser=await chromium.launch({headless:true,executablePath:process.env.PACT_BROWSER||undefined});
  try{await exercise(browser);}
  finally{await browser.close();adb('reverse','--remove','tcp:18761');}
})().catch(e=>{console.error(e);process.exitCode=1;});
