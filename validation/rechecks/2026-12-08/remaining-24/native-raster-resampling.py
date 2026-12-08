"""Independent full-resolution column codes to distinguish filtering from edge support."""
import sys, hashlib
from pathlib import Path
repo, out = map(Path, sys.argv[1:3]); out.mkdir(parents=True,exist_ok=True)
original = repo/'validation/rechecks/2026-12-08/remaining-25-edge/native-raster-columns.py'
code = original.read_text(encoding='utf8')
code = code.replace("for pattern in ('edge-columns',):", "for pattern in ('alternating-columns','column-ramp'):")
code = code.replace("if pattern=='edge-columns':", "if pattern in ('alternating-columns','column-ramp'):")
code = code.replace("(255 if x==639 else 0,255 if x==0 else 0,128)",
                    "((255 if x%2 else 0) if pattern=='alternating-columns' else x%256,(x//256)*90,128)")
(out/'executed-capture.py').write_text(code,encoding='utf8')
(out/'source-script-sha256.txt').write_text(hashlib.sha256(original.read_bytes()).hexdigest(),encoding='utf8')
exec(compile(code,str(out/'executed-capture.py'),'exec'))
