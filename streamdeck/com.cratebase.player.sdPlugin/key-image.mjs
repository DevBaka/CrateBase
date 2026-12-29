const escape = text => String(text).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&apos;'}[c]));
const width = (text,size) => Array.from(text).reduce((sum,c)=>sum+(/[ilI1.,: ]/.test(c)?.3:/[MW@]/.test(c)?.9:.58)*size,0);
export function linesFor(text,size=26,maxLines=3) {
  const words=String(text).trim().split(/\s+|(?<=[/·-])/u).filter(Boolean);const lines=[];let current='';
  for (const word of words) {
    if(current&&width(`${current} ${word}`,size)>124){lines.push(current);current='';}
    for(const char of Array.from(word)){if(width(current+char,size)>124){lines.push(current);current='';}current+=char;}
    current+=' ';
  }
  if(current.trim())lines.push(current.trim());
  const result=lines.slice(0,maxLines).map(s=>s.trim());if(lines.length>maxLines)result[maxLines-1]=result[maxLines-1].slice(0,-1)+'…';return result.length?result:['Tag'];
}
function text(lines,center,size,color='#ffffff',lineHeight=size*1.12) {
  return lines.map((line,i)=>`<text x="72" y="${center+size*.34+(i-(lines.length-1)/2)*lineHeight}" text-anchor="middle" font-family="Arial,Segoe UI,sans-serif" font-size="${size}" font-weight="700" fill="${color}">${escape(line)}</text>`).join('');
}
export function keySvg(kind,settings={},state=null) {
  const tag=kind==='tag'?state?.tags?.find(t=>t.key===(settings.field||'club')):null;const own=tag?.own;const peer=tag?.peer;
  const active=own||kind==='toggle'&&state?.playing;
  const border=!state?'#536272':active?'#33e9a1':peer?'#66b8ff':'#405667';
  const background=active?'#10432f':peer?'#102f4c':'#111b24';
  const label=tag?.label||settings.label||settings.field||'Club';
  const ink=state?'#ffffff':'#a9b5c2';let content='';
  if(kind==='tag')content=text(linesFor(label,26),state?72:62,26,ink);
  else if(kind==='next'||kind==='previous'){
    const shape='<path d="M39 31L74 61L39 91Z M72 31L107 61L72 91Z"/><rect x="108" y="31" width="8" height="60" rx="2"/>';
    content=`<g fill="${ink}"${kind==='previous'?' transform="translate(144 0) scale(-1 1)"':''}>${shape}</g>`+text([kind==='next'?'Weiter':'Zurück'],116,23,ink);
  }else if(kind==='toggle'){
    content=state?.playing?`<g fill="${ink}"><rect x="45" y="29" width="19" height="62" rx="3"/><rect x="80" y="29" width="19" height="62" rx="3"/></g>`:`<path d="M49 27L105 60L49 93Z" fill="${ink}"/>`;
    content+=text([state?.playing?'Pause':'Play'],116,24,ink);
  }else if(kind==='volume'){
    const down=settings.direction==='down';const step=Number(settings.step);const value=Number.isFinite(step)&&step>=.1&&step<=100?step:5;
    content=`<g stroke="${ink}" stroke-width="9" stroke-linecap="round"><path d="M45 42H99"/>${down?'':'<path d="M72 15V69"/>'}</g>`+text([`${down?'−':'+'}${value} %`],89,25,ink)+text([state?`${Number(state.volume.toFixed(1))} %`:'Offline'],120,21,state?'#c3d5e0':ink);
  }else if(kind==='playlist'){
    content=`<g fill="none" stroke="${ink}" stroke-width="6" stroke-linecap="round"><path d="M37 29H83 M37 45H83 M37 61H66 M99 44V72 M85 58H113"/></g>`;
    content+=text(linesFor((settings.playlistLabel||'Playlist wählen').split(' / ').at(-1),21,2),105,21,ink,24);
  }
  if(!state&&kind!=='volume')content+=text(['Offline'],130,16,'#a9b5c2');
  return `<svg xmlns="http://www.w3.org/2000/svg" width="144" height="144" viewBox="0 0 144 144"><rect x="2" y="2" width="140" height="140" rx="14" fill="${background}" stroke="${border}" stroke-width="3"/>${content}</svg>`;
}
export function keyImage(kind,settings,state){return `data:image/svg+xml,${encodeURIComponent(keySvg(kind,settings,state))}`;}
