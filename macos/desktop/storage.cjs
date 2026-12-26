'use strict';
const fs=require('node:fs/promises');
const path=require('node:path');

// The renderer supplies a Pact document, never a target path. Signing a
// receipt depends on successful save, close and byte-for-byte readback.
async function saveDocument(parse,choose,name,raw){
  if(typeof raw!=='string'||Buffer.byteLength(raw)>8192||typeof name!=='string')throw Error('文件无效。');
  const doc=parse(raw);
  if(name!=='Pact-'+doc.id.slice(0,8)+'.'+doc.ext)throw Error('文件名与内容不匹配。');
  const {canceled,filePath}=await choose({title:'保存'+(doc.ext==='pkey'?'锁定密钥':doc.label),
    defaultPath:name,filters:[{name:'PactLock',extensions:[doc.ext]}],properties:['createDirectory']});
  if(canceled||!filePath)return false;
  if(path.extname(filePath).toLowerCase()!=='.'+doc.ext)throw Error('请使用 .'+doc.ext+' 扩展名。');
  const data=Buffer.from(raw,'utf8');
  let saved;
  try{
    const output=await fs.open(filePath,'wx',0o600);
    try{await output.writeFile(data);await output.sync();}finally{await output.close();}
    const input=await fs.open(filePath,'r');
    try{
      if((await input.stat()).size!==data.length)throw Error('size');
      saved=await input.readFile();
      if(!data.equals(saved))throw Error('mismatch');
    }finally{await input.close();}
    return true;
  }catch(error){
    throw Error(error.code==='EEXIST'?'文件已存在，请选择新文件名。':'文件保存或复核失败，请更换位置再试。');
  }finally{
    data.fill(0);
    if(saved)saved.fill(0);
  }
}
module.exports={saveDocument};
