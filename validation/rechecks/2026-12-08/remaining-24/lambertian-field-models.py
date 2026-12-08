"""Independent candidate field-coordinate definitions; no fitted coefficients."""
import cmath,json,sys
from pathlib import Path
import numpy as np
root=Path(sys.argv[1]);rows=json.loads((root/'native-lambertian-polarization/native-lambertian-polarization.json').read_text())[0]['rays'];report=[]
def unit(v):return v/np.linalg.norm(v)
def vec(s):return np.array([s['l'],s['m'],s['n']])
def field(s):return np.array([complex(s['e'+c+'r'],s['e'+c+'i']) for c in 'xyz'])
def rho(e):return np.outer(e,e.conj())/(e.conj()@e).real
def fresnel(cos):
    glass=.7+7j;ct=cmath.sqrt(1-(1-cos*cos)/(glass*glass))
    return (cos-glass*ct)/(cos+glass*ct),(glass*cos-ct)/(glass*cos+ct)
for number,row in enumerate(rows):
    parent,spec,diff=row['segments'][1:4];ki=vec(parent);ks=vec(spec);kd=vec(diff);ei=field(parent);es=field(spec);expected=rho(field(diff));values={}
    for axis in (np.array([0.,0,1.]),np.array([1.,0,0]),np.array([0.,1,0])):
        a=unit(np.cross(ks,axis));b=np.cross(a,ks);c=unit(np.cross(kd,axis));d=np.cross(c,kd)
        e=c*(es@a)+d*(es@b);values['specular-frame-'+str(axis)]=float(np.max(np.abs(rho(e)-expected)))
    e=es-kd*(es@kd);values['project-specular']=float(np.max(np.abs(rho(e)-expected)))
    e=es.copy();e[2]=-(e[0]*kd[0]+e[1]*kd[1])/kd[2];values['retain-xy']=float(np.max(np.abs(rho(e)-expected)))
    for fixed in (False,True):
        normal=unit(ki-kd);s=unit(np.cross(ki,normal));pi=np.cross(s,ki);po=np.cross(s,kd)
        rs,rp=fresnel(abs(ki[2]) if fixed else abs(ki@normal));e=s*(ei@s)*rs+po*(ei@pi)*rp
        values['microfacet-'+str(fixed)]=float(np.max(np.abs(rho(e)-expected)))
    report.append(dict(ray=number,models=values))
(root/'lambertian-field-models.json').write_text(json.dumps(report,indent=2));print(json.dumps(report,indent=2))
