from common import *
import hashlib

def digest(a):
    return hashlib.sha256(a.astype('uint8').tobytes(order='C')).hexdigest()
def stats(frame, native):
    res={}
    delta=abs(frame-native)
    for key,(mae,maximum,sums) in metric(frame,native).items():
        mask=regions[key]
        worst=np.argwhere((delta==maximum)&mask[:,:,None])
        y,x,c=map(int,worst[0])
        res[key]=dict(pixels=int(mask.sum()),mae=mae,max=maximum,
                      rms=float(np.sqrt(np.mean(delta[mask].astype(float)**2))),
                      rgbAbsoluteSum=sums,peaks=len(worst),firstAt=[x,y,'RGB'[c]],
                      actual=int(frame[y,x,c]),native=int(native[y,x,c]))
    res['pixelsAtLeast64']=int((delta.max(axis=2)>=64).sum())
    return res

rows=[]
for name in names:
    native,previous,planes=system(name)
    predicted=np.array([current(*p) for p in planes])
    raw=np.array([np.fromfile(root/'bin'/f'{name}-{i}.bin','<f8').reshape(h,w) for i in range(3)])
    image=display(raw)
    residual=np.max(abs(predicted-raw),axis=(1,2))
    assert np.array_equal(display(predicted),image)
    assert np.array_equal(display([current(*p,prior_edge=True) for p in planes]),previous)
    before,after=stats(previous,native),stats(image,native)
    for region in regions:
        assert after[region]['mae']<=before[region]['mae']
        assert after[region]['max']<=before[region]['max']
        assert np.all(np.array(after[region]['rgbAbsoluteSum'])<=before[region]['rgbAbsoluteSum'])
    diff=abs(image-native)-abs(previous-native)
    print(name,residual,'max before/after',before['full']['max'],after['full']['max'])
    print(after)
    rows.append(dict(name=name,hashBefore=digest(previous),hashAfter=digest(image),native=digest(native),
        maxFloatReplayDiff=residual.tolist(),replayMismatchedBytes=0,channelsCompared=int(diff.size),
        closer=int((diff<0).sum()),farther=int((diff>0).sum()),before=before,after=after))
(root/'full-field.json').write_text(json.dumps(rows,indent=2)+'\n',encoding='utf-8')
