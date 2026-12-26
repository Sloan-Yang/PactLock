'use strict';
// Mac as the custodian, optionally against the native Windows fixture.
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const {createInterface}=require('node:readline');
const {chromium,_electron:electron}=require('playwright');
const {openMock,observe,setup,bind,delivered,send,select,errors,screenshot,connect,service}=require('./pairing.cjs');
const wire=require('../android/ui/protocol');

(async()=>{
  await service();
  const folder=fs.mkdtempSync(path.join(os.homedir(),'PactLock-Friend-'));
  const profile=path.join(folder,'profile'),keyfile=path.join(folder,'friend.pkey');
  const browser=await chromium.launch({executablePath:process.env.PACT_BROWSER||undefined});
  let app,friend,receiver,proc,lines,done;
  async function launch(){
    const args=['--user-data-dir='+profile];
    if(process.platform==='linux')args.push('--ozone-platform=headless','--disable-gpu');
    if(process.env.PACT_ASAR)args.push(process.env.PACT_ASAR);
    app=await electron.launch({executablePath:process.env.PACT_ELECTRON,args});
    assert.equal(await app.evaluate(({app})=>app.getPath('userData')),profile);
    friend=observe(await app.firstWindow());
    await friend.waitForSelector('#macAction:enabled');
    await friend.click('#macFriend');
    await friend.waitForSelector('#remote');
  }
  async function next(){
    const {value}=await lines.next();
    assert.match(value,/^http:\/\/127\.0\.0\.1:\d+\/[0-9a-f]{32}\/$/);
    await receiver.goto(value);
  }
  try{
    const fixture=process.env.PACT_WINDOWS_FIXTURE;
    const raw='Pact1-request|'+require('node:crypto').randomBytes(28).toString('hex')+'|'+Buffer.from('PactLock 配对测试').toString('base64');
    receiver=await setup(browser,undefined,!fixture);
    if(fixture){
      proc=spawn(fixture,['--trial'],{stdio:['pipe','pipe','inherit']});
      lines=createInterface({input:proc.stdout})[Symbol.asyncIterator]();
      done=once(proc,'exit');await next();
    }else await openMock(receiver,raw);
    await launch();
    const code=await bind(receiver,friend);
    const id=await friend.textContent('#deviceId');
    await friend.click('#macOwner');
    if(process.platform==='darwin'){
      assert.equal(await app.evaluate(({app,BrowserWindow,nativeImage})=>{
        const image=nativeImage.createFromPath(app.getAppPath()+'/PactLockTemplate.png');
        const [win]=BrowserWindow.getAllWindows();
        win.close();
        return !image.isEmpty()&&!win.isDestroyed()&&!win.isVisible();
      }),true,'the packaged menu bar app stays open with its window hidden');
    }
    await send(receiver);
    await friend.waitForSelector('#macFriend.unread',{state:'attached'});
    if(process.platform==='darwin'){
      assert.equal(await app.evaluate(({app,BrowserWindow})=>{
        const [win]=BrowserWindow.getAllWindows();
        app.emit('activate');
        return win.isVisible();
      }),true,'Dock activation restores the same window');
      assert.equal(await friend.textContent('#deviceId'),id);
      console.log('PASS Mac menu bar, close to background, hidden-window delivery and Dock restore');
    }
    await friend.click('#macFriend');
    await screenshot(friend,'mac-friend');
    await app.evaluate(({dialog})=>{dialog.showSaveDialog=async()=>({canceled:true});});
    await friend.locator('#inbox .save-key').click();
    await friend.waitForSelector('#pairNote.err');
    assert.ok(!fs.existsSync(keyfile));
    assert.equal(await receiver.isVisible('#withdraw'),true);
    await app.evaluate(({dialog},filePath)=>{dialog.showSaveDialog=async()=>({canceled:false,filePath});},keyfile);
    await friend.locator('#inbox .save-key').click();
    await delivered(receiver,friend);
    const key=wire.parse(fs.readFileSync(keyfile,'utf8'));
    assert.equal(key.label,'PactLock 配对测试');
    assert.equal(fs.statSync(keyfile).mode&0o777,0o600);
    await app.close();app=null;
    if(proc){proc.stdin.write('next '+code+'\n');await next();await connect(receiver);}
    else await receiver.evaluate(text=>window.PactPairing.open(text),'Pact1-unlock|'+key.header);
    await send(receiver);
    await launch();await connect(friend);
    assert.equal(await friend.textContent('#deviceId'),id);
    await friend.waitForSelector('#inbox .primary');
    await select(friend,keyfile,false);
    assert.ok(await receiver.isVisible('#withdraw'));
    await select(friend,keyfile);
    await delivered(receiver,friend);
    if(proc){proc.stdin.write('done bound\n');assert.equal((await done)[0],0);}
    else{
      const replies=await receiver.evaluate(()=>window.nativeReplies);
      assert.equal(replies.length,2);
      assert.ok(await wire.verifyReply(wire.request(raw),replies[0].raw));
      assert.ok(await wire.verifyReply(wire.request('Pact1-unlock|'+key.header),replies[1].raw));
    }
    await friend.getByRole('button',{name:'解绑',exact:true}).click();await friend.click('#agree');
    await friend.waitForSelector('#contacts',{state:'hidden'});
    assert.deepEqual(errors,[]);
    console.log('PASS Mac custodian save cancellation, private file readback, background badge, offline request and original-key approval');
  }catch(e){
    if(friend)console.error('Custodian',await friend.evaluate(()=>['macNote','pairNote','networkProblem','pairState'].map(id=>document.getElementById(id).textContent)).catch(()=>[]),errors);
    throw e;
  }finally{
    if(proc)proc.kill();
    if(app)await app.close();
    await browser.close();fs.rmSync(folder,{force:true,recursive:true});
  }
})().catch(e=>{console.error(e);process.exitCode=1;});
