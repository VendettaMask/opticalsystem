"""Match the independent Meep 1.25.0 log and the two product CSVs."""
import csv
import re
import sys
from pathlib import Path

here = Path(__file__).resolve().parent
if not __debug__:
    raise RuntimeError('Run this comparison without -O')
app = here.parents[3] / 'artifacts/meep-mixed'
if len(sys.argv) > 1:
    log = Path(sys.argv[1]).read_text(encoding='utf-8')
    # Guile writes and C++ status messages can interleave even within a number.
    log = re.sub(r'on time step \d+ \(time=[\d.eE+-]+\), [\d.eE+-]+ s/step\n', '', log)
    log, end = re.subn(r'\nElapsed run time = [\d.eE+-]+ s\n', '', log)
    assert end == 1 and '(4048 timesteps)' in log
    for name, header, count in [('trace', 'step,Hy,Ex', 4049), ('phasor', 'step,x_um,y_um,z_um,re,im', 50)]:
        data = [s[len(name)+1:] for s in log.splitlines() if s.startswith(name + ',')]
        assert len(data) == count
        (here / (name+'.csv')).write_text('\n'.join([header,*data])+'\n',encoding='ascii',newline='\n')


def rows(file):
    with file.open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))


traces = rows(here/'trace.csv')
fields = rows(here/'phasor.csv')
app_trace = rows(app/'trace.csv')
app_fields = rows(app/'field.csv')
assert len(traces) == 4049 and len(app_trace) == 8098 and len(fields) == len(app_fields) == 50
summary = ['id,component,nm,steps,samples,max_trace_error,pixels,max_complex_error']
for index,(component,nm) in enumerate([('Hy','600'),('Ex','550')]):
    t, f = [], []
    for i, row in enumerate(traces):
        r = app_trace[index*4049+i]
        assert r['monitor_id'] == str(index+1) and r['component'] == component
        assert row['step'] == r['step'] == str(i)
        t.append(abs(float(row[component])-float(r['raw_real'])))
        assert float(r['raw_imag']) == 0 and t[-1] <= 2e-12, (i,t[-1])
    for i in range(25*index, 25*(index+1)):
        a, b = fields[i], app_fields[i]
        assert a['step'] == b['step'] == '4048' and b['wavelength_nm'] == nm
        assert b['monitor_id'] == str(index+1) and b['component'] == component
        assert all(abs(1000*float(a[c+'_um'])-float(b[c+'_nm'])) < 1e-12 for c in 'xyz')
        f.append(abs(complex(float(a['re']),float(a['im'])) -
                     complex(float(b['raw_dft_real']),float(b['raw_dft_imag']))))
        assert f[-1] <= 1e-13, (i, f[-1])
    summary.append(f'{index+1},{component},{nm},4048,{len(t)},{max(t)},{len(f)},{max(f)}')
print('\n'.join(summary))
(here/'comparison.csv').write_text('\n'.join(summary)+'\n',encoding='ascii',newline='\n')
