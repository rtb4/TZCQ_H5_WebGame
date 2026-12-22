import struct, zlib, json
src = r"J:\TZCQ_H5_WebGame\captures\objects\03\039fc2d85e3ec7f4cdf2cb16d5b782bdb5a8459e8a054d68fef3a850691a5533.data"
bundle = zlib.decompress(open(src,'rb').read())
def i32(b,o): return struct.unpack_from('>i',b,o)[0]
off=0; cnt=i32(bundle,off); off+=4; idx={}
for _ in range(cnt):
    ln=struct.unpack_from('>H',bundle,off)[0]; off+=2
    nm=bundle[off:off+ln].decode(); off+=ln
    a=i32(bundle,off); off+=4; e=i32(bundle,off); off+=4; idx[nm]=(a,e)
doff=off
b,e=idx['map20018']; part=zlib.decompress(bundle[doff+b:doff+e])
cur=5; cur+=4; cw=part[cur]; ch=part[cur+1]; cur+=2; cur+=4; cur+=4
cols=i32(part,cur); cur+=4; rows=i32(part,cur); cur+=4
nodes=part[cur:]
def w(x,y): return 0<=x<cols and 0<=y<rows and nodes[x*rows+y]&1==1
def show(x0,x1,y0,y1):
    for y in range(y0,y1+1):
        print(f"{y:4d} " + "".join('.' if w(x,y) else '#' for x in range(x0,x1+1)))
    print("     "+"".join(str(x//100%10) for x in range(x0,x1+1)))
    print("     "+"".join(str(x//10%10) for x in range(x0,x1+1)))
print("== 皇宫菱形 680..695 x 314..332")
show(680,695,314,332)
print()
print("== 内城/旗 620..640 x 275..292")
show(620,640,275,292)
