"""Run in the OpenEXR environment once the PC WebGL captures are ready."""
from pathlib import Path
from surface_score import main
from progress import report
for key,label in [('wide','1×'),('mid','2×'),('close','4×')]:
    folder=Path('outputs/V6')/key
    report('RIGS v6 | Measuring image quality',f'Comparing 36 held-out {label} views with Blender at 576 × 576. Scoring the subject, branch, eyes and silhouette.')
    main(folder,('v5','v6','mobile'),detail=True,references=None if key=='wide' else folder)
