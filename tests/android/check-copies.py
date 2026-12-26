"""Exercise local Android locks only on the dedicated PactTest AVD."""
import os,subprocess as sp,time,pathlib,re,json
folder=pathlib.Path(os.environ["T"])
pkg="org.pactlock.copytest"
driver=pkg+"/org.pactlock.CopyProbe"
target="org.pactfixture.target"
other="org.pactfixture.other"
serial=os.environ["PACT_ANDROID_SERIAL"]
def adb(*args,stdin=None,binary=False,optional=False):
    result=sp.run(["adb","-s",serial,*args],capture_output=True,input=stdin,timeout=100)
    if not optional and result.returncode: raise RuntimeError('adb failed '+result.stderr.decode()[:250]+' / '+result.stdout.decode()[:60])
    if binary:return result.stdout
    return result.stdout.decode().strip()
def log(x):print(x,flush=True)
def read(field):return adb("exec-out","run-as",pkg,"cat","files/"+field,optional=True)
def write(field,content):adb("shell","-T","run-as "+pkg+" sh -c 'cat > files/"+field+"'",stdin=content.encode())
def wait_for(fun,timeout=135):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        if fun():return
        time.sleep(2)
    raise RuntimeError('Timeout waiting for '+str(fun))
def probe(op):
    adb("shell","am","start","-f","0x10008000","-n",driver,"--es","op",op)
    def complete():
        state=read("status")
        if state.startswith("ERROR"):raise ValueError(state)
        return state=="PASS "+op
    wait_for(complete)
    log("PASS "+op)
def boot(package,locked,save):
    adb("shell","am","start","-n",package+"/.Demo")
    def visible():
        output=adb("shell","dumpsys","window")
        focused=next((line for line in output.splitlines() if "mCurrentFocus=" in line),"")
        overlay=any("Window #" in line and "PactLock 本机应用防护" in line for line in output.splitlines())
        return overlay==locked and package+"/" in focused and ".Demo" in focused
    wait_for(visible)
    time.sleep(3)
    if not visible():raise ValueError(save+" cover unstable")
    if os.getenv("PACT_PREVIEW_DIR"):
        dest=pathlib.Path(os.environ["PACT_PREVIEW_DIR"])
        dest.mkdir(exist_ok=True,parents=True)
        (dest/(save+".png")).write_bytes(adb("exec-out","screencap","-p",binary=True))
    log("PASS "+save)
def swap(apk):
    if not adb('uninstall',target).endswith('Success'):raise RuntimeError('Fixture uninstall failed')
    if not adb('install',str(folder/(apk+".apk"))).endswith('Success'):raise RuntimeError("Fixture install failed")
    log("Reinstalled "+apk)
def sign():
    code="""
    const wire=require('./android/ui/protocol.js');
    (async()=>{
      let req=wire.request(require("fs").readFileSync(0,'utf8'));
      const k=await wire.generate(req);
      const receipt=await wire.reply(req,k);
      const release=await wire.reply(wire.request("Pact1-unlock|"+k.header),k);
      const invalid=receipt.slice(0,-7)+(receipt.at(-7)==='x'?'y':'x')+receipt.slice(-6);
      process.stdout.write(JSON.stringify({receipt,release,invalid}));
    })();
    """
    request=read('request')
    if not request.startswith("Pact1-request|"):
        raise ValueError("Test probe did not produce an application lock request")
    data=json.loads(sp.check_output(["node","-e",code],input=request.encode()))
    for name,value in data.items():write(name,value)
    log("Generated Pact1 fixture signatures")
if (not re.fullmatch(r"emulator-[0-9]+",serial) or adb("shell","getprop","ro.kernel.qemu")!="1"
        or adb("emu","avd","name").splitlines()[0]!="PactTest"):
    raise RuntimeError("Expected the dedicated PactTest emulator")
steps=[
 ('select',lambda:probe("select")),('sign',sign),("lock",lambda:probe("lock")),
 ("initial",lambda:boot(target,True,'android-cover')),("sibling",lambda:boot(other,False,'android-sibling')),
 ("reinstall",lambda:swap('upgrade')),("status",lambda:probe("status")),
 ("upgraded",lambda:boot(target,True,'android-reinstalled')),
 ("diff",lambda:swap("mirror")),("wrong",lambda:boot(target,False,'android-wrong-cert')),
 ("restore",lambda:swap('target')),("permit",lambda:probe('permit')),
 ("pending",lambda:boot(target,True,'android-approved')),
 ("release",lambda:probe('unlock')),("finish",lambda:boot(target,False,'android-unlocked'))]
for name,act in steps:
    log("Running "+name)
    act()
