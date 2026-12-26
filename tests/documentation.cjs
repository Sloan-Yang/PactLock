'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const root=path.join(__dirname,'..');
const read=file=>fs.readFileSync(path.resolve(root,file),'utf8');
const version=read('windows/App.cs').match(/AssemblyInformationalVersion\("([^"]+)"\)/)[1];
// Release builds link to their own tag. Local builds keep a published
// installer for the same series, without generating a -local download URL.
const published=read('docs/guide.md').match(/\/(v\d+\.\d+\.\d+(?:-[a-z]+\.\d+)?)\/PactLock\.exe/)[1];
const tag=version.endsWith('-local')?published:'v'+version;
if(version.endsWith('-local')){
  const candidate=version.match(/^(\d+\.\d+\.\d+)(?:-([a-z]+)\.(\d+))?-local$/);
  assert.ok(candidate && (candidate[2]
    ? tag.startsWith('v'+candidate[1]+'-'+candidate[2]+'.') && Number(tag.split('.').at(-1))<=Number(candidate[3])
    : tag==='v'+candidate[1]), 'Local snapshots must link to the same release series');
}
const pair=lang=>['README','docs/guide','docs/development','docs/windows-wdac'].map(f=>f+lang+'.md');
for(const lang of ['', '.en']){
  const [home,guide]=pair(lang);
  test(home+' covers the three apps, with direct links and working help anchors',()=>{
    for(const file of ['PactLock.exe','PactLock-macOS.dmg','PactLock-Android.apk']){
      assert.ok(read(home).includes('href="https://sloan-yang.com/pactlock/download/'+file+'"'),home+' missing '+file);
      assert.ok(read(guide).includes('/'+tag+'/'+file),guide+' missing '+file);
    }
    const matrix=read(home).split('\n').filter(line=>/[✅❌]/.test(line)).map(line=>line.match(/[✅❌]/gu).join(''));
    assert.deepEqual(matrix,['✅✅✅','✅✅✅','✅✅✅','✅✅✅','✅❌❌']);
    for(const page of pair(lang)){
      const contents=read(page);
      assert.doesNotMatch(contents,/application\/connect|Connect\.html|网页版|网页代管|web app\b/i);
      const refs=contents.matchAll(/(?:\]\(|(?:href|src)=")([^")\s]+)/g);
      for(const [,ref] of refs){
        if(/^https:\/\//.test(ref))continue;
        const [target,id]=ref.split('#');
        const file=target?path.resolve(root,path.dirname(page),target):path.resolve(root,page);
        assert.ok(fs.existsSync(file),page+' points to '+ref);
        if(id)assert.ok(read(file).includes('id="'+id+'"'),page+' points to '+ref);
      }
    }
  });
  test(home+' links to the matching homepage and playable demo',()=>{
    const contents=read(home), origin='https://sloan-yang.com';
    const page=origin+'/application/PactLock'+(lang?'-EN':'');
    const video=origin+'/pactlock/league-tour'+(lang?'-en':'')+'.mp4';
    const preview='docs/assets/league-preview-'+(lang?'en':'zh')+'.webp';
    assert.ok(contents.includes('href="'+page+'"'));
    assert.ok(contents.includes('href="'+page+'#faq"'));
    assert.ok(contents.includes('<a href="'+video+'"><img src="'+preview+'"'));
    assert.ok(contents.includes('<a href="'+video+'"><strong>'));
    assert.ok(contents.includes('1080p'),home+' missing full-resolution playback link');
    const bytes=fs.readFileSync(path.join(root,preview));
    assert.equal(bytes.toString('ascii',8,12),'WEBP');
    assert.equal(bytes.toString('ascii',12,16),'VP8X');
    assert.equal(bytes.readUIntLE(24,3)+1,1920);
    assert.equal(bytes.readUIntLE(27,3)+1,1080);
    let duration=0, frames=0;
    for(let offset=12;offset<bytes.length;){
      const length=bytes.readUInt32LE(offset+4);
      assert.ok(offset+8+length<=bytes.length,preview+' has a truncated frame');
      if(bytes.toString('ascii',offset,offset+4)==='ANMF'){
        duration+=bytes.readUIntLE(offset+20,3);
        frames++;
      }
      offset+=8+length+(length&1);
    }
    assert.equal(duration,40000,preview+' must show the full walkthrough');
    assert.ok(frames>=400,preview+' must be animated at 10 fps or better');
  });
}
