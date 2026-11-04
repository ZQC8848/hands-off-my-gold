import csv,sys,statistics as st,collections
rows=[r for r in csv.reader(l for l in open(sys.argv[1]) if not l.startswith('#'))][1:]
R=[(float(r[0]),int(r[1]),float(r[2]),float(r[3]),float(r[4]),int(r[5]),r[6] if len(r)>6 else '') for r in rows]
print("frames",len(R),"t",R[0][0],R[-1][0]," gpu>0 frames",sum(1 for r in R if r[4]>0))
def stats(xs):
    xs=sorted(xs); n=len(xs)
    return f"n={n:5d} avg={st.mean(xs):6.2f} p50={xs[n//2]:6.2f} p95={xs[int(n*.95)]:6.2f} max={xs[-1]:7.2f} >11.1={sum(x>11.6 for x in xs)/n*100:5.1f}% >22={sum(x>22 for x in xs)}"
idle=[r for r in R if r[6]=='']
print("IDLE dt ",stats([r[2] for r in idle])); print("IDLE cpu",stats([r[3] for r in idle]))
g=collections.defaultdict(list)
for r in R:
    if r[6] and '|' not in r[6]: g[r[6]].append(r)
mixed=[r for r in R if '|' in r[6]]
print("mixed frames",len(mixed))
for k,v in sorted(g.items(),key=lambda kv:-st.mean(x[2] for x in kv[1])):
    print(f"{k:12s} dt {stats([r[2] for r in v])} | cpu avg {st.mean(r[3] for r in v):5.2f} p95 {sorted(r[3] for r in v)[int(len(v)*.95)]:5.2f} | part max {max(r[5] for r in v)}")
# spawn frames: first frame each new vfx appears, and next 5 frames max dt
print("\nspawn spikes (max dt in spawn frame..+5):")
prev=set(); sp=collections.defaultdict(list)
for i,r in enumerate(R):
    cur=set(r[6].split('|')) if r[6] else set()
    for n in cur-prev:
        sp[n].append(max(x[2] for x in R[i:i+6]))
    prev=cur
for k,v in sorted(sp.items()): print(f"{k:12s} first={v[0]:6.1f} rest={[round(x,1) for x in v[1:]]}")
# top 15 worst frames
print("\nworst frames:")
for r in sorted(R,key=lambda r:-r[2])[:15]: print(f"t={r[0]:8.2f} dt={r[2]:6.1f} cpu={r[3]:6.1f} part={r[5]} vfx={r[6]}")
