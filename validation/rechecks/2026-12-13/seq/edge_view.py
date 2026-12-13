"""Numerical heat map of the outermost sixteen columns in both 640x480 controls."""
from html import escape
from pathlib import Path
import numpy as np


def shade(value):
    t = np.sqrt(float(value)/255)
    rgb = np.rint([510*t, 330*t-45, 560*t-305]).clip(0, 255).astype(int)
    return '#%02x%02x%02x' % tuple(rgb)


def write_difference(output: Path, views):
    assert len(views)==2
    svg = ['<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1150 735" width="1150" height="735">',
           '<title>双筒与扩束镜右侧 16 列逐像素绝对差</title>',
           '<style>text{font-family:Microsoft YaHei,sans-serif;fill:#183649;font-size:15px}.note{font-size:14px;fill:#425f70}.title{font-size:23px;font-weight:bold}</style>',
           '<rect width="100%" height="100%" fill="white"/>',
           '<text x="30" y="38" class="title">右侧 16 列 · 对照 Zemax 的最大单通道绝对差</text>',
           '<text x="30" y="67">同一色标，亮色表示差值更大。每列横向放大 12 倍，保留全部 480 行。全图统计包含所有 640 × 480 像素。</text>']
    for n,(name,before,after) in enumerate(views):
        label = {'Beam Expander':'扩束镜','Binocular_System':'双筒望远镜'}.get(name,name)
        for i,p in enumerate((before,after)):
            assert p.shape==(480,16) and 0<=p.min()<=p.max()<=255
            x = 80 + 275*(2*n+i)
            y = 140
            stage = '本轮' if i else '上轮'
            svg.append(f'<text x="{x}" y="102" font-weight="bold">{escape(label)} · {stage}</text>')
            svg.append(f'<text x="{x}" y="126">最大差 {int(p.max())}</text>')
            svg.append(f'<g transform="translate({x} {y}) scale(12 1)" shape-rendering="crispEdges">')
            for val in np.unique(p):
                shape = ''.join(f'M{col} {row}h1v1h-1z' for row,col in np.argwhere(p==val))
                svg.append(f'<path d="{shape}" fill="{shade(val)}"/>')
            svg.append('</g>')
            for r in (0,120,240,360,479):
                svg.append(f'<text x="{x-10}" y="{y+r+5}" text-anchor="end" class="note">{r}</text>')
            for c in (0,5,10,15):
                svg.append(f'<text x="{x+6+12*c}" y="645" class="note" text-anchor="middle">{624+c}</text>')
    svg.append('<text x="30" y="683">绝对差</text>')
    for j in range(256):
        svg.append(f'<rect x="{120+3*j}" y="667" width="3" height="17" fill="{shade(j)}"/>')
    svg.append('<rect x="120" y="667" width="768" height="17" stroke="#7e98ac" fill="none"/>')
    for v in (0,16,32,64,96,128,160,192,224,255):
        svg.append(f'<text x="{121.5+3*v}" y="706" class="note" text-anchor="middle">{v}</text>')
    svg.append('<text x="910" y="682" class="note">平方根色标 · 坐标从 0 开始</text>')
    svg.append('</svg>')
    output.write_text('\n'.join(svg)+'\n',encoding='utf8')
