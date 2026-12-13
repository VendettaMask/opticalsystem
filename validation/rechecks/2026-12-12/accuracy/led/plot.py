"""Visualize strict raw residuals and independently measured lossless phase sweeps."""
from pathlib import Path
import json
import numpy as np
import matplotlib
matplotlib.use('Agg')
from matplotlib import pyplot as plt
from matplotlib.font_manager import FontProperties
p=Path(__file__).resolve().parent
read=lambda s:json.loads((p/s).read_bytes())
data=read('phase-analysis.json');sweep=read('phase-analysis-after.json')
zh=FontProperties(fname='C:/Windows/Fonts/msyh.ttc')
plt.rcParams.update({'axes.spines.right':False,'axes.spines.top':False,'axes.spines.left':False,'axes.edgecolor':'#BCCCDC','axes.axisbelow':True,'xtick.color':'#314359','ytick.color':'#314359','font.size':11})
fig,(a,b)=plt.subplots(1,2,figsize=(13.4,5.1),gridspec_kw={'width_ratios':[1,1.55]})
fig.subplots_adjust(left=.055,right=.97,bottom=.21,top=.76,wspace=.2)
fig.text(.035,.9,'LED 偏振功率对照',fontproperties=zh,fontsize=19,color='#123853',weight='bold')
fig.text(.035,.823,'原始五条光路保留 1 pW 门槛。右图改变无损段光程，检查偏差是否随公共相位变化。',fontproperties=zh,fontsize=11,color='#425B74')
x=np.arange(5)
for j,(name,label,color) in enumerate([('before','修改前','#a3c0d9'),('after','修改后','#153d63')]):
    y=[q['rawOriginalMaximum']*1e12 for q in data[name]]
    a.bar(x+(j-.5)*.32,y,.30,color=color,label=label)
    if j==1:
        for i,h in enumerate(y):a.text(i,h+.065,f'{h:.3f}',ha='center',fontsize=10,color='#183d5e')
a.set_xticks(x,[f"{r['angle']}°" for r in data['after']])
a.set_ylim(0,2.75)
a.set_title('同入射最大绝对差（pW）',fontproperties=zh,loc='left',color='#25445f',fontsize=12)
a.legend(loc='upper left',frameon=False,ncol=2,prop=zh)
a.grid(axis='y',color='#dde6ee')
a.axhline(1,ls='--',lw=1.3,color='#cf4c25')
b.axhspan(-1,1,color='#eff6f0')
for h,d in zip(sweep,['#185384','#ca7128','#2d8c76','#8d437e','#7a7731']):
    b.plot(np.arange(32)/32,[v['liveDifference']*1e12 for v in h['rows']],marker='.',markersize=4,color=d,label=f"{h['angle']}°",lw=1.5)
b.legend(ncol=5,loc='upper center',frameon=False,fontsize=10,handlelength=1.2)
b.grid(axis='y',color='#dde6ee')
for bound in [1,-1]:b.axhline(bound,color='#cf4c25',ls='--',lw=1.3)
b.set_ylim(-2.85,3.65)
b.set_xlim(0,1)
b.set_xticks([0,.25,.5,.75,1])
b.set_title('Zemax 实时功率减去本软件功率（pW）',fontproperties=zh,loc='left',color='#25445f',fontsize=12)
b.set_xlabel('缩短的无损传播距离（介质内波长数）',fontproperties=zh)
fig.text(.035,.034,'1 pW = 1e-12 W     |     5 条原始光路中 3 条仍超差。160 组附加控制仅用于归因。',fontproperties=zh,fontsize=10,color='#425B74')
fig.savefig(p/'led-comparison.png',dpi=135)
