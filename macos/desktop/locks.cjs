'use strict';
const fs=require('node:fs/promises');
const path=require('node:path');
const {randomBytes}=require('node:crypto');
const targetFiles=require('./target.cjs');

const random=n=>randomBytes(n).toString('hex');
const testLabel='PactLock 配对测试';
const idPattern=/^[a-f0-9]{56}$/;
const phases=['draft','offline','ready','locking','locked','permitted','unlocking'];
const replaceable=['draft','offline','ready'];
function summary(record){
  const {id,label,phase}=record;
  const row={id,label,phase,bundle:record.target?.bundle};
  if(!record.trial&&!record.exportFile&&['locked','permitted','unlocking'].includes(phase))
    row.lockedRaw=['Pact1-unlock',id,Buffer.from(label).toString('base64'),record.pub].join('|');
  return row;
}
function request(wire,record,release=false){
  const raw=[release?'Pact1-unlock':'Pact1-request',record.id,Buffer.from(record.label).toString('base64')];
  if(release)raw.push(record.pub);
  return wire.request(raw.join('|'));
}
function pubOf(receipt){return receipt.split('|')[2];}

// Only the main process handles target paths. A signed receipt and a signed
// release are separate state transitions, including after a restart.
class LocalLocks {
  constructor(directory,wire,files=targetFiles){
    this.dir=directory;
    this.wire=wire;
    this.files=files;
    this.trial=null;
  }
  async prepare(){
    await fs.mkdir(this.dir,{mode:0o700,recursive:true});
    const dir=await fs.lstat(this.dir);
    if(!dir.isDirectory()||dir.uid!==process.getuid())throw Error('委托文件夹不可用。');
  }
  filename(id){
    if(typeof id!=='string'||!idPattern.test(id))throw Error('委托编号无效。');
    return path.join(this.dir,id+'.json');
  }
  async read(id){
    if(this.trial&&id===this.trial.id)return {...this.trial};
    const file=this.filename(id);
    const stat=await fs.lstat(file);
    if(!stat.isFile()||stat.nlink!==1||stat.size>32768||stat.uid!==process.getuid())
      throw Error('委托记录不可读取。');
    const item=JSON.parse(await fs.readFile(file,'utf8'));
    if(item.id!==id||!phases.includes(item.phase)||!item.target||item.trial||
      item.label!==path.basename(item.target.bundle)||!id.endsWith(targetFiles.targetId(item.target)))
      throw Error('委托和应用不匹配。');
    const req=request(this.wire,item);
    if(item.phase==='offline'&&(!item.pub||!item.exportFile))throw Error('文件委托不完整。');
    if(!['draft','offline'].includes(item.phase)){
      if(!item.receipt||pubOf(item.receipt)!==item.pub)throw Error('保管回执缺失。');
      await this.wire.verifyReply(req,item.receipt);
    }
    if(['permitted','unlocking'].includes(item.phase))
      await this.wire.verifyReply(request(this.wire,item,true),item.permit);
    if(item.phase==='locking'){
      // A crash may have persisted the checkpoint but not the permission
      // change. Only the exact original executable and mode prove that.
      try{
        const current=await this.files.inspect(item.target.bundle);
        if(id.endsWith(targetFiles.targetId(current)))item.phase='ready';
      }catch{} // An applied or uncertain lock must keep its original key.
    }
    return item;
  }
  async write(item,previous=null){
    if(item.trial){this.trial={...item};return;}
    const file=this.filename(item.id);
    const temp=file+'.'+random(8)+'.tmp';
    const handle=await fs.open(temp,'wx',0o600);
    try{
      try{await handle.writeFile(JSON.stringify(item));await handle.sync();}
      finally{await handle.close();}
      if(previous){
        // The new record is durable before retiring the old one. Neither a
        // cancelled save nor a failed export discards a usable receipt.
        const old=this.filename(previous.id),retired=old+'.retired';
        await fs.rename(old,retired);
        try{await fs.rename(temp,file);}
        catch(error){await fs.rename(retired,old);throw error;}
        await fs.unlink(retired).catch(()=>{});
      }else await fs.rename(temp,file);
      const folder=await fs.open(this.dir,'r');
      try{await folder.sync();}finally{await folder.close();}
    }finally{await fs.unlink(temp).catch(()=>{});}
  }
  async state(){
    await this.prepare();
    const items=[],completed=[];
    let invalid=0;
    for(const name of await fs.readdir(this.dir)){
      if(/^[a-f0-9]{56}\.json\.done$/.test(name))completed.push(name.slice(0,56));
      if(!name.endsWith('.json'))continue;
      try{items.push(summary(await this.read(name.slice(0,-5))));}
      catch{invalid++;}
    }
    items.sort((a,b)=>a.label.localeCompare(b.label,'zh-CN'));
    return {items,invalid,completed,trial:this.trial?summary(this.trial):null};
  }
  async select(bundle){
    const target=await this.files.inspect(bundle);
    const state=await this.state();
    const existing=state.items.find(r=>r.bundle===target.bundle);
    if(existing)return existing;
    if(state.invalid)throw Error('有损坏的本机委托，请先检查记录，避免重复锁定。');
    const item={id:random(16)+targetFiles.targetId(target),label:path.basename(target.bundle),target,phase:'draft'};
    request(this.wire,item);
    await this.write(item);
    return summary(item);
  }
  test(){
    this.trial={id:random(28),label:testLabel,phase:'draft',trial:true};
    return summary(this.trial);
  }
  async invitation(id){
    const item=await this.read(id);
    if(!['draft','locked'].includes(item.phase))throw Error('当前委托无需重新配对。');
    return request(this.wire,item,item.phase==='locked').raw;
  }
  async receive(id,raw){
    const item=await this.read(id);
    const release=item.phase==='locked';
    if(!release&&item.phase!=='draft')throw Error('此委托已收到回复。');
    await this.wire.verifyReply(request(this.wire,item,release),raw);
    if(release){
      item.permit=raw;item.phase=item.trial?'passed':'permitted';
    }else{
      item.receipt=raw;item.pub=pubOf(raw);item.phase=item.trial?'locked':'ready';
    }
    await this.write(item);
    return summary(item);
  }
  async exportKey(id,save){
    const item=await this.read(id);
    if(item.phase!=='draft'||item.trial)throw Error('不能为当前委托重新生成私钥。');
    if(!await this.saveKey(item,save))return null;
    await this.write(item);
    return summary(item);
  }
  async saveKey(item,save){
    const key=await this.wire.generate(request(this.wire,item));
    const output=await save(key);
    if(!output)return false;
    item.pub=key.header.split('|')[2];item.exportFile=output;item.phase='offline';
    return true;
  }
  async regenerate(id,choose,save){
    const previous=await this.read(id);
    if(previous.trial||!replaceable.includes(previous.phase))
      throw Error('锁定已经开始，不能重新生成密钥。请用保管人的许可解锁。');
    const method=await choose(summary(previous));
    if(!method)return null;
    if(method!=='file'&&method!=='remote')throw Error('请选择保管方式。');
    const target=await this.files.inspect(previous.target.bundle);
    const identity=targetFiles.targetId(target);
    if(!id.endsWith(identity))throw Error('原应用已变化，请核对后重新选择。');
    const item={id:random(16)+identity,label:previous.label,target,phase:'draft'};
    if(method==='file'&&!await this.saveKey(item,save))return null;
    if((await this.read(id)).phase!==previous.phase)throw Error('委托已变化，请刷新后再试。');
    await this.write(item,previous);
    return summary(item);
  }
  async importReply(id,raw){
    const item=await this.read(id);
    if(item.trial)throw Error('测试仅支持配对。');
    const doc=this.wire.parse(raw);
    if(doc.id!==id)throw Error('请选择此委托的文件。');
    if(item.phase==='locked'&&doc.ext==='release')return this.receive(id,doc.raw);
    if(item.phase!=='offline'||doc.ext!=='receipt')throw Error('请核对回执或解锁许可的文件类型。');
    const receipt=['Pact1-paired',id,item.pub,doc.raw.split('|')[2]].join('|');
    await this.wire.verifyReply(request(this.wire,item),receipt);
    item.receipt=receipt;item.phase='ready';
    await this.write(item);
    return summary(item);
  }
  async releaseFromFriend(id,raw){
    const item=await this.read(id);
    if(item.trial||item.exportFile||!['locked','permitted','unlocking'].includes(item.phase))
      throw Error('只能为已配对且已锁定的应用直接解锁。');
    await this.wire.verifyReply(request(this.wire,item,true),raw);
    if(item.phase==='locked')await this.receive(id,raw);
    // apply re-reads and validates the record, its permit and the original
    // executable. A race must never make this a confirmation for a new lock.
    return this.apply(id,(_row,release)=>release);
  }
  async finish(id){
    await fs.rm(this.filename(id)+'.done',{force:true});
  }
  async apply(id,confirm){
    const item=await this.read(id);
    const release=['permitted','unlocking'].includes(item.phase);
    if(item.trial||(!release&&!['ready','locking'].includes(item.phase)))
      throw Error('请先取得朋友的有效回执或解锁许可。');
    if(!release&&item.exportFile){
      const exists=await fs.lstat(item.exportFile).catch(error=>{
        if(error.code!=='ENOENT')throw error;
        return null;
      });
      if(exists)throw Error('导出的密钥仍在原位置。请先交给朋友保管并移除本地副本。');
    }
    if(!await confirm(summary(item),release))return null;
    const transition=release?'unlocking':'locking';
    const before=item.phase;
    try{
      await this.files.apply(item.target,release,async()=>{
        item.phase=transition;
        await this.write(item);
      });
    }catch(error){
      if(before==='ready'&&item.phase==='locking'&&error.unchanged){
        item.phase='ready';
        await this.write(item);
      }
      throw error;
    }
    if(release){
      if(item.exportFile)await fs.unlink(this.filename(id));
      else await fs.rename(this.filename(id),this.filename(id)+'.done');
      return {id,phase:'released',label:item.label};
    }
    item.phase='locked';
    await this.write(item);
    return summary(item);
  }
  async discard(id,confirm){
    const item=await this.read(id);
    if(item.trial){this.trial=null;return;}
    if(!replaceable.includes(item.phase))
      throw Error('不能移除已生效的委托，请先用许可解锁。');
    if(await confirm(summary(item)))await fs.unlink(this.filename(id));
  }
}
module.exports={LocalLocks};
