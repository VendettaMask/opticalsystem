"""How often do unequal cells have a sub-micron-fraction chord? Does not filter the optical calculation."""
from pathlib import Path
import numpy as np
import gzip,json
cases={}
for label in ('continued-original','continued-edited'):
    count=255025
    event=np.frombuffer(gzip.decompress(Path('events-'+label+'.gz').read_bytes()),'<f8')[:count]
    native=np.frombuffer(gzip.decompress(Path(label+'.DDV.gz').read_bytes()),'<f8',offset=628)[::5]
    cell=np.frombuffer(gzip.decompress(Path('thin-'+label+'.gz').read_bytes()),'<i4').reshape(3,count)
    assert np.array_equal(np.rint(event*1e6),cell[0])
    difference=np.rint((event-native)*1e6).astype(int)
    short=cell[1]
    neighbor=cell[2]
    cases[label]=dict(numberOfCells=count,more=int(sum(difference>0)),less=int(sum(difference<0)),
        incidentHitsDifference=int(sum(difference)),sub1nmChords=int(sum(short)),
        moreWithSub1nmChord=int(np.sum((difference>0)&(short>0))),
        lessImmediatelyFollowingSub1nmChord=int(np.sum((difference<0)&(neighbor>0))),
        sub1nmChordsInExcessCells=int(np.sum(short[difference>0])))
Path('thin.json').write_text(json.dumps(cases,indent=2))
print(cases)
