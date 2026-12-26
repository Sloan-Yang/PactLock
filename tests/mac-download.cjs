'use strict';
// Run after a web deployment. Pass the intended tag so a cached release fails.
const assert=require('node:assert/strict');
const {createHash}=require('node:crypto');
const {chromium}=require('playwright');

async function verifyDownload(page,button,manifest){
  const response=await page.request.get(manifest,{timeout:60000});
  assert.equal(response.status(),200);
  const entry=(await response.text()).match(/^([a-f0-9]{64})[ \t]+\*?PactLock-macOS\.dmg\r?$/im);
  assert.ok(entry,'Missing Mac installer in the published checksums');
  const [file]=await Promise.all([
    page.waitForEvent('download',{timeout:120000}),
    button.click({timeout:120000})
  ]);
  assert.equal(file.suggestedFilename(),'PactLock-macOS.dmg');
  const hash=createHash('sha256');
  let tail=Buffer.alloc(0);
  for await(const chunk of await file.createReadStream()){
    hash.update(chunk);
    tail=chunk.length>=512?chunk.subarray(-512):Buffer.concat([tail,chunk]).subarray(-512);
  }
  assert.equal(await file.failure(),null);
  assert.equal(tail.length,512);
  assert.equal(tail.toString('ascii',0,4),'koly','Expected a DMG trailer');
  assert.equal(hash.digest('hex'),entry[1].toLowerCase());
  console.log('PASS downloaded DMG and published SHA-256',entry[1]);
}

(async()=>{
  const tag=process.argv[2];
  assert.ok(tag&&/^v[\d.]+(?:-[\w.-]+)?$/.test(tag),'Provide a release tag such as v0.7.0');
  const base='https://github.com/Sloan-Yang/PactLock/releases/';
  const files=base+'download/'+tag+'/';
  const installer=files+'PactLock-macOS.dmg';
  const browser=await chromium.launch({
    executablePath:process.env.PACT_BROWSER||undefined,
    proxy:process.env.PACT_PROXY?{server:process.env.PACT_PROXY}:undefined
  });
  try{
    const page=await browser.newPage({
      userAgent:'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Version/18.0 Safari/605.1.15'
    });
    const response=await page.goto('https://sloan-yang.com/application/PactLock',{timeout:60000});
    assert.equal(response.status(),200);
    assert.equal(new URL(page.url()).pathname,'/application/PactLock');
    assert.equal(await page.locator('link[rel=canonical]').getAttribute('href'),'https://sloan-yang.com/application/PactLock');
    const section=page.locator('#download');
    const card=section.getByRole('link',{name:/macOS.*DMG/i});
    const hero=page.locator('section[aria-labelledby="headline"]').getByRole('link',{name:/免费下载 Mac 版/i});
    for(const link of [card,hero]){
      await link.waitFor({state:'visible'});
      assert.equal(await link.getAttribute('href'),installer);
    }
    assert.equal(await page.locator('a[href*=".zip" i]').count(),0);
    // The current site has a versioned guide link. Release checksums live on GitHub.
    const guide=page.locator('#faq a[href$="/docs/guide.md"]');
    assert.equal(await guide.getAttribute('href'),'https://github.com/Sloan-Yang/PactLock/blob/'+tag+'/docs/guide.md');
    const manifest=files+'SHA256SUMS.txt';
    console.log('PASS both production Mac download links',installer);
    if(process.argv.includes('--download'))await verifyDownload(page,hero,manifest);
  }finally{await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
