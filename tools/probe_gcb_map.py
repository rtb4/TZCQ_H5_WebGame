import struct, zlib, json
from collections import deque

src = r"J:\TZCQ_H5_WebGame\captures\objects\03\039fc2d85e3ec7f4cdf2cb16d5b782bdb5a8459e8a054d68fef3a850691a5533.data"
raw = open(src, 'rb').read()
bundle = zlib.decompress(raw)

def i32(buf, off):
    return struct.unpack_from('>i', buf, off)[0]

off = 0
count = i32(bundle, off); off += 4
index = {}
for _ in range(count):
    ln = struct.unpack_from('>H', bundle, off)[0]; off += 2
    name = bundle[off:off+ln].decode('utf-8'); off += ln
    b = i32(bundle, off); off += 4
    e = i32(bundle, off); off += 4
    index[name] = (b, e)
data_off = off
print("parts:", len(index))

scenes = json.load(open(r"J:\TZCQ_H5_WebGame\analysis\baidu-121549018\decoded-config\tables\ScenesConfig.json", encoding='utf-8'))
grid_name = scenes["206001"]["mapfilename"]
print("grid:", grid_name)
b, e = index[grid_name]
part = zlib.decompress(bundle[data_off + b: data_off + e])
cur = 5
magic = i32(part, cur); cur += 4
cw = part[cur]; ch = part[cur+1]; cur += 2
_ = i32(part, cur); cur += 4
_ = i32(part, cur); cur += 4
cols = i32(part, cur); cur += 4
rows = i32(part, cur); cur += 4
print("magic", magic, "cell", cw, ch, "cols", cols, "rows", rows, "len", len(part), "cur", cur)
nodes = part[cur:]

def walk(x, y):
    if x < 0 or y < 0 or x >= cols or y >= rows:
        return False
    return nodes[x * rows + y] & 1 == 1

for label, (x, y) in {"皇宫中心(687,323)": (687, 323), "城门(630,395)": (630, 395),
                      "左(528,294)": (528, 294), "上(634,189)": (634, 189), "右(735,290)": (735, 290),
                      "入口(617,269)": (617, 269), "旗(629,283)": (629, 283)}.items():
    print(label, "walkable=", walk(x, y))

def reach(src, dst, limit=400000):
    seen = {src}; q = deque([src])
    while q:
        c = q.popleft()
        if c == dst: return True
        x, y = c
        for nx, ny in ((x+1,y),(x-1,y),(x,y+1),(x,y-1)):
            if (nx,ny) not in seen and walk(nx,ny):
                seen.add((nx,ny)); q.append((nx,ny))
                if len(seen) > limit: return None
    return False

print("617,269 -> 687,323:", reach((617,269),(687,323)))
print("617,269 -> 629,283:", reach((617,269),(629,283)))
