"""Full-source ordinary trace ablations and paired fixed-ray intersection checks."""
from native import *
sys.path.insert(0,str(base.parent/'crystal'))
import importlib.util
spec=importlib.util.spec_from_file_location("ray_capture",base.parent/"crystal/native.py")
capture=importlib.util.module_from_spec(spec);spec.loader.exec_module(capture)
def controls(app,s,tmp):
    report=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],cases={})
    target=base/'controls';target.mkdir(exist_ok=True)
    capture.here=target
    for key,src in zip(('demo','opt'),files[1:]):
        raw=src.read_bytes();original=decode(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',original)[0].split()[1:]))
        entry=report['cases'][key]=dict(file=src.name,sha=sha(src),groups={})
        for wl in ([1,2,3] if key=='demo' else [1]):
            # Common repeatable illumination is necessary to isolate the effects of a flag.
            text=re.sub(r'NSCS 6 1 [^\r\n]*',lambda m:' '.join(m[0].split()[:-2]+['1','0']),original,count=1)
            text=re.sub(r'NSCS 7 3 \d+', 'NSCS 7 3 0',text,count=1)
            text=re.sub(r'NSOD 4 \S+', 'NSOD 4 '+str(wl),text,count=1)
            empty=re.sub(r'(?m)^(?:BLNK|DMFS|NSDD|NSLT|OPGT|REAB|REAY|DIVI|TRAC|MNCA|MXCA|MNEA|MNCG|MXCG|MNEG)\b[^\r\n]*','',text)
            trials=[('base',text),('noMfe',empty)]
            if key=='demo':
                trials.extend([('noAR',re.sub(r'(NSCS 1 \d+ )AR\b',r'\1_NONE_',text)),('noEnv',text.replace('ENVD 20 1 1','ENVD 20 1 0'))])
            results=entry['groups'][wl]={}
            for label,content in trials:
                variant=f'{key}-{wl}-{label}'
                pp=tmp/(variant+'.ZMX')
                pp.write_text(content,encoding='utf-16',newline='')
                assert s.LoadFile(str(pp),False)
                result=results[label]=dict(MFE=s.MFE.NumberOfOperands,env=s.SystemData.Environment.AdjustIndexToEnvironment)
                if wl==1:result['full']=doTrace(s,'controls/'+variant,settings)
                ctl=capture.trace(s,tmp,variant,settings,1,64,[s.NCE.NumberOfObjects])
                result['trace']=ctl;dump('controls',report)
        assert entry['sha']==sha(src)
if __name__=='__main__':execute(controls)
