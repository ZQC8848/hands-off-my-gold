import csv,sys,statistics as st,collections,bisect
S=sys.argv[1]  # folder holding t_frames.csv / t_gpu.csv / t_freq.csv
CSV=sys.argv[2]  # device perf_*.csv
def rd(p): return list(csv.DictReader(open(p)))
F=rd(S+'/t_frames.csv'); G=rd(S+'/t_gpu.csv'); FR=rd(S+'/t_freq.csv')
C=[r for r in csv.reader(l for l in open(CSV) if not l.startswith('#'))][1:]
fl=lambda x: float(x) if x not in ('',None) else 0.0
# Align on the startup hitch: the longest frame near the start of each record. Searching the whole
# record can pick a later pause instead (taking the headset off suspends the app for minutes).
mi=max(range(min(len(F),3000)),key=lambda i:fl(F[i]['main_ms']))
ci=max(range(min(len(C),3000)),key=lambda i:float(C[i][2]))
off=mi-ci
print("align trace idx",mi,"csv idx",ci,"off",off, F[mi]['main_ms'], C[ci][2])
# check alignment quality
d=[abs(fl(F[i+off]['main_ms'])-float(C[i][2])) for i in range(len(C)) if 0<=i+off<len(F)]
print("median |main-dt| ms",round(st.median(d),3),"p90",round(sorted(d)[int(len(d)*.9)],2))
gts=[int(g['ts']) for g in G]
def gpu_for(i):
    t0=int(F[i]['ts']); t1=int(F[i+1]['ts']) if i+1<len(F) else t0+20_000_000
    j=bisect.bisect_left(gts,t0-2_000_000); 
    v=[fl(G[k]['ms']) for k in range(j,min(j+4,len(G))) if t0-2_000_000<=gts[k]<t1]
    return max(v) if v else None
grp=collections.defaultdict(list)
for i,c in enumerate(C):
    k=i+off
    if not (0<=k<len(F)-1): continue
    lab=c[6] if len(c)>6 else ''
    lab='IDLE' if lab=='' else lab
    f=F[k]; grp[lab].append((float(c[2]),fl(f['main_ms']),fl(f['xr_ms']),fl(f['render_ms']),fl(f['sendstart_ms']),fl(f['script_ms']),fl(f['hands_ms']),fl(f['phys_ms']),gpu_for(k)))
def m(v): return round(st.mean(v),2)
print(f"{'effect':55s} n    dt   main  xrWait render sendSt script hands phys | gpuFence avg p95")
for lab,v in sorted(grp.items(),key=lambda kv:-st.mean(x[0] for x in kv[1])):
    if len(v)<40: continue
    g=sorted(x[8] for x in v if x[8] is not None)
    print(f"{lab[:55]:55s} {len(v):4d} "+" ".join(f"{m([x[j] for x in v]):6.2f}" for j in range(8))+f" | {m(g):6.2f} {g[int(len(g)*.95)]:6.2f}")
# gpu freq during test window
t0=int(F[off]['ts']); t1=int(F[min(len(F)-1,off+len(C))]['ts'])
print("\nGPU freq changes in test window:")
pts=[(int(r['ts']),float(r['value'])) for r in FR]
dist=collections.Counter(); prev=None
for ts,v in pts:
    if prev and ts>t0: dist[prev[1]]+= (min(ts,t1)-max(prev[0],t0))/1e9
    prev=(ts,v)
if prev and prev[0]<t1: dist[prev[1]]+=(t1-max(prev[0],t0))/1e9
for k,v in sorted(dist.items()): 
    if v>0: print(f"  {k/1000:.0f} MHz: {v:.1f}s")
