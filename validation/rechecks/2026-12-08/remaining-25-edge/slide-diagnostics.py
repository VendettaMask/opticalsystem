import json
from pathlib import Path
from PIL import Image
here=Path(__file__).resolve().parent;repo=here.parents[3]
data=json.loads((here/'native-slide/native-slide-spectrum.json').read_text(encoding='utf8'))
image=Image.open(repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/Bitmaps/Alex200.BMP').convert('RGB')
raw=(repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/Bitmaps/Alex200.BMP').read_bytes()
print('bitmap',image.size,'bpp',int.from_bytes(raw[28:30],'little'),'compression',int.from_bytes(raw[30:34],'little'))
for x,y in [(0,0),(-3,-2),(3,2),(-5,3),(5,-3)]:
    rows=[v for v in data['rows'] if v['x']==x and v['y']==y];bywave={v['wave']:v['power'] for v in rows}
    b,g,r=bywave[.465],bywave[.535],bywave[.606]
    bx=(.4861327-(bywave[.4861327]-b)/(g-b)*.5)/(1-(bywave[.4861327]-b)/(g-b)) if b!=g else None
    gx=(.5875618-(bywave[.5875618]-g)/(r-g)*.6)/(1-(bywave[.5875618]-g)/(r-g)) if r!=g else None
    print(x,y,'RGB*255',[r*255,g*255,b*255],'anchors assuming500/600',bx,gx)
    px=int((x/12+.5)*image.width);py=int((.5-y/12)*image.height)
    for yy in range(py-1,py+2):print('row',yy,[(xx,image.getpixel((xx,yy))) for xx in range(px-1,px+2)])
