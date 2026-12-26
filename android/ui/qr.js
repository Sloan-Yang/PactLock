'use strict';
// Only the invitation is encoded. Camera frames and image files stay in memory.
const PactQr=(()=>{
  const prefix='PACTLOCK:2:';
  let stream,loop,session=0;
  function draw(code){
    const qr=qrcode(0,'M');
    qr.addData(prefix+code,'Alphanumeric');
    qr.make();
    const count=qr.getModuleCount(),scale=8,canvas=$('codeImage');
    canvas.width=canvas.height=(count+8)*scale;
    const ctx=canvas.getContext('2d');
    ctx.fillStyle='#fff';ctx.fillRect(0,0,canvas.width,canvas.height);
    ctx.fillStyle='#103f3c';
    for(let y=0;y<count;y++)for(let x=0;x<count;x++)
      if(qr.isDark(y,x))ctx.fillRect((x+4)*scale,(y+4)*scale,scale,scale);
  }
  function scan(image,w,h){
    if(!w||!h)return;
    const canvas=document.createElement('canvas'),scale=Math.min(1,1600/Math.max(w,h));
    canvas.width=Math.max(1,Math.round(w*scale));canvas.height=Math.max(1,Math.round(h*scale));
    const ctx=canvas.getContext('2d',{willReadFrequently:true});
    ctx.drawImage(image,0,0,canvas.width,canvas.height);
    const pixels=ctx.getImageData(0,0,canvas.width,canvas.height);
    const value=jsQR(pixels.data,pixels.width,pixels.height,{inversionAttempts:'dontInvert'})?.data;
    if(value?.startsWith(prefix))return PactDevice.parseCode(value);
  }
  async function decode(file){
    if(file.size>12*1024*1024||!/^image\/(png|jpeg|webp)$/.test(file.type))
      throw Error('请选择小于 12 MB 的 PNG、JPEG 或 WebP 图片。');
    const bitmap=await createImageBitmap(file);
    try{
      const result=scan(bitmap,bitmap.width,bitmap.height);
      if(!result)throw Error('未识别出 PactLock 二维码。请裁剪图片后重试，或手动输入配对码。');
      return result;
    }finally{bitmap.close();}
  }
  function stop(){
    session++;clearTimeout(loop);
    stream?.getTracks().forEach(t=>t.stop());stream=null;
    $('preview').srcObject=null;
    if($('camera').open)$('camera').close();
  }
  async function camera(filled){
    const ticket=++session;
    $('camera').showModal();
    try{
      const input=await navigator.mediaDevices.getUserMedia({video:{facingMode:{ideal:'environment'}},audio:false});
      if(ticket!==session){input.getTracks().forEach(t=>t.stop());return;}
      stream=input;
      const video=$('preview');
      video.srcObject=stream;
      await video.play();
      const check=()=>{
        if(ticket!==session)return;
        let result;
        try{result=scan(video,video.videoWidth,video.videoHeight);}catch{}
        if(result){stop();filled(result);return;}
        loop=setTimeout(check,300);
      };
      check();
    }catch{
      if(ticket!==session)return;
      stop();throw Error('相机未开启。可以选择二维码图片或手动输入配对码。');
    }
  }
  $('stopCamera').onclick=stop;
  $('camera').oncancel=stop;
  document.addEventListener('visibilitychange',()=>{if(document.hidden)stop();});
  return {draw,decode,camera,stop};
})();
