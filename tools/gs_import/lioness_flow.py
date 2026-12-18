"""Build the spatial Lioness scan using the existing 50k and 200k proxy sets."""
from pathlib import Path
import sys
import tempfile
import zipfile

from scan_archives import lioness, out
from spatial import bake, old


def main(archive):
    base = out / 'lioness.rigs'
    header, _ = old(base)
    with tempfile.TemporaryDirectory(dir=out) as folder:
        tmp = Path(folder)
        with zipfile.ZipFile(archive) as z:
            source, count = lioness(z, tmp)
        if count != header['sourceCount']:
            raise ValueError('Run scan_archives.py lioness for this scan first')
        bake(source, base, out / 'Lioness-Spatial.rigs', middle=tmp / 'middle.ply')


if __name__ == '__main__':
    main(Path(sys.argv[1]))
