import test from 'node:test';
import assert from 'node:assert/strict';
import {Controller,validStep} from '../com.cratebase.player.sdPlugin/controller.mjs';
import {defaultPipe,request} from '../com.cratebase.player.sdPlugin/bridge.mjs';
import {keySvg,linesFor} from '../com.cratebase.player.sdPlugin/key-image.mjs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
const action = kind => `com.cratebase.player.${kind}`;
const state = () => ({trackId:17,title:'A',volume:80,playing:true,tags:[{key:'club',label:'Club',own:false,peer:true},{key:'custom1',label:'Mein Tag',own:true,peer:false}]});
test('Named pipe is same-user local Windows IPC',()=>assert.match(defaultPipe,/^\\\\\.\\pipe\\Cratebase\.StreamDeck\./));
test('IPC keeps Unicode labels intact across fragmented responses',async()=>{
 const name=`cratebase-test-${process.pid}-${Date.now()}`;const pipe=process.platform==='win32'?`\\\\.\\pipe\\${name}`:path.join(os.tmpdir(),name);
 const server=net.createServer(socket=>socket.once('data',()=>{const bytes=Buffer.from(JSON.stringify({ok:true,data:{title:'Grüße 🎵'}})+'\n');const split=bytes.indexOf(Buffer.from('ü'))+1;socket.write(bytes.subarray(0,split));setTimeout(()=>socket.end(bytes.subarray(split)),10);}));
 await new Promise((resolve,reject)=>{server.once('error',reject);server.listen(pipe,resolve);});try{assert.equal((await request({action:'state'},pipe)).title,'Grüße 🎵');}finally{await new Promise(resolve=>server.close(resolve));}
});
test('Tag state distinguishes peer blue from own green and updates custom names',async()=>{
 const sent=[];const controller=new Controller(m=>sent.push(m),async()=>state());
 await controller.receive({event:'willAppear',context:'tag1',action:action('tag'),payload:{settings:{field:'club'}}});
 assert.equal(sent.filter(m=>m.event==='setState').at(-1).payload.state,2);
 await controller.receive({event:'didReceiveSettings',context:'tag1',action:action('tag'),payload:{settings:{field:'custom1'}}});
 assert.equal(sent.filter(m=>m.event==='setState').at(-1).payload.state,1);assert(decodeURIComponent(sent.filter(m=>m.event==='setImage').at(-1).payload.image.split(',')[1]).includes('Mein Tag'));assert.equal(sent.filter(m=>m.event==='setTitle').at(-1).payload.title,'');
});
test('Tag and playlist requests retain the song shown at physical key-down',async()=>{
 const calls=[];let release;const blocker=new Promise(r=>release=r);const controller=new Controller(()=>{},async command=>{calls.push(command);if(command.action==='next')await blocker;return state();});controller.snapshot=state();
 controller.actions.set('next',{context:'next',action:action('next'),settings:{}});controller.actions.set('tag',{context:'tag',action:action('tag'),settings:{field:'dark'}});controller.actions.set('list',{context:'list',action:action('playlist'),settings:{playlistId:'42'}});
 const first=controller.receive({event:'keyDown',context:'next'});const second=controller.receive({event:'keyDown',context:'tag'});const third=controller.receive({event:'keyDown',context:'list'});controller.snapshot={...state(),trackId:99};release();await Promise.all([first,second,third]);
 assert.deepEqual(calls,[{action:'next'},{action:'tag',field:'dark',trackId:17},{action:'playlist',playlistId:42,trackId:17}]);
});
test('Configured volume steps are serialized and never use a stale absolute volume',async()=>{
 const calls=[];const controller=new Controller(()=>{},async command=>{calls.push(command);return state();});controller.snapshot=state();controller.actions.set('up',{context:'up',action:action('volume'),settings:{direction:'up',step:7}});controller.actions.set('down',{context:'down',action:action('volume'),settings:{direction:'down',step:2.5}});
 await Promise.all([controller.receive({event:'keyDown',context:'up'}),controller.receive({event:'keyDown',context:'up'}),controller.receive({event:'keyDown',context:'down'})]);assert.deepEqual(calls.map(c=>c.delta),[7,7,-2.5]);assert.equal(validStep(undefined),5);assert.equal(validStep(999),5);
});
test('Missing song or playlist cannot silently tag or add a later track',async()=>{
 const sent=[];const calls=[];const controller=new Controller(m=>sent.push(m),async command=>{calls.push(command);return state();});controller.actions.set('tag',{context:'tag',action:action('tag'),settings:{}});await controller.receive({event:'keyDown',context:'tag'});assert.equal(calls.length,0);assert(sent.some(m=>m.event==='showAlert'));
 controller.snapshot=state();controller.actions.set('list',{context:'list',action:action('playlist'),settings:{}});await controller.receive({event:'keyDown',context:'list'});assert.equal(calls.length,0);
});
test('Offline state and property inspector errors remain visible',async()=>{
 const sent=[];const controller=new Controller(m=>sent.push(m),async()=>{throw new Error('Desktop starten');});await controller.receive({event:'willAppear',action:action('tag'),context:'x',payload:{settings:{field:'dark'}}});assert(sent.some(m=>m.event==='setImage'&&decodeURIComponent(m.payload.image.split(',')[1]).includes('Offline')));await controller.receive({event:'sendToPlugin',action:action('tag'),context:'x',payload:{request:'catalog'}});assert(sent.some(m=>m.event==='sendToPropertyInspector'&&m.payload.error==='Desktop starten'));
});
test('Transport keys contain distinct geometric symbols, not missing font glyphs',()=>{
 const next=keySvg('next',{},state());const previous=keySvg('previous',{},state());const pause=keySvg('toggle',{},state());const play=keySvg('toggle',{},{...state(),playing:false});assert.notEqual(next,previous);assert(previous.includes('scale(-1 1)'));assert(pause.includes('>Pause</text>')&&pause.includes('<rect x="80"'));assert(play.includes('>Play</text>')&&play.includes('<path d="M49'));assert(!next.includes('▶'));
});
test('Tag labels are large, centered, escaped and leave Extended on one line',()=>{
 assert.deepEqual(linesFor('Extended'),['Extended']);assert.deepEqual(linesFor('Remixes/Bootleg'),['Remixes/','Bootleg']);
 const image=keySvg('tag',{field:'custom1'},{...state(),tags:[{key:'custom1',label:'<Club & Love>',own:true,peer:false}]});assert(image.includes('text-anchor="middle"')&&image.includes('font-size="26"'));assert(image.includes('&lt;Club')&&image.includes('&amp;'));assert(!image.includes('<Club'));
});
