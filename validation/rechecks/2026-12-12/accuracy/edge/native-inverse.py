"""Independent real chief rays at the peak detector coordinates, in an isolated ZOS session."""
import json, math, shutil, sys, hashlib, struct
from pathlib import Path
out=Path(__file__).resolve().parent
root=out.parents[4]
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication()
traces=[]
try:
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError('No independent license')
    app.ShowChangesInUI=False
    s=app.PrimarySystem
    for row in json.loads((out.parent/'after/image-comparison.json').read_text(encoding='utf-8-sig')):
        name=row['Name']
        original=root/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal'/(name+'.ZMX')
        folder=out/'obj'/'chief'
        folder.mkdir(parents=True,exist_ok=True)
        copy=folder/original.name
        shutil.copyfile(original,copy)
        if not s.LoadFile(str(copy),False):raise RuntimeError('Cannot load '+name)
        s.MCE.SetCurrentConfiguration(1)
        height=float(row['settings']['FieldHeight'])
        fields=s.SystemData.Fields
        if fields.NumberOfFields==1:
            fields.AddField(0.,height,1.)
        radius=max(math.hypot(float(fields.GetField(j).X),float(fields.GetField(j).Y))
                   for j in range(1,fields.NumberOfFields+1))
        waves=s.SystemData.Wavelengths
        while waves.NumberOfWavelengths<3:waves.AddWavelength(.535,1.)
        wavelengths=(.606,.535,.465)
        for i,w in enumerate(wavelengths,1):waves.GetWavelength(i).Wavelength=w
        image=s.LDE.NumberOfSurfaces-1
        tool=s.Tools.OpenBatchRayTrace()
        def ray(px,py,w):
            scale=height/(480*radius)
            shot=tool.SingleRayNormUnpol(api.Tools.RayTrace.RaysType.Real,image,w,
                float((px-319.5)*scale),float((239.5-py)*scale),0.,0.,False,0,0,*([0.]*11))
            if not shot[0] or shot[1]!=0 or shot[2]!=0:raise RuntimeError(str(shot))
            return list(map(float,shot[6:9]))
        try:
            a,b=ray(319,240,2),ray(320,239,2)
            pitch=math.hypot(b[0]-a[0],b[1]-a[1])/math.sqrt(2)
            samples=[(638,245,3),(478,340,3),(320,0,3)] if name=='Binocular_System' else [(639,204,2),(172,334,3)]
            for x,y,w in samples:
                wave=wavelengths[w-1]
                with (out/'obj/maps'/(name+'-'+str(wave)+'.bin')).open('rb') as file:
                    file.seek((640*y+x)*16)
                    fit=struct.unpack('<dd',file.read(16))
                chief=ray(319.5,239.5,w)
                cx,cy,cz=chief
                assert abs(cz)>1e-12
                def residual(u,v):
                    l,m,n=ray(u,v,w)
                    dx=l/abs(n)-cx/abs(cz)
                    dy=m/abs(n)-cy/abs(cz)
                    # Detector coordinates are referenced to the chief, including
                    # any residual tilt at zero input field.
                    du=((1-cx*cx)*dx-cx*cy*dy)*abs(cz)
                    dv=((1-cy*cy)*dy-cx*cy*dx)*abs(cz)
                    return du/pitch-(x-319.5),dv/pitch-(239.5-y)
                u,v=fit
                for it in range(6):
                    f,g=residual(u,v)
                    if math.hypot(f,g)<1e-8:break
                    h=.001
                    p,q=residual(u+h,v);r,t=residual(u,v+h)
                    det=(p-f)*(t-g)-(q-g)*(r-f)
                    u-=h*(f*(t-g)-g*(r-f))/det
                    v-=h*(g*(p-f)-f*(q-g))/det
                remainder=math.hypot(*residual(u,v))
                assert remainder<1e-7
                result=dict(name=name,sha256=hashlib.sha256(original.read_bytes()).hexdigest(),
                    pitch=pitch,radius=radius,chief=chief,xy=[x,y],wavelength=wave,fit=fit,viaNativeRays=[u,v],
                    distancePixels=math.dist(fit,[u,v]),residualPixels=remainder)
                print(result,flush=True)
                traces.append(result)
                (out/'native-inverse.json').write_text(json.dumps(traces,indent=2),encoding='utf8')
        finally:tool.Close()
finally:
    if app is not None:app.CloseApplication()
