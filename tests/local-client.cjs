'use strict';
// Test processes need direct access to the protocol objects. This fixture is
// never included in an APK, a desktop package or a release.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'..');
const local=src=>src.replaceAll('https://api.sloan-yang.com','http://127.0.0.1:18761')
  .replaceAll('wss://api.sloan-yang.com','ws://127.0.0.1:18761');
const {sources,androidAsset}=require('../build.js');
const {markup,scripts}=sources();
const html=markup.replace('<body hidden>','<body>').replace('</body>',
  ()=>scripts.map(js=>'<script>\n'+js+'\n</script>').join('\n')+'</body>');
assert.match(html,/https:\/\/api\.sloan-yang\.com/);
assert.doesNotMatch(html,/18761|serviceOpen|SSH 本机转发|连接并同步|pauseService/);
const service=process.argv.includes('--public');
const target=path.join(root,'build/test-clients',service?'keeper-public.html':'keeper-local.html');
fs.mkdirSync(path.dirname(target),{recursive:true});
fs.writeFileSync(target,service?html:local(html));
module.exports=target;

if(require.main===module&&process.argv.includes('--android')){
  // Only the disposable emulator uses an alternate origin for the API.
  // Keep the app's WebView host and Java interface checks in place.
  const source=path.join(root,'android/app/src/debug');
  fs.mkdirSync(path.join(source,'assets'),{recursive:true});
  fs.mkdirSync(path.join(source,'res/xml'),{recursive:true});
  fs.writeFileSync(path.join(source,'assets/keeper.html'),local(androidAsset()));
  fs.rmSync(path.join(source,'assets/Connect.html'),{force:true});
  fs.writeFileSync(path.join(source,'res/xml/network_security_config.xml'),
    '<network-security-config><base-config cleartextTrafficPermitted="false"/><domain-config cleartextTrafficPermitted="true"><domain includeSubdomains="false">127.0.0.1</domain></domain-config></network-security-config>');
}
