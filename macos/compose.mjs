import {readFile,writeFile,rm} from 'node:fs/promises';
import path from 'node:path';

// Only the installed Mac app receives this dashboard. The standalone
// browser version never exposes application-management controls.
export async function composePage(appDir,standalone){
  const [html,home,style,script]=await Promise.all([
    readFile(standalone,'utf8'),...['home.html','home.css','home.js'].map(name=>readFile(path.join(appDir,name),'utf8'))
  ]);
  const shell=html
    .replace('<title>PactLock · 与朋友配对</title>','<title>PactLock</title>')
    .replace('</head>',()=>'<style>'+style+'</style></head>')
    .replace('<body>','<body class="mac">')
    .replace('<nav id="modeTabs"',`<nav id="macTabs" aria-label="PactLock">
      <button id="macOwner" aria-pressed="true">锁定本机程序</button>
      <button id="macFriend" aria-pressed="false">代管朋友程序</button>
    </nav>
    <nav id="modeTabs" hidden`)
    .replace('<main>',`<main>
      <div class="macSubbar" id="macSubbar" hidden><button id="macBack" class="plain" hidden>← 返回本机</button></div>`)
    .replace('<div id="remote">',()=>home+'<div id="remote" hidden>')
    .replace('</body>',()=>'<script>'+script+'</script></body>');
  if(!shell.includes('id="macOwner"')||!shell.includes('id="macLocal"')||shell===html)throw Error('Mac page template mismatch');
  await writeFile(path.join(appDir,'Connect.html'),shell);
  for(const name of ['home.html','home.css','home.js'])await rm(path.join(appDir,name));
}
