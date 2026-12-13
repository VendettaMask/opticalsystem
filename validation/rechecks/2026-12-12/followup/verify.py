"""Check every raw channel against a second, independent ZOS-API capture."""
from pathlib import Path
import csv
import hashlib
import json
import numpy as np
from PIL import Image

folder = Path(__file__).resolve().parent
checks = folder.parents[1]
repo = folder.parents[3]
earlier = folder.parent/'accuracy'
target = folder/'delivery'
def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()
def pixels(path):
    with Image.open(path) as bitmap:
        assert bitmap.size == (640,480)
        return np.array(bitmap.convert('RGB'), dtype=np.int16)
def read(path):
    return json.loads(path.read_bytes())
def get_stats(delta, region):
    scores = delta[region].astype(float)
    y,x,c = np.unravel_index(np.where(region[:,:,None], delta, -1).argmax(),delta.shape)
    return dict(count=scores.size, mae=float(scores.mean()), rms=float(np.sqrt((scores*scores).mean())),
                max=int(scores.max()), at=[int(x),int(y),'RGB'[c]])
yy,xx = np.indices((480,640))
regions = dict(full=xx>=0, right16=xx>=624, interior=(xx>=16)&(xx<624)&(yy>=16)&(yy<464))
report = dict(releaseCore=sha(repo/'src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.Core.dll'),
              samples=[])
for native in read(folder/'native/native-image-controls.json'):
    name = native['file']
    zmx = repo/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal'/(name+'.ZMX')
    assert sha(zmx) == native['originalSha256']
    raw = folder/'native'/name/'source-x1.png'
    ref = pixels(raw)
    archived = checks/'2026-11-29/full-resolution-image/native'/name/'photo-on.png'
    assert np.array_equal(ref,pixels(archived)) and ref.size==921600
    controls = {str(i): pixels(checks/'2026-12-08/continuation/native-source-convergence'/name/f'source-x{i}.png')
                for i in (2,4)}
    result = dict(name=name, nativeImage=sha(raw), archivedImage=sha(archived), captureDelta=0)
    old = None
    for stage,path in [('original',earlier/'before'),('previous',earlier/'after'),('current',target)]:
        data = next(row for row in read(path/'image-comparison.json') if row['Name']==name)
        config = {k:v for k,v in data['settings'].items() if k!='OutputFile'}
        assert sha(Path(config['SourceFile'])) == native['inputSha256']
        if old is None: old = config
        assert old == config
        product = path/(name+'.png')
        image = pixels(product)
        delta = abs(image-ref)
        stat = {key:get_stats(delta,mask) for key,mask in regions.items()}
        assert stat['full']['max']==data['maximum'] and stat['full']['mae']==data['mae']
        stat['imageHash'] = sha(product)
        stat['differentSourceDensityMae'] = {key:float(abs(image-r).mean()) for key,r in controls.items()}
        result[stage] = stat
        if stage=='current':
            with (target/(name+'-top100.csv')).open('w',encoding='utf8',newline='') as stream:
                writer=csv.writer(stream)
                writer.writerow(('x','y','channel','Zemax','release','absoluteError'))
                for index in np.argsort(-delta.ravel(),kind='stable')[:100]:
                    y,x,c=np.unravel_index(index,delta.shape)
                    writer.writerow([x,y,'RGB'[c],ref[y,x,c],image[y,x,c],delta[y,x,c]])
    for k in regions:
        a,b,c=[result[v][k] for v in ('original','previous','current')]
        print(name,k,[(round(v['mae'],6),v['max']) for v in (a,b,c)])
        assert c['mae']<=min(a['mae'],b['mae']) and c['max']<min(a['max'],b['max'])
    report['samples'].append(result)
assert len(report['samples'])==2
(target/'full-verification.json').write_text(json.dumps(report,indent=2),encoding='utf8')
