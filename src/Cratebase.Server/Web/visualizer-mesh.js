"use strict";
// Real line geometry. Audio only deforms vertices; it never enters the playback path.
window.CratebaseMesh=(()=>{
 function sensitivity(value){const r=Math.max(0,Math.min(1,value));return r*(.5+3.5*r*r);}
 function create(gl){
  const vertex=`attribute vec2 point;uniform float clock;uniform float style;uniform vec4 sound;uniform float reaction;uniform vec4 box;uniform float aspect;varying vec3 shade;varying float fog;
  void main(){float x=point.x,z=point.y;vec3 p;float bass=sound.x*reaction,mid=sound.y*reaction,high=sound.z*reaction;
   if(style<3.5){float y=sin(x*2.7+clock*1.1)*.16+cos(z*3.1-clock*.8)*.16+sin(x*4.+z*2.-clock*1.5)*(.08+bass*.6);y+=bass*.18+cos(x*7.-clock)*mid*.34+sin(x*14.+z*9.-clock*2.)*high*.1;float yaw=sin(clock*.17)*.14;float a=x*cos(yaw)+z*sin(yaw),b=-x*sin(yaw)+z*cos(yaw);p=vec3(a,y*.78-b*.62,y*.62+b*.78+5.4);}
   else{float angle=x*1.570796+clock*.18+z*.12+sin(z*2.-clock)*mid*.13;float radius=1.3+bass*.28+sin(z*1.8-clock*.85)*(.12+bass*.32)+cos(angle*3.+clock*.6)*(.06+high*.1);p=vec3(cos(angle)*radius,sin(angle)*radius,z+5.0);}
   vec2 projected=p.xy/max(1.0,p.z)*2.;projected.x/=aspect;vec2 uv=box.xy+box.zw*(vec2(.5)+projected*vec2(.5,-.5));gl_Position=vec4(uv.x*2.-1.,1.-uv.y*2.,0.,1.);
   float t=(x+2.6)/5.2;shade=mix(vec3(.63,.24,.92),vec3(.12,.85,.92),clamp(t,0.,1.));fog=clamp(1.3-p.z*.11,.12,1.);}
  `;
  const fragment=`precision mediump float;uniform float opacity;uniform vec3 tint;varying vec3 shade;varying float fog;void main(){float a=clamp(opacity*fog,0.,.72);vec3 c=mix(shade,tint,.28);gl_FragColor=vec4(c*a,a);}`;
  function shader(type,source){const s=gl.createShader(type);gl.shaderSource(s,source);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));return s;}
  const program=gl.createProgram();gl.attachShader(program,shader(gl.VERTEX_SHADER,vertex));gl.attachShader(program,shader(gl.FRAGMENT_SHADER,fragment));gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error('mesh link');
  const buffers=new Map();for(const mode of [3,4]){const data=[],nx=64,nz=32;function pos(i,j){return mode===3?[-2.6+i*5.2/nx,-1.7+j*3.4/nz]:[-2+i*4/nx,-2+j*9/nz];}function line(i,j,k,l){data.push(...pos(i,j),...pos(k,l));}for(let j=0;j<=nz;j++)for(let i=0;i<=nx;i++){if(i<nx)line(i,j,i+1,j);if(j<nz)line(i,j,i,j+1);if(i<nx&&j<nz)line(i,j,i+1,j+1);}const buffer=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,buffer);gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(data),gl.STATIC_DRAW);buffers.set(mode,{buffer,count:data.length/2});}
  const location=gl.getAttribLocation(program,'point'),u={};for(const key of ['clock','style','sound','reaction','box','aspect','opacity','tint'])u[key]=gl.getUniformLocation(program,key);
  return {draw(mode,weight,time,audio,options,box,width,height,tint){const mesh=buffers.get(mode);if(!mesh||weight<=0)return;gl.useProgram(program);gl.bindBuffer(gl.ARRAY_BUFFER,mesh.buffer);gl.enableVertexAttribArray(location);gl.vertexAttribPointer(location,2,gl.FLOAT,false,0,0);gl.uniform1f(u.clock,time);gl.uniform1f(u.style,mode);gl.uniform4fv(u.sound,audio);gl.uniform1f(u.reaction,options.static?0:sensitivity(options.reaction));gl.uniform4f(u.box,box.x,box.y,box.width,box.height);gl.uniform1f(u.aspect,width/height);gl.uniform1f(u.opacity,weight*(options.visualOpacity??1)*Math.min(.8,.18+options.brightness*.72));gl.uniform3fv(u.tint,tint);gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);gl.drawArrays(gl.LINES,0,mesh.count);}};
 }
 function canvas(c,mode,weight,time,audio,options,box,w,h){
  const response=options.static?0:sensitivity(options.reaction),bass=audio[0]*response,mid=audio[1]*response,high=audio[2]*response;
  c.save();c.globalAlpha=weight*(options.visualOpacity??1)*Math.min(.8,.18+options.brightness*.72);c.lineWidth=1;const nx=40,nz=22,points=[];for(let j=0;j<=nz;j++){const row=[];for(let i=0;i<=nx;i++){let x,z,y,pz;if(mode===3){x=-2.6+i*5.2/nx;z=-1.7+j*3.4/nz;y=Math.sin(x*2.7+time*1.1)*.16+Math.cos(z*3.1-time*.8)*.16+Math.sin(x*4+z*2-time*1.5)*(.08+bass*.6)+bass*.18+Math.cos(x*7-time)*mid*.34+Math.sin(x*14+z*9-time*2)*high*.1;pz=y*.62+z*.78+5.4;y=y*.78-z*.62;}else{z=-2+j*9/nz;const a=i/nx*Math.PI*2+time*.18+z*.12+Math.sin(z*2-time)*mid*.13,r=1.3+bass*.28+Math.sin(z*1.8-time*.85)*(.12+bass*.32)+Math.cos(a*3+time*.6)*(.06+high*.1);x=Math.cos(a)*r;y=Math.sin(a)*r;pz=z+5;}row.push([(box.x+box.width*(.5+x/Math.max(1,pz)/(w/h)))*w,(box.y+box.height*(.5-y/Math.max(1,pz)))*h]);}points.push(row);}
  for(let j=0;j<=nz;j++){c.strokeStyle=`hsl(${275-j/nz*100},75%,66%)`;c.beginPath();for(let i=0;i<=nx;i++){const p=points[j][i];if(i<nx){c.moveTo(...p);c.lineTo(...points[j][i+1]);}if(j<nz){c.moveTo(...p);c.lineTo(...points[j+1][i]);if(i<nx){c.moveTo(...p);c.lineTo(...points[j+1][i+1]);}}}c.stroke();}c.restore();
 }
 return {create,canvas};
})();
