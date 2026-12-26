'use strict';
const {contextBridge,ipcRenderer}=require('electron');
// The main process chooses paths and verifies each release.
// No method accepts an application path or a shell command.
contextBridge.exposeInMainWorld('PactMac',{
  notify:()=>ipcRenderer.invoke('pact:notice'),
  saveDocument:(name,raw)=>ipcRenderer.invoke('pact:save',name,raw),
  localState:()=>ipcRenderer.invoke('pact:state'),
  pickApp:()=>ipcRenderer.invoke('pact:pick'),
  testPair:()=>ipcRenderer.invoke('pact:test'),
  invite:id=>ipcRenderer.invoke('pact:invite',id),
  receiveReply:(id,raw)=>ipcRenderer.invoke('pact:reply',id,raw),
  releaseFromFriend:(id,raw)=>ipcRenderer.invoke('pact:friend-release',id,raw),
  finish:id=>ipcRenderer.invoke('pact:finish',id),
  exportKey:id=>ipcRenderer.invoke('pact:export',id),
  regenerate:id=>ipcRenderer.invoke('pact:regenerate',id),
  importReply:id=>ipcRenderer.invoke('pact:import',id),
  apply:id=>ipcRenderer.invoke('pact:apply',id),
  star:accepted=>ipcRenderer.invoke('pact:star',accepted),
  discard:id=>ipcRenderer.invoke('pact:discard',id)
});
