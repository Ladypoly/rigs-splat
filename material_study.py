"""Compare material-specific combinations of two aligned Adaptive fits on the same poses."""
from pathlib import Path
import numpy as np
from rigs import pack, unpack, write_blocks

OUT = Path('outputs/Detail')
VARIANTS = {'eye-fit': [2], 'gloss-fit': [2, 3, 4], 'creature-fit': [0,1,2,3,4],
            'split-fit': [0,1,2,3,4,5]}


def build():
    from temporal import read_blocks
    from viewer import standalone
    meta, base = read_blocks(OUT/'Adaptive.rigs', 4)
    other, glossy = read_blocks(OUT/'protected-32.rigs', 4)
    assert base[5:] == glossy[5:]
    for k in meta.keys() - {'sizes', 'ambient'}:
        assert meta[k] == other[k], k
    assert meta['atlas'][0] == 30 and len(meta['ambient']) == 6
    stride = 11 + 3*len(meta['keyframes'])
    for name, materials in VARIANTS.items():
        m = dict(meta)
        m['ambient'] = [other['ambient'][k] if k in materials else value
                        for k, value in enumerate(meta['ambient'])]
        a, b = [unpack(blocks[0], np.prod(m['atlas']), 3).reshape(6, -1, 3)
                for blocks in (base, glossy)]
        a[materials] = b[materials]
        blocks = [pack(a.reshape(-1, 3))]
        for i, size in enumerate(m['layers'], start=1):
            x, y = [unpack(src[i], size, stride) for src in (base, glossy)]
            assert np.array_equal(x[:, :10], y[:, :10])
            pick = np.isin(x[:, 9], materials)
            x[pick, 10] = y[pick, 10]
            if name == 'split-fit':
                # Preserve the protected eye fit. Use the plain base color elsewhere.
                pick = x[:, 9] == 2
            x[pick, 11:] = y[pick, 11:]
            blocks.append(pack(x))
        blocks.extend(base[5:])
        path = OUT/(name+'.rigs')
        if not path.exists():
            write_blocks(path, m, blocks, 4)
        actual, stored = read_blocks(path, 4)
        assert stored == blocks and actual['ambient'] == m['ambient']
        standalone(path, path.with_suffix('.html'))
        print(name, path.stat().st_size)


def publish():
    import json
    from detail_study import detail_scores, read
    data = read(OUT/'material-metrics.json')
    study = read(OUT/'study.json')
    data['candidate'] = 'creature-fit'
    data['labels'] = {'Adaptive':'24 passes', 'protected-32':'32 passes', 'eye-fit':'Eyes only',
                      'gloss-fit':'Three materials', 'split-fit':'Split color', 'creature-fit':'Creature 32 / branch 24'}
    data['allocation'] = study['allocation']
    assert len(data['views']) == 36
    for k in ['Adaptive', 'protected-32']:
        assert data[k]['roi_psnr_db'] == study[k]['roi_psnr_db']
    detail_scores(data, {k:OUT/(k+'.rigs') for k in data['labels']})
    data['wins'] = sum(v[data['candidate']]['psnr'] > v['protected-32']['psnr'] for v in data['views'])
    result = json.dumps(data, indent=2)
    (OUT/'material-study.json').write_text(result, encoding='utf8')
    template = Path('web/detail_compare.html').read_text('utf8')
    (OUT/'materials.html').write_text(template.replace('__RESULTS__',result), encoding='utf8')


if __name__ == '__main__':
    import sys
    if '--publish' in sys.argv:
        publish()
    else:
        build()
