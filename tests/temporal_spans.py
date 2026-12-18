"""Compare exact predictors using the same motion tree and unchanged appearance."""
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'research'))
from temporal import (BASE,ROOT,source,motion_tree,pose_block,references)
from concurrent.futures import ThreadPoolExecutor
import json


def benchmark():
    *_,x = source(BASE)
    order,parent = motion_tree(x)
    x = x[:,order].copy()
    cache = {}
    def size(args):
        i,pair = args
        return len(pose_block(x,i,pair,parent))
    rows = []
    with ThreadPoolExecutor(max_workers=6) as pool:
        for span in (1,4,8,12,16,18,24,32):
            refs = references(len(x),span)
            missing = [k for k in enumerate(refs) if k not in cache]
            cache.update(zip(missing,pool.map(size,missing)))
            sizes = [cache[k] for k in enumerate(refs)]
            def dependencies(i):
                if not refs[i]:
                    return {i}
                l,r = refs[i]
                return {i}|dependencies(l)|dependencies(r)
            seeks = [dependencies(i) for i in range(len(x))]
            costs = [sum(sizes[i] for i in s) for s in seeks]
            row = dict(span=span,poses=sum(sizes),anchors=refs.count(None),
                       worst_blocks=max(map(len,seeks)),max_bytes=max(costs),mean_bytes=round(sum(costs)/len(costs)))
            print(row,flush=True)
            rows.append(row)
    (ROOT/'spans.json').write_text(json.dumps(rows,indent=2))


if __name__ == '__main__':
    benchmark()
