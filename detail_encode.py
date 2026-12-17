"""Encode the adaptive fit through the existing, lossless RGS4 player path."""
from detail_model import OUT,ROOT,model
from surface_codec import encode
from temporal import encode as compress
from viewer import standalone
from progress import report
import sys

def build(key):
    clip=OUT/f'{key}.rigs'
    data=OUT/('fit-24.npz' if key=='Adaptive' else key+'.npz')
    source=OUT/f'{key}-source.rigs'
    if not source.exists():
        encode(ROOT,source,model(),data)
    report('Adaptive detail · Temporal compression',f'Encoding {key} with the v4 codec. Preserving 200,000 persistent IDs and 72 poses.')
    compress(source,clip)
    standalone(clip,OUT/f'{key}.html')


if __name__=='__main__':
    for key in sys.argv[1:] or ['initial','Adaptive']:
        build(key)
