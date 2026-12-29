"""Generate small original Stream Deck icons, no external artwork or libraries."""
import struct, sys, zlib
from pathlib import Path
folder=Path(sys.argv[1]);folder.mkdir(parents=True,exist_ok=True)
def triangle(x,y,a,b,c):
    def cross(p,q):return (x-q[0])*(p[1]-q[1])-(p[0]-q[0])*(y-q[1])
    v=[cross(a,b),cross(b,c),cross(c,a)];return not(min(v)<0<max(v))
def symbol(kind,x,y):
    def rect(l,t,r,b):return l<=x<=r and t<=y<=b
    if kind=='play':return triangle(x,y,(.35,.24),(.35,.76),(.78,.5))
    if kind=='pause':return rect(.31,.24,.44,.76) or rect(.56,.24,.69,.76)
    if kind=='previous':return symbol('next',1-x,y)
    if kind=='next':return triangle(x,y,(.22,.27),(.22,.73),(.49,.5)) or triangle(x,y,(.47,.27),(.47,.73),(.74,.5)) or rect(.77,.27,.83,.73)
    if kind=='volume':return rect(.26,.46,.74,.54) or rect(.46,.26,.54,.74)
    if kind=='playlist':return rect(.23,.25,.64,.31) or rect(.23,.43,.64,.49) or rect(.23,.61,.47,.67) or rect(.73,.50,.79,.80) or rect(.61,.62,.91,.68)
    if kind=='tag':return (triangle(x,y,(.22,.38),(.62,.22),(.81,.43)) or triangle(x,y,(.22,.38),(.81,.43),(.47,.79))) and (x-.61)**2+(y-.34)**2>.004
    return rect(.22,.34,.33,.68) or rect(.40,.23,.51,.77) or rect(.58,.39,.69,.61) or rect(.76,.30,.83,.70)
def png(name,size,color,kind):
    rows=[]
    for y in range(size):
        row=bytearray([0])
        for x in range(size):
            nx,ny=x/size,y/size
            edge=min(nx,ny,1-nx,1-ny)
            c=(67,91,105) if edge<.035 else color
            if symbol(kind,nx,ny):c=(245,250,255)
            row.extend((*c,255))
        rows.append(row)
    def chunk(t,data):return struct.pack('!I',len(data))+t+data+struct.pack('!I',zlib.crc32(t+data)&0xffffffff)
    data=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('!IIBBBBB',size,size,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(b''.join(rows)))+chunk(b'IEND',b'')
    (folder/(name+'.png')).write_bytes(data)
for name,size,color,kind in [('plugin',256,(17,40,34),'logo'),('category',28,(17,40,34),'logo'),('action',20,(17,40,34),'logo'),('off',72,(17,27,36),'tag'),('own',72,(16,67,47),'tag'),('peer',72,(16,47,76),'tag')]+[(name,size,(17,27,36),kind) for kind in ['play','pause','next','previous','volume','playlist','tag'] for name,size in [(kind,72),(kind+'-action',20)]]:
    png(name,size,color,kind);png(name+'@2x',size*2,color,kind)
