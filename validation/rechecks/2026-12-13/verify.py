"""Check every raw channel against a second, independent ZOS-API capture."""
from pathlib import Path
import argparse
import csv
import hashlib
import json
import numpy as np
from PIL import Image
from seq.edge_view import write_difference

here=Path(__file__).resolve().parent
folder=here.parent/'2026-12-12/followup'
checks = folder.parents[1]
repo = folder.parents[3]
earlier = folder.parent/'accuracy'
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--capture', type=Path, help='Current Release PNGs and settings receipts from the probe.')
parser.add_argument('--output', type=Path)
args = parser.parse_args()
target = args.output or (args.capture/'verification' if args.capture else here/'verification')
target.mkdir(parents=True,exist_ok=True)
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
if args.capture is not None:
    assert (args.capture/'core.sha256').read_text().strip().lower()==report['releaseCore']
edge_views = []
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
    stage_errors = {}
    for stage,path in [('original',earlier/'before'),('previous',earlier/'after'),('dec12',folder/'delivery'),
                       ('initialProjection',here/'initial-projection'),
                       ('firstRelease',here/'seq/registration/previous'),('priorRim',here/'seq/registration/prior-rim'),
                       ('preSpectrum',here/'seq/registration/pre-spectrum'),('preEdge',here/'edge-next/previous'),
                       ('preAngle',here/'image-refine/before'),('current',args.capture or here/'verification')]:
        captured = stage=='current' and args.capture is not None
        data = dict(settings=read(path/(name+'.settings.json'))) if captured else next(
            row for row in read(path/'image-comparison.json') if row['Name']==name)
        config = {k:v for k,v in data['settings'].items() if k!='OutputFile'}
        source = Path(config['SourceFile'].replace('\\','/')).name
        assert sha(repo/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Images'/source)==native['inputSha256']
        config['SourceFile']=source
        if old is None: old = config
        assert old == config
        product = path/(name+'.png')
        image = pixels(product)
        delta = abs(image-ref)
        if stage in ('priorRim','preSpectrum','preEdge','preAngle','current'):
            stage_errors[stage] = (image,delta)
        stat = {key:get_stats(delta,mask) for key,mask in regions.items()}
        if not captured:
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
        for earlier_stage in ('dec12','initialProjection','firstRelease','priorRim','preSpectrum','preEdge','preAngle'):
            assert c['mae'] <= result[earlier_stage][k]['mae']
            assert c['max'] <= result[earlier_stage][k]['max']
    prior_frame, prior_delta = stage_errors['priorRim']
    old_frame, old_delta = stage_errors['preSpectrum']
    edge_frame, edge_delta = stage_errors['preEdge']
    angle_frame, angle_delta = stage_errors['preAngle']
    new_frame, new_delta = stage_errors['current']
    # The previous change was isolated to the rim. A spectral correction
    # affects the field, so check both that historical invariant and every
    # interior/full/border MAE and peak independently against the new result.
    assert np.array_equal(prior_frame[regions['interior']],old_frame[regions['interior']])
    assert np.all(old_delta.sum(axis=(0,1)) <= prior_delta.sum(axis=(0,1)))
    for mask in [~regions['interior'],*regions.values()]:
        assert np.all(new_delta[mask].sum(axis=0) <= old_delta[mask].sum(axis=0))
        assert new_delta[mask].max() <= old_delta[mask].max()
        assert np.all(edge_delta[mask].sum(axis=0) <= old_delta[mask].sum(axis=0))
        assert np.all(new_delta[mask].sum(axis=0) <= edge_delta[mask].sum(axis=0))
        assert np.all(new_delta[mask].sum(axis=0) <= angle_delta[mask].sum(axis=0))
        assert new_delta[mask].max() <= angle_delta[mask].max() <= edge_delta[mask].max() <= old_delta[mask].max()
    assert old_delta[~regions['interior']].sum() <= prior_delta[~regions['interior']].sum()
    assert np.all(new_delta.sum(axis=(0,1)) <= old_delta.sum(axis=(0,1)))
    border = ~regions['interior']
    assert new_delta[border].sum() <= old_delta[border].sum()
    def stats(errors):
        return dict(rgbMae=errors.mean(axis=(0,1)).tolist(),borderMae=float(errors[border].mean()),
                    pixelsAtLeast64=int(np.count_nonzero(errors.max(axis=2)>=64)))
    result['rimAudit']=dict(name=name,prior=stats(old_delta),current=stats(new_delta),
                            changedInteriorValues=int(np.count_nonzero(new_frame[~border]!=old_frame[~border])),
                            largerErrors=int(np.count_nonzero(new_delta>old_delta)),
                            smallerErrors=int(np.count_nonzero(new_delta<old_delta)))
    result['stepAudit']=dict(name=name,prior=stats(angle_delta),current=stats(new_delta),
                             changedInteriorValues=int(np.count_nonzero(new_frame[~border]!=angle_frame[~border])),
                             largerErrors=int(np.count_nonzero(new_delta>angle_delta)),
                             smallerErrors=int(np.count_nonzero(new_delta<angle_delta)))
    edge_views.append((name,angle_delta[:,-16:,:].max(axis=2),new_delta[:,-16:,:].max(axis=2)))
    report['samples'].append(result)
assert len(report['samples'])==2
(target/'rim-audit.json').write_text(json.dumps([s['rimAudit'] for s in report['samples']],indent=2)+'\n',encoding='utf8')
(target/'step-audit.json').write_text(json.dumps([s['stepAudit'] for s in report['samples']],indent=2)+'\n',encoding='utf8')
(target/'full-verification.json').write_text(json.dumps(report,indent=2),encoding='utf8')
write_difference(target/'edge-step.svg', edge_views)
