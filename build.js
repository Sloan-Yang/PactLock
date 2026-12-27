'use strict';
// The only installed HTML asset belongs to Android's WebView. Desktop clients
// are native. Integration tests use the same sources in a disposable fixture.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const read=file=>fs.readFileSync(path.join(__dirname,'android/ui',file),'utf8');
function script(name){
  let js=read(name);
  if(name==='vendor/qr.min.js'){
    js=js.replace(/\r\n/g,'\n');
    if(crypto.createHash('sha256').update(js).digest('hex')!=='32946ecb707e06be60944512776c6f2fb67e0db71439cbd716b17d3096702ccb')
      throw Error('Unexpected QR bundle');
    js='/*!\n'+read('vendor/LICENSES.txt')+'*/\n'+js;
  }
  if(/<\/script/i.test(js))throw Error('Unexpected closing tag in '+name);
  return js;
}
function sources(){
  const scripts=[];
  const markup=read('keeper.html.in')
    .replace('PACT_CLIENT_VERSION',require('./package.json').version)
    .replace(/<link rel="stylesheet" href="([\w-]+\.css)">/g,(_,name)=>'<style>\n'+read(name)+'\n</style>')
    .replace(/<script src="([\w./-]+\.js)"><\/script>/g,(_,name)=>{scripts.push(script(name));return '';});
  return {markup,scripts};
}
function androidAsset(){
  const {markup,scripts}=sources();
  // An extracted asset must not start a separate client, create a device,
  // open the vault or initiate network activity in a regular browser.
  return markup.replace('</body>',()=>[
    '<script>',
    "if(window.top===window&&location.origin==='https://pactlock.invalid'&&typeof window.AndroidPact?.savePaired==='function'){",
    'document.body.hidden=false;',
    '(function(){',scripts.join('\n;\n'),'}).call(window);',
    '}else{',
    "document.body.textContent='请安装并打开 PactLock 应用。';",
    'document.body.hidden=false;',
    '}',
    '</script></body>'
  ].join('\n'));
}
if(require.main===module){
  const dir=path.join(__dirname,'android/app/src/main/assets');
  fs.mkdirSync(dir,{recursive:true});
  fs.writeFileSync(path.join(dir,'keeper.html'),androidAsset());
  fs.rmSync(path.join(dir,'Connect.html'),{force:true}); // old generated asset
}
module.exports={sources,androidAsset};
