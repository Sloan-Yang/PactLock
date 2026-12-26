'use strict';
const {app,BrowserWindow,dialog,ipcMain,Menu,shell,Notification,Tray,nativeImage}=require('electron');
const path=require('node:path');
const fs=require('node:fs/promises');
const {pathToFileURL}=require('node:url');
const {saveDocument}=require('./storage.cjs');
const {LocalLocks}=require('./locks.cjs');
const wire=require('./protocol.js');
const page=pathToFileURL(path.join(__dirname,'Connect.html')).href;
let win,locks,tray,quitting=false,working=false,invited=false;

app.setName('PactLock');
function allowed(url){
  if(url===page)return true;
  const dest=new URL(url);
  if(dest.username||dest.password||dest.search||dest.hash)return false;
  if(dest.origin==='wss://api.sloan-yang.com')
    return dest.pathname==='/v2/events';
  return dest.origin==='https://api.sloan-yang.com'&&
    /^\/(healthz|v2\/(register|ticket|invite|cancel|claim|confirm|unlink|sync|send))$/.test(dest.pathname);
}
function showWindow(){
  if(!win||quitting)return;
  if(win.isMinimized())win.restore();
  win.show();
  win.focus();
}
function startTray(){
  if(process.platform!=='darwin')return;
  try{
    const image=nativeImage.createFromPath(path.join(__dirname,'PactLockTemplate.png'));
    if(image.isEmpty())throw Error('Missing menu bar image');
    image.setTemplateImage(true);
    tray=new Tray(image);
    tray.setToolTip('PactLock');
    tray.setContextMenu(Menu.buildFromTemplate([
      {label:'显示主窗口',click:showWindow},
      {type:'separator'},
      {label:'退出 PactLock',role:'quit'}
    ]));
  }catch(error){
    tray?.destroy();
    tray=null;
    console.warn('PactLock menu bar unavailable',error.message);
  }
}
function openWindow(){
  win=new BrowserWindow({
    width:940,height:780,minWidth:620,minHeight:580,show:false,
    title:'PactLock',backgroundColor:'#f5f7f6',
    webPreferences:{preload:path.join(__dirname,'preload.cjs'),partition:'persist:pactlock-v2',
      sandbox:true,nodeIntegration:false,contextIsolation:true,webSecurity:true,
      webviewTag:false,spellcheck:false,devTools:false}
  });
  const contents=win.webContents;
  contents.setWindowOpenHandler(()=>({action:'deny'}));
  contents.on('will-navigate',event=>event.preventDefault());
  contents.session.setPermissionRequestHandler((_web,_perm,reply)=>reply(false));
  contents.session.setPermissionCheckHandler(()=>false);
  contents.session.webRequest.onBeforeRequest((details,reply)=>{
    try{reply({cancel:!allowed(details.url)});}catch{reply({cancel:true});}
  });
  win.once('ready-to-show',()=>win.show());
  win.on('close',event=>{
    // Keep the same renderer and pending requests alive until an explicit quit.
    if(!quitting&&tray&&!tray.isDestroyed()){
      event.preventDefault();
      win.hide();
    }
  });
  win.on('closed',()=>{win=null;});
  win.loadURL(page).catch(()=>{dialog.showErrorBox('PactLock','打开配对页失败，请从官网重新下载并安装应用。');app.quit();});
}
function expose(name,fn){
  ipcMain.handle('pact:'+name,async(event,...args)=>{
    if(!win||event.sender!==win.webContents||event.senderFrame!==win.webContents.mainFrame||
       event.senderFrame.url!==page)throw Error('请从 PactLock 主界面操作。');
    if(working)throw Error('请先完成上一个操作。');
    working=true;
    try{return await fn(...args);}
    catch(error){
      if(['EACCES','EPERM','EROFS'].includes(error.code))
        throw Error('macOS 未允许修改此应用。请检查应用所有者及「隐私与安全性 → App 管理」权限。');
      if(error.code==='ENOENT')throw Error('找不到原应用或文件，请确认它仍在原位置。');
      if(error.code||!/[\u4e00-\u9fff]/.test(error.message))throw Error('操作失败，请检查应用包和委托记录。');
      throw error;
    }finally{working=false;}
  });
}
async function confirm(message,detail,action){
  const answer=await dialog.showMessageBox(win,{type:'warning',buttons:['取消',action],
    cancelId:0,defaultId:0,message,detail,noLink:true});
  return answer.response===1;
}
expose('notice',()=>{
  if(win.isFocused()||!Notification.isSupported())return;
  const notice=new Notification({title:'PactLock',body:'有新的申请或回复，请在本机查看。',silent:true});
  notice.on('click',showWindow);
  notice.show();
});
expose('save',(name,raw)=>saveDocument(wire.parse,options=>dialog.showSaveDialog(win,options),name,raw));
expose('state',()=>locks.state());
expose('pick',async()=>{
  const choice=await dialog.showOpenDialog(win,{title:'选择本机应用',defaultPath:'/Applications',
    properties:['openFile','dontAddToRecent'],filters:[{name:'应用程序',extensions:['app']}]});
  return choice.canceled?null:locks.select(choice.filePaths[0]);
});
expose('test',()=>locks.test());
expose('invite',id=>locks.invitation(id));
expose('reply',(id,raw)=>locks.receive(id,raw));
expose('friend-release',(id,raw)=>locks.releaseFromFriend(id,raw));
expose('finish',id=>locks.finish(id));
async function saveKey(key){
  let output;
  const saved=await saveDocument(wire.parse,async options=>{
    const choice=await dialog.showSaveDialog(win,options);
    output=choice.filePath;
    return choice;
  },'Pact-'+key.id.slice(0,8)+'.pkey',key.raw);
  return saved?output:null;
}
expose('export',id=>locks.exportKey(id,saveKey));
expose('regenerate',id=>locks.regenerate(id,async item=>{
  const {response}=await dialog.showMessageBox(win,{
    type:'warning',message:'为「'+item.label+'」重新生成密钥？',
    detail:'程序尚未锁定。原委托 '+item.id.slice(0,8)+' 的密钥和回执将不能用于新委托。已保存的文件和朋友设备绑定会保留。\n\n请让朋友只处理新编号。',
    buttons:['取消','选择朋友设备','导出 .pkey 文件'],cancelId:0,defaultId:0,noLink:true
  });
  return [null,'remote','file'][response];
},saveKey));
expose('import',async id=>{
  const item=await locks.read(id);
  if(!['offline','locked'].includes(item.phase)||item.trial)throw Error('当前无需导入文件。');
  const receipt=item.phase==='offline';
  const file=await dialog.showOpenDialog(win,{title:receipt?'选择保管回执':'选择解锁许可',
    properties:['openFile','dontAddToRecent'],
    filters:[{name:'PactLock',extensions:[receipt?'receipt':'release']}]});
  if(file.canceled)return null;
  const source=file.filePaths[0],info=await fs.lstat(source);
  if(!info.isFile()||info.size>8192)throw Error('文件无效或过大。');
  return locks.importReply(id,await fs.readFile(source,'utf8'));
});
expose('apply',async id=>{
  const result=await locks.apply(id,(item,release)=>confirm(
    (release?'确认解锁 ':'确认锁定 ')+item.label+'？',
    item.bundle+'\n\n'+(release?'已验证朋友签发的许可。将恢复原启动权限并结束此次委托。':
      '请先退出此应用，确认朋友已备份密钥。将限制当前账户启动这个应用，退出 PactLock 或重启后仍然生效。需要朋友的解锁许可才能在 PactLock 内恢复。'),
    release?'确认解锁':'确认锁定'));
  if(result?.phase==='locked'){
    // Recording this preference is optional and never changes lock status.
    try{
      await fs.writeFile(path.join(app.getPath('userData'),'star-invite-shown'),'',{flag:'wx',mode:0o600});
      invited=result.offerStar=true;
    }catch{}
  }
  return result;
});
expose('star',async accepted=>{
  if(accepted==='prompt'){invited=true;return;}
  if(!invited)return;
  invited=false;
  if(accepted===true)await shell.openExternal('https://github.com/Sloan-Yang/PactLock');
});
expose('discard',id=>locks.discard(id,item=>confirm('撤销未生效的委托？',
  item.label+' · '+item.id.slice(0,8)+'\n此操作不会更改应用权限。已保存的密钥不再用于本次委托。','撤销委托')));

if(!app.requestSingleInstanceLock())app.quit();
else{
app.on('second-instance',showWindow);
app.on('activate',showWindow);
app.on('before-quit',()=>{quitting=true;});
app.on('will-quit',()=>{tray?.destroy();tray=null;});
app.whenReady().then(()=>{
  locks=new LocalLocks(path.join(app.getPath('userData'),'Records'),wire);
  Menu.setApplicationMenu(Menu.buildFromTemplate([
    {label:'PactLock',submenu:[{label:'关于 PactLock',role:'about'},{type:'separator'},{label:'退出 PactLock',role:'quit'}]},
    {label:'编辑',submenu:[{label:'剪切',role:'cut'},{label:'复制',role:'copy'},{label:'粘贴',role:'paste'},{label:'全选',role:'selectAll'}]},
    {label:'窗口',submenu:[{label:'最小化',role:'minimize'},{label:'关闭窗口',role:'close'}]}
  ]));
  startTray();
  openWindow();
});
}
app.on('window-all-closed',()=>app.quit());
