'use strict';
// Restrict only the owner's execute bit on the selected bundle's main binary.
// Never follow links into another app or run a privileged command.
const fs=require('node:fs/promises');
const {constants}=require('node:fs');
const path=require('node:path');
const os=require('node:os');
const {createHash}=require('node:crypto');
const exec=require('node:util').promisify(require('node:child_process').execFile);

function under(dir,file){
  const rel=path.relative(dir,file);
  return rel!==''&&rel!=='..'&&!rel.startsWith('..'+path.sep)&&!path.isAbsolute(rel);
}
function same(a,b){return a.normalize('NFD')===b.normalize('NFD');}
async function property(file,key){
  const result=await exec('/usr/bin/plutil',['-extract',key,'raw','-o','-','--',file],
    {timeout:5000,maxBuffer:2048});
  return result.stdout.replace(/\n$/,'');
}
async function readInfo(file){
  const [kind,identifier,executable]=await Promise.all(
    ['CFBundlePackageType','CFBundleIdentifier','CFBundleExecutable'].map(k=>property(file,k)));
  return {kind,identifier,executable};
}
async function running(binary){
  // No Apple Events, process termination or background watcher.
  const list=await exec('/bin/ps',['-axww','-o','comm='],{maxBuffer:8*1024*1024,timeout:5000});
  return list.stdout.split('\n').some(line=>same(line.trim(),binary));
}
function validName(s){
  return typeof s==='string'&&s.length>0&&s.length<=255&&s!=='.'&&s!=='..'&&!/[\p{Cc}\p{Cf}\/\\]/u.test(s);
}
async function openTarget(bundle,known,metadata=readInfo){
  if(typeof bundle!=='string'||!path.isAbsolute(bundle)||!bundle.endsWith('.app')||
     !validName(path.basename(bundle))||path.normalize(bundle)!==bundle)
    throw Error('请选择一个本机的 .app 应用。');
  const root=await fs.realpath(bundle);
  const parent=path.dirname(root);
  if(!same(root,bundle)||(!under(os.homedir(),root)&&!under('/Applications',root))||
     under('/Applications/Utilities',root)||under(path.join(os.homedir(),'Library'),root)||
     under(root,process.execPath)||
     parent.split(path.sep).some(s=>s.startsWith('.')||/\.(app|framework|bundle|appex|xpc)$/i.test(s))||
     /[\p{Cc}\p{Cf}]/u.test(root))
    throw Error('只支持「应用程序」或个人目录下的独立应用，不支持系统工具、链接及嵌套应用。');
  const plist=path.join(root,'Contents','Info.plist');
  const settings=await fs.lstat(plist);
  if(!settings.isFile()||settings.size>4*1024*1024||!same(await fs.realpath(plist),plist))
    throw Error('应用的 Info.plist 无效。');
  const {kind,identifier,executable}=await metadata(plist);
  if(kind!=='APPL'||!validName(identifier)||!validName(executable)||
     /^(com\.apple(?:\.|$)|org\.pactlock(?:\.|$))/i.test(identifier)||
     /^(?:PactLock|Finder|Dock|loginwindow|System Settings)$/i.test(executable))
    throw Error('不能锁定系统应用、PactLock 自身或无效的应用包。');
  const binary=path.join(root,'Contents','MacOS',executable);
  if(!same(await fs.realpath(binary),binary))throw Error('不支持链接到其他位置的启动文件。');
  const handle=await fs.open(binary,constants.O_RDONLY|constants.O_NOFOLLOW|constants.O_NONBLOCK);
  try{
    const stat=await handle.stat({bigint:true});
    if(!stat.isFile()||stat.nlink!==1n||Number(stat.uid)!==process.getuid()||
       (Number(stat.mode)&0o7000)!==0||stat.size<32n)
      throw Error('只支持当前用户拥有的普通应用，不会请求管理员权限。');
    const magic=Buffer.alloc(4);
    await handle.read(magic,0,4,0);
    if(!['cffaedfe','feedfacf','cafebabe','bebafeca','cafebabf','bfbafeca'].includes(magic.toString('hex')))
      throw Error('请选择有原生 Mac 启动文件的应用。');
    const mode=Number(stat.mode)&0o777;
    if(!known&&!(mode&0o100))throw Error('这个应用已经不能由当前用户执行，未修改。');
    const hash=createHash('sha256');
    for await(const chunk of handle.createReadStream({start:0,autoClose:false}))hash.update(chunk);
    const target={bundle:root,identifier,executable,dev:String(stat.dev),ino:String(stat.ino),
      digest:hash.digest('hex'),mode:known?known.mode:mode};
    if(known&&(!Number.isInteger(known.mode)||known.mode>0o777||known.mode<0||!(known.mode&0o100)||
       Object.keys(target).some(key=>target[key]!==known[key])))
      throw Error('应用已更新、移动或被替换。为避免改错文件，未更改权限。');
    return {handle,binary,target,mode};
  }catch(error){await handle.close();throw error;}
}
function targetId(target){
  const fields=['bundle','identifier','executable','dev','ino','digest','mode'].map(key=>target[key]);
  return createHash('sha256').update(JSON.stringify(fields)).digest('hex').slice(0,24);
}
async function inspect(bundle,metadata){
  const {target,handle}=await openTarget(bundle,null,metadata);
  await handle.close();
  return target;
}
async function apply(target,release,checkpoint,metadata,isRunning=running){
  const {handle,binary,mode}=await openTarget(target.bundle,target,metadata);
  const blocked=target.mode&~0o100;
  const desired=release?target.mode:blocked;
  const expected=release?blocked:target.mode;
  const sameFile=async()=>{
    const stat=await fs.lstat(binary,{bigint:true});
    return stat.isFile()&&stat.nlink===1n&&String(stat.dev)===target.dev&&String(stat.ino)===target.ino;
  };
  try{
    if(mode!==expected&&mode!==desired)throw Error('文件权限已被其他程序更改，未覆盖。');
    if(!release&&await isRunning(binary))throw Error('请先完全退出要锁定的应用，再试一次。');
    // Persist a recoverable transition before changing the selected file.
    await checkpoint();
    if(!await sameFile()||((await handle.stat()).mode&0o777)!==mode)
      throw Error('应用刚刚发生变化，请重新检查。');
    if(mode!==desired)await handle.chmod(desired);
    try{
      if(!await sameFile()||((await handle.stat()).mode&0o777)!==desired)throw Error();
      const allowed=await fs.access(binary,constants.X_OK).then(()=>true,error=>{
        if(error.code==='EACCES')return false;
        throw error;
      });
      if(allowed!==release)throw Error();
    }catch{
      if(!release&&mode!==desired)await handle.chmod(mode);
      throw Error('未能确认启动权限。请检查应用是否更新，并保留委托记录。');
    }
  }catch(error){
    // A denied App Management prompt must not leave an unmodified app
    // permanently in the middle of a lock. Keep the checkpoint if uncertain.
    if(!release&&mode===target.mode&&await sameFile().catch(()=>false)&&
       await handle.stat().then(s=>(s.mode&0o7777)===mode,()=>false))
      error.unchanged=true;
    throw error;
  }finally{await handle.close();}
}
module.exports={inspect,apply,targetId};
