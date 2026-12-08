"use strict";
window.CratebaseWoW=(()=>{
 let panel,label,ambience,frame;
 function rect(el,r){Object.assign(el.style,{left:r.x*100+'%',top:r.y*100+'%',width:r.width*100+'%',height:r.height*100+'%'});}
 function ensure(){if(panel)return;ambience=document.createElement('div');ambience.id='wow-ambience';panel=document.createElement('div');panel.id='wow-top-panel';label=document.createElement('div');label.id='wow-radio-label';frame=document.createElement('canvas');frame.id='wow-frame';frame.setAttribute('aria-hidden','true');for(const el of [ambience,panel,label,frame]){el.setAttribute('aria-hidden','true');document.body.append(el);}}
 function active(options){return options.mode==='wow'&&options.wowTheme!=='plain';}
 function layout(options){ensure();const frost=active(options);document.body.classList.toggle('wow-frost',frost);for(const el of [ambience,panel,label,frame])el.hidden=!frost;
  if(!frost)return null;
  ambience.style.background=`rgba(1,7,17,${Math.max(0,Math.min(.75,options.wowDim??.18))})`;
  document.body.style.setProperty('--wow-chat-font',Math.max(11,(options.wowChatFont??18)*innerHeight/1080)+'px');
  const height=Math.max(.1,Math.min(.3,options.wowHeaderHeight??.18)),end=Math.max(.4,Math.min(.99,minimap(options).x-.015)),heading=String(options.wowLabel||'').trim(),showHeading=options.wowShowLabel===true&&!!heading;panel.style.width=end*100+'%';panel.style.height=height*100+'%';label.textContent=heading;label.hidden=!showHeading;rect(label,{x:.025,y:height*.05,width:end-.05,height:height*.12});panel.hidden=!options.showTitle&&!options.showWave&&!showHeading;
  return {title:{x:.025,y:height*(showHeading?.18:.12),width:end-.04,height:height*.3},wave:{x:.018,y:height*.5,width:end-.026,height:height*.46}};
 }
 function minimap(options){return options.minimap||{x:.855,y:.018,width:.135,height:.24};}
 function draw(options,audio,spectrum,time){if(!frame||!active(options))return;const ratio=Math.min(devicePixelRatio||1,1.5),w=Math.round(innerWidth*ratio),h=Math.round(innerHeight*ratio);if(frame.width!==w||frame.height!==h){frame.width=w;frame.height=h;}const c=frame.getContext('2d');c.clearRect(0,0,w,h);const gain=options.static?0:Math.min(1,options.reaction??.65),strength=options.wowEdge??.45;
  function line(x,y,dx,dy,value){const length=Math.min(h*.035,(2+value*strength*gain*28)*h/1080);c.moveTo(x,y);c.lineTo(x+dx*length,y+dy*length);}
  c.strokeStyle='rgba(133,215,255,.62)';c.lineWidth=Math.max(1,w/1920);c.shadowColor='#69bcff';c.shadowBlur=5*ratio;c.beginPath();
  if(options.chatMask&&options.chatEdge!==false){const r=options.mask;for(let i=0;i<64;i++){const x=(r.x+r.width*i/63)*w,y=r.y*h-2*ratio;line(x,y,0,-1,spectrum[Math.floor(i/64*48)]||0);}for(let i=0;i<20;i++){const y=(r.y+r.height*i/20)*h;line((r.x+r.width)*w+2*ratio,y,1,0,spectrum[(i*2)%48]||0);}}
  c.stroke();
  if(options.wowBand!==false){const y=(options.wowBandY??.46)*h;c.shadowBlur=8*ratio;const gradient=c.createLinearGradient(0,0,w,0);gradient.addColorStop(0,'rgba(100,190,255,0)');gradient.addColorStop(.15,'rgba(100,190,255,.35)');gradient.addColorStop(.5,'rgba(180,224,255,.5)');gradient.addColorStop(.85,'rgba(100,190,255,.35)');gradient.addColorStop(1,'rgba(100,190,255,0)');c.strokeStyle=gradient;c.lineWidth=1.6*ratio;c.beginPath();for(let i=0;i<96;i++){const value=spectrum[Math.floor(i/96*48)]||0,x=i/95*w,py=y-value*h*.06*(options.wowEdge??.45)*gain;if(i===0)c.moveTo(x,py);else c.lineTo(x,py);}c.stroke();}
  if(options.minimapVisualizer!==false){const r=minimap(options),x=r.x*w,y=r.y*h,rw=r.width*w,rh=r.height*h;c.fillStyle='rgba(3,14,27,.16)';c.fillRect(x,y,rw,rh);c.strokeStyle='rgba(182,222,244,.68)';c.shadowBlur=7*ratio;c.strokeRect(x,y,rw,rh);c.strokeStyle='rgba(115,198,255,.65)';c.beginPath();for(let i=0;i<25;i++){const v=spectrum[Math.floor(i/25*48)]||0,t=i/24;line(x+t*rw,y-2*ratio,0,-1,v);line(x+rw+2*ratio,y+t*rh,1,0,v);line(x+(1-t)*rw,y+rh+2*ratio,0,1,v);line(x-2*ratio,y+(1-t)*rh,-1,0,v);}c.stroke();
   c.shadowBlur=0;c.strokeStyle='rgba(211,186,126,.85)';c.lineWidth=2*ratio;const k=Math.min(rw,rh)*.12;for(const [cx,cy,sx,sy] of [[x,y,1,1],[x+rw,y,-1,1],[x,y+rh,1,-1],[x+rw,y+rh,-1,-1]]){c.beginPath();c.moveTo(cx+sx*k,cy);c.lineTo(cx,cy);c.lineTo(cx,cy+sy*k);c.stroke();}
   if(options.minimapFragments!==false){for(let i=0;i<9;i++){const angle=i/9*Math.PI*2+(options.static?0:time*.07),cx=x+rw*.5+Math.cos(angle)*(rw*.56+6*ratio),cy=y+rh*.5+Math.sin(angle)*(rh*.56+6*ratio),size=(4+(audio[2]||0)*gain*4)*ratio;c.save();c.translate(cx,cy);c.rotate(angle+Math.PI*.2);c.fillStyle='rgba(141,214,255,.3)';c.strokeStyle='rgba(204,236,255,.68)';c.lineWidth=.8*ratio;c.beginPath();c.moveTo(0,-size*1.6);c.lineTo(size*.5,0);c.lineTo(0,size);c.lineTo(-size*.5,0);c.closePath();c.fill();c.stroke();c.restore();}}}
 }
 return {active,layout,draw,minimap};
})();
