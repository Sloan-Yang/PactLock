'use strict';
// Use exactly the previous desktop record writer and WebCrypto wire format.
// HOME is the disposable test directory, never the real user's profile.
const assert = require('node:assert/strict');
const os = require('node:os');
const fs = require('node:fs/promises');
const path = require('node:path');
const {LocalLocks} = require('../macos/desktop/locks.cjs');
const wire = require('../android/ui/protocol.js');

async function run() {
  const root = process.env.PACT_FIXTURE;
  assert.ok(root && os.homedir() === root && root !== '/' && await fs.realpath(root) === root);
  const bundle = path.join(root,'旧版播放器.app');
  const dir = path.join(root,'Legacy');
  if (process.argv[2] === 'prepare') {
    const owner = new LocalLocks(path.join(dir,'Records'),wire);
    const {id} = await owner.select(bundle);
    const request = wire.request(await owner.invitation(id));
    const key = await wire.generate(request);
    await owner.receive(id,await wire.reply(request,key));
    assert.equal((await owner.apply(id,async()=>true)).phase,'locked');
    const release = await wire.reply(wire.request(await owner.invitation(id)),key);
    await fs.writeFile(path.join(dir,'friend.release'),release,{flag:'wx',mode:0o600});
    console.log('PASS legacy client locked a disposable Mach-O and signed its release');
  } else {
    assert.equal((await fs.stat(path.join(bundle,'Contents','MacOS','Sample'))).mode & 0o777,0o755);
    const key = wire.parse(await fs.readFile(path.join(dir,'swift.pkey'),'utf8'));
    const request = wire.request('Pact1-request|'+key.header.split('|').slice(0,2).join('|'));
    const unlock = wire.request('Pact1-unlock|'+key.header);
    const receipt = wire.parse(await fs.readFile(path.join(dir,'swift.receipt'),'utf8'));
    await wire.verifyReply(request,'Pact1-paired|'+key.id+'|'+unlock.pub+'|'+receipt.raw.split('|')[2]);
    await wire.verifyReply(unlock,await fs.readFile(path.join(dir,'swift.release'),'utf8'));
    await wire.verifyReply(unlock,await wire.reply(unlock,key));
    console.log('PASS WebCrypto accepts exported Swift key, receipt and release');
  }
}
run().catch(error=>{ console.error(error.message); process.exitCode=1; });
