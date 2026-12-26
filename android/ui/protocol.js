'use strict';
// Wire format shared with Windows CNG. Never persist the private scalar in web storage.
const PactWire = (() => {
  const enc = new TextEncoder(), dec = new TextDecoder('utf-8', {fatal:true});
  const b64 = bytes => btoa(String.fromCharCode(...new Uint8Array(bytes)));
  const un64 = text => Uint8Array.from(atob(text), c=>c.charCodeAt(0));
  const url = a => b64(a).replaceAll('+','-').replaceAll('/','_').replace(/=+$/,'');
  const algorithm = {name:'ECDSA',hash:'SHA-256'};
  function decodeLabel(encoded){
    const label=dec.decode(un64(encoded));
    if(!label||label.length>255||/[\p{Cc}\p{Cf}\/\\]/u.test(label)||b64(enc.encode(label))!==encoded)
      throw Error('程序名称无效');
    return label;
  }
  function publicBytes(pub){
    const bytes=un64(pub);
    if(bytes.length!==72||bytes.slice(0,8).join()!=='69,67,83,49,32,0,0,0'||b64(bytes)!==pub)
      throw Error('公钥格式无效');
    return bytes;
  }
  function parse(raw) {
    if(typeof raw!=='string'||raw.length>8192) throw Error('文件过大或格式不正确');
    const [kind,id,name,pub,priv,...rest]=raw.split('|');
    if(!/^[0-9a-f]{56}$/i.test(id)||rest.length) throw Error('委托编号不正确');
    if(['Pact1-release','Pact1-receipt'].includes(kind)&&pub===undefined&&name&&un64(name).length===64)
      return {raw,kind,id,label:kind==='Pact1-release'?'解锁许可':'保管回执',ext:kind.slice(6)};
    if(kind!=='Pact1-key'||!priv||!name||!pub)throw Error('仅支持 PactLock 的私钥、回执或许可');
    const p=publicBytes(pub),s=un64(priv),label=decodeLabel(name);
    if(s.length!==104||s.slice(0,8).join()!=='69,67,83,50,32,0,0,0'
      ||!p.slice(8).every((v,i)=>v===s[i+8]))throw Error('密钥格式或名称无效');
    return {raw,kind,id,label,ext:'pkey',header:[id,name,pub].join('|'),
      jwk:{kty:'EC',crv:'P-256',x:url(s.slice(8,40)),y:url(s.slice(40,72)),d:url(s.slice(72))}};
  }
  async function sign(item,type){
    if(!['receipt','release'].includes(type)||item.ext!=='pkey')throw Error('请选择托管私钥');
    const alg={name:'ECDSA',namedCurve:'P-256'};
    const key=await crypto.subtle.importKey('jwk',item.jwk,alg,false,['sign']);
    const {d,...publicInfo}=item.jwk;
    const pub=await crypto.subtle.importKey('jwk',publicInfo,alg,false,['verify']);
    const data=enc.encode('PactLock/v1/'+type+'/'+item.header);
    const sig=await crypto.subtle.sign(algorithm,key,data);
    if(!await crypto.subtle.verify(algorithm,pub,sig,data))throw Error('签名自检失败');
    return parse('Pact1-'+type+'|'+item.id+'|'+b64(sig));
  }
  // Online messages are a strict subset of the protocol. In particular
  // there is no way for a .pkey to be interpreted as a network reply.
  function request(raw){
    if(typeof raw!=='string'||raw.length>2048)throw Error('请求格式错误');
    const [kind,id,name,pub,...rest]=raw.split('|');
    const release=kind==='Pact1-unlock';
    if(rest.length||!/^([0-9a-f]{56})$/i.test(id)||!name||
      (release ? !pub : kind!=='Pact1-request'||pub!==undefined))throw Error('代管请求无效');
    if(release)publicBytes(pub);
    return {id,name,label:decodeLabel(name),release,pub,raw};
  }
  async function generate(req){
    if(req.release)throw Error('解锁需要原密钥');
    const keys=await crypto.subtle.generateKey({name:'ECDSA',namedCurve:'P-256'},true,['sign','verify']);
    const jwk=await crypto.subtle.exportKey('jwk',keys.privateKey);
    const bytes=s=>un64(s.replaceAll('-','+').replaceAll('_','/'));
    const xy=[...bytes(jwk.x),...bytes(jwk.y)];
    const pub=b64([69,67,83,49,32,0,0,0,...xy]);
    const priv=b64([69,67,83,50,32,0,0,0,...xy,...bytes(jwk.d)]);
    return parse(['Pact1-key',req.id,req.name,pub,priv].join('|'));
  }
  async function reply(req,key){
    if(key.ext!=='pkey'||key.id!==req.id||key.label!==req.label||
       (req.release&&key.header!==[req.id,req.name,req.pub].join('|')))
      throw Error('请选择本次委托的原密钥');
    const signed=await sign(key,req.release?'release':'receipt');
    if(req.release)return signed.raw;
    return ['Pact1-paired',req.id,key.header.split('|')[2],signed.raw.split('|')[2]].join('|');
  }
  async function verifyKey(pub){
    const blob=publicBytes(pub);
    return crypto.subtle.importKey('raw',new Uint8Array([4,...blob.slice(8)]),
      {name:'ECDSA',namedCurve:'P-256'},false,['verify']);
  }
  async function verifyReply(req,raw){
    if(typeof raw!=='string'||raw.length>1024)throw Error('回传内容无效');
    const fields=raw.split('|');
    if(fields[0]!== (req.release?'Pact1-release':'Pact1-paired')||fields[1]!==req.id||
      fields.length!==(req.release?3:4))throw Error('回复不属于当前委托');
    const pub=req.release?req.pub:fields[2], sig=un64(fields.at(-1));
    const key=await verifyKey(pub);
    const data=enc.encode('PactLock/v1/'+(req.release?'release':'receipt')+'/'+[req.id,req.name,pub].join('|'));
    if(sig.length!==64||!await crypto.subtle.verify(algorithm,key,sig,data))throw Error('回传签名验证失败');
    return true;
  }
  const digest=async text=>Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',enc.encode(text))),
    b=>b.toString(16).padStart(2,'0')).join('').toUpperCase();
  // A mobile custodian can carry an already signed restore package. Verify
  // both Pact signatures and the pinned bundle ID before sending anything.
  // Windows independently checks the CMS policies, target and system state.
  async function verifyRecovery(req,policy,text){
    const fail=()=>{throw Error('恢复包与这次委托不匹配。请选择签发时保留的 .plrestore。');};
    if(!req.release||req.label!=='英雄联盟 · 国服（6 个程序）'||!/^[A-F0-9]{64}$/.test(policy)||
       typeof text!=='string'||text.length>524288||!/^[a-zA-Z0-9+\/=|\n-]+$/.test(text))fail();
    const lines=text.split('\n');
    if(lines.length!==3||lines[0]!=='PactRestore2')fail();
    const key=await verifyKey(req.pub);
    for(const [i,kind] of [[1,'recovery'],[2,'lock']]){
      const a=lines[i].split('|');
      if(a.length!==12||a[0]!=='PactWD2'||a[1]!==req.id||a[7]!==kind||
         !/^[a-f0-9-]{36}$/.test(a[2])||![3,4,5,6,10].every(j=>/^[A-F0-9]{64}$/.test(a[j]))||
         ![8,9,11].every(j=>/^[a-zA-Z0-9+/]+={0,2}$/.test(a[j]))||
         await digest([...a.slice(0,7),a[10]].join('|'))!==policy||
         !await crypto.subtle.verify(algorithm,key,un64(a[11]),enc.encode(a.slice(0,11).join('|'))))fail();
    }
    return digest(text);
  }
  return {parse,sign,b64,un64,request,generate,reply,verifyReply,verifyRecovery,digest};
})();
if(typeof module!=='undefined')module.exports=PactWire;
