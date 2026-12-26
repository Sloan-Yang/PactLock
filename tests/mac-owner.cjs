'use strict';
const fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {pathToFileURL}=require('node:url');
const {spawnSync,execFileSync}=require('node:child_process');
const assert=require('node:assert/strict');
const {chromium,_electron:electron}=require('playwright');
const {setup,observe,bind,send,delivered,errors,screenshot,downloadKey,select,connect}=require('./pairing.cjs');
const wire=require('../android/ui/protocol');

(async()=>{
  const temp=fs.mkdtempSync(path.join(os.homedir(),'PactLock-Owner-'));
  const profile=path.join(temp,'profile');
  const bundle=path.join(temp,'Example.app'),exe=path.join(bundle,'Contents/MacOS/Example');
  const browser=await chromium.launch({headless:true,executablePath:process.env.PACT_BROWSER||undefined});
  let app,owner;
  async function start(){
    const args=['--user-data-dir='+profile];
    if(process.platform==='linux')args.push('--ozone-platform=headless','--disable-gpu');
    if(process.env.PACT_ASAR)args.push(process.env.PACT_ASAR);
    app=await electron.launch({executablePath:process.env.PACT_ELECTRON,args});
    assert.equal(await app.evaluate(({app})=>app.getPath('userData')),profile);
    owner=observe(await app.firstWindow());

    await owner.setViewportSize({width:940,height:740});
    await owner.waitForSelector('#macAction:visible');
    await owner.waitForSelector('#macAction:enabled');
    await app.evaluate(({dialog},fixture)=>{
      dialog.showOpenDialog=async()=>({canceled:false,filePaths:[fixture]});
      dialog.showMessageBox=async()=>({response:0});
    },bundle);
  }
  async function permitLocalConfirmation(){
    await app.evaluate(({dialog})=>{
      dialog.showMessageBox=async(_window,opts)=>({response:opts.defaultId===0&&opts.cancelId===0?1:0});
    });
  }
  async function action(title){
    await owner.locator('#macAction').filter({hasText:title}).click();
    await owner.waitForSelector('#macAction:enabled',{state:'attached'});
    const error=await owner.textContent('#macNote');
    if(await owner.locator('#macNote.err').isVisible())throw Error(error);
  }
  const mode=()=>fs.statSync(exe).mode&0o777;
  const launch=()=>spawnSync(exe,[],{timeout:5000});
  try{
    fs.mkdirSync(path.dirname(exe),{recursive:true});
    fs.writeFileSync(path.join(bundle,'Contents/Info.plist'),`<?xml version="1.0" encoding="UTF-8"?>
      <plist version="1.0"><dict>
      <key>CFBundleExecutable</key><string>Example</string>
      <key>CFBundlePackageType</key><string>APPL</string>
      <key>CFBundleIdentifier</key><string>org.example.pactlocktest</string></dict></plist>`);
    if(process.platform==='darwin'){
      execFileSync('/usr/bin/cc',['-x','c','-','-o',exe],{input:'int main(void){return 23;}'});
      execFileSync('/usr/bin/codesign',['--force','-s','-',bundle]);
      assert.equal(launch().status,23);
    }else fs.writeFileSync(exe,Buffer.from('cffaedfe'+'00'.repeat(80),'hex'));
    fs.chmodSync(exe,0o755);
    await start();
    await app.evaluate(({shell})=>{
      global.starVisits=[];
      shell.openExternal=async url=>{global.starVisits.push(url);};
    });
    await owner.click('#starEntry');
    await owner.waitForSelector('#starPrompt');
    await owner.click('#starSkip');
    assert.deepEqual(await app.evaluate(()=>global.starVisits),[]);
    await owner.click('#starEntry');
    await owner.click('#starProject');
    assert.deepEqual(await app.evaluate(()=>global.starVisits),['https://github.com/Sloan-Yang/PactLock']);
    assert.equal(fs.existsSync(path.join(profile,'star-invite-shown')),false);
    console.log('PASS manual Mac Star opens the project only on explicit confirmation');
    const b=await setup(browser,{width:960,height:800});
    await b.goto(pathToFileURL(require('./local-client.cjs')).href);
    await b.evaluate(()=>{window.showSaveFilePicker=undefined;});
    await action('选择应用');
    assert.equal(await owner.textContent('#heroTitle'),'Example.app');
    await screenshot(owner,'mac-selected');
    const lost=path.join(temp,'lost.pkey');
    await app.evaluate(({dialog},filePath)=>{
      dialog.showSaveDialog=async()=>({canceled:false,filePath});
    },lost);
    await owner.click('#macFile');
    await owner.waitForSelector('#macRegenerate:enabled');
    const original=wire.parse(fs.readFileSync(lost,'utf8'));
    fs.unlinkSync(lost);
    await app.close();app=null;
    await start();
    await owner.click('#macRegenerate');
    await owner.waitForSelector('#macRegenerate:enabled');
    assert.equal(await owner.inputValue('#macApps'),original.id,'cancel preserves the original record');
    await app.evaluate(({dialog},filePath)=>{
      dialog.showSaveDialog=async()=>({canceled:false,filePath});
      dialog.showMessageBox=async(_window,opts)=>({response:opts.buttons.indexOf('导出 .pkey 文件')});
    },lost);
    await owner.click('#macRegenerate');
    await owner.waitForSelector('#macRegenerate:enabled');
    const replacement=wire.parse(fs.readFileSync(lost,'utf8'));
    assert.notEqual(replacement.id,original.id);
    assert.equal(await owner.inputValue('#macApps'),replacement.id);
    assert.equal(mode(),0o755);
    await screenshot(owner,'mac-replaced');
    await permitLocalConfirmation();
    await owner.click('#macRegenerate');
    await owner.waitForSelector('#macSubbar #macRegenerate:enabled');
    assert.ok(fs.existsSync(lost),'switching to remote custody does not delete the exported key');
    const remote=await owner.inputValue('#macApps');
    assert.notEqual(remote,replacement.id);
    await owner.click('#macRegenerate');
    await owner.waitForSelector('#macSubbar #macRegenerate:enabled');
    assert.notEqual(await owner.inputValue('#macApps'),remote);
    await owner.click('#macBack');
    assert.equal(await owner.isVisible('#macRegenerate'),false);
    await app.evaluate(({dialog})=>{dialog.showMessageBox=async()=>({response:0});});
    console.log('PASS Mac lost export, cancel, reissue and switch to a fresh remote request');
    await action('邀请朋友保管');
    await bind(owner,b);
    const ownerDevice=await owner.textContent('#deviceId');
    // Leave a real custodian with the old request, rotate it without
    // unbinding, then have the custodian submit the delayed old reply.
    await send(owner,b);
    const stale=await downloadKey(b);
    await permitLocalConfirmation();
    await owner.click('#macRegenerate');
    await owner.waitForSelector('#macSubbar #macRegenerate:enabled');
    const active=await owner.inputValue('#macApps');
    assert.notEqual(active,stale.key.id);
    assert.equal(await owner.textContent('#deviceId'),ownerDevice);
    await owner.waitForFunction(()=>document.querySelector('#activity').textContent.includes('已停止等待'));
    await select(b,stale.file);
    await b.waitForFunction(()=>document.querySelector('#activity').textContent.includes('已发送'));
    await app.evaluate(({dialog})=>{dialog.showMessageBox=async()=>({response:0});});
    await send(owner,b);
    const {file,key}=await downloadKey(b);
    assert.equal(key.id,active);
    assert.equal(key.label,'Example.app');
    assert.equal(mode(),0o755);
    assert.deepEqual(fs.readdirSync(path.join(profile,'Records')),[active+'.json']);
    console.log('PASS Mac late receipt ignored and the same friend receives the new delegation');
    // Owner quits before the custodian replies. Restart with the same profile.
    await app.close();app=null;
    await select(b,file);
    await b.waitForFunction(id=>[...document.querySelectorAll('#activity .entry')].some(el=>
      el.textContent.includes(id)&&el.textContent.includes('已发送')),active.slice(0,8));
    await start();await action('查看保管回执');
    await delivered(owner,b);
    assert.equal(await owner.textContent('#deviceId'),ownerDevice);
    console.log('PASS Mac offline while a custody receipt is submitted, durable resumption after restart');
    await owner.waitForSelector('#macRegenerate:visible');
    await action('确认锁定');
    assert.equal(mode(),0o755,'cancelled local confirmation does not lock');
    assert.equal(await owner.isVisible('#starPrompt'),false);
    await permitLocalConfirmation();
    await action('确认锁定');
    assert.equal(mode(),0o655);
    assert.equal(await owner.isVisible('#macRegenerate'),false);
    await owner.waitForSelector('#starPrompt:visible');
    await screenshot(owner,'mac-star');
    await owner.keyboard.press('Escape');
    await owner.waitForSelector('#starPrompt',{state:'hidden'});
    assert.ok(fs.existsSync(path.join(profile,'star-invite-shown')));
    if(process.platform==='darwin')assert.equal(launch().error?.code,'EACCES');
    const record=fs.readFileSync(path.join(profile,'Records',key.id+'.json'),'utf8');
    assert.ok(!record.includes(key.raw.split('|').at(-1)));
    console.log('PASS Mac as owner, signed custody, native cancel, lock, no private key on owner');
    await app.close();app=null;
    await start();
    assert.equal(mode(),0o655);
    assert.equal(await owner.textContent('#pairState'),'已锁定');
    assert.equal(await owner.isVisible('#starPrompt'),false);
    await screenshot(owner,'mac-locked');
    await b.reload();
    await action('申请解锁');
    assert.equal(await owner.isVisible('#macRegenerate'),false);
    await connect(owner);await connect(b);
    await send(owner,b);
    let sentAfterCancel=0;
    b.on('request',r=>{if(r.method()==='POST'&&r.url().endsWith('/v2/send'))sentAfterCancel++;});
    await select(b,file,false);
    // Wait for the dialog close handler before opening a new prompt for the same key.
    await b.waitForFunction(()=>document.querySelector('#pairNote').textContent.includes('未签发解锁许可'));
    assert.equal(sentAfterCancel,0);
    assert.equal(await b.isVisible('#inbox'),true);
    assert.equal(mode(),0o655);
    await select(b,file);
    await delivered(owner,b);
    assert.equal(mode(),0o655,'delivery alone must not unlock');
    await permitLocalConfirmation();
    await action('确认解锁');
    assert.equal(mode(),0o755);
    if(process.platform==='darwin')assert.equal(launch().status,23);
    assert.deepEqual(fs.readdirSync(path.join(profile,'Records')),[]);
    console.log('PASS Mac restart, refusal, verified signed permit and local restore');
    // Fresh paired custody takes no file picker on either side. The grant is
    // sent while the owner is offline, without a preceding release request.
    await action('选择应用');
    await action('邀请朋友保管');
    await connect(owner);
    await send(owner,b);
    await b.getByRole('button',{name:'直接保管',exact:true}).click();
    await delivered(owner,b);
    await action('确认锁定');
    assert.equal(mode(),0o655);
    const give=b.getByRole('button',{name:'给朋友解锁',exact:true});
    await give.waitFor();
    await app.close();app=null;
    await b.reload();await connect(b);
    await give.waitFor();
    await screenshot(b,'friend-unlock');
    await give.click();
    await b.getByText(/已发送，等对方设备解锁/).waitFor();
    assert.equal(mode(),0o655);
    await start(); // native confirmations default to Cancel
    await owner.waitForFunction(()=>document.querySelector('#macNote').textContent.includes('朋友已为你解锁'));
    assert.equal(mode(),0o755);
    if(process.platform==='darwin')assert.equal(launch().status,23);
    await b.waitForFunction(()=>document.querySelectorAll('#managedRows .entry small').length>1&&
      !document.querySelector('#managedRows .primary')&&!document.querySelector('#managedRows').textContent.includes('等对方设备解锁'));
    assert.deepEqual(fs.readdirSync(path.join(profile,'Records')),[]);
    console.log('PASS one-click release from persistent local custody, Mac offline delivery and automatic restore');
    await b.reload();
    await b.evaluate(()=>{window.showSaveFilePicker=undefined;});
    await owner.click('#macTrial');
    await connect(owner);await connect(b);
    await screenshot(owner,'mac-invite');
    await send(owner,b);
    await b.getByRole('button',{name:'直接保管',exact:true}).click();
    await delivered(owner,b);
    await owner.waitForFunction(()=>document.querySelector('#macTrialLabel').textContent==='保管成功');
    await screenshot(owner,'mac-trial-saved');
    await b.reload();await connect(b);
    await owner.click('#macTrial');
    await send(owner,b);
    await b.getByRole('button',{name:'同意测试解锁',exact:true}).click();
    await delivered(owner,b);
    await owner.waitForFunction(()=>document.querySelector('#macTrialLabel').textContent==='测试通过');
    await screenshot(owner,'mac-trial-passed');
    assert.deepEqual(fs.readdirSync(path.join(profile,'Records')),[]);
    assert.equal(await owner.isVisible('#starPrompt'),false);
    assert.equal(mode(),0o755);
    await b.getByRole('button',{name:'解绑',exact:true}).click();await b.click('#agree');
    await b.waitForSelector('#contacts',{state:'hidden'});
    assert.deepEqual(errors,[]);
    console.log('PASS Mac pairing rehearsal from the home screen, no files locked');
  }catch(e){
    if(owner)console.log('Dashboard',await owner.evaluate(()=>['macNote','pairNote','networkProblem','pairState','ownerTitle'].map(id=>document.getElementById(id)?.textContent)).catch(()=>'unavailable'),errors);
    throw e;
  }finally{
    if(app)await app.close();
    await browser.close();
    fs.rmSync(temp,{recursive:true,force:true});
  }
})().catch(e=>{console.error(e);process.exitCode=1;});
