"""Validation only. Product export is native C#; this script reads finished PDFs."""
from pathlib import Path
import argparse, json, re, hashlib, unicodedata
import pypdf
import pypdfium2 as pdfium
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--input-dir', type=Path, default=root / 'output/pdf')
parser.add_argument('--kind', choices=['calculations', 'complete'], default='calculations')
parser.add_argument('--command-audit', type=Path,
                    help='Optional actual registered-command/export audit for complete guides.')
parser.add_argument('--output-dir', type=Path, required=True,
                    help='A new scoped directory; do not overwrite historical evidence.')
args = parser.parse_args()
evidence = args.output_dir.resolve()
evidence.mkdir(parents=True, exist_ok=True)
sources = '\n'.join((root / ('src/OpticalSystemDesign.App/Panels/' + name)).read_text(encoding='utf-8-sig')
                    for name in ['UserGuidePanel.Computation.cs', 'UserGuidePanel.Computation.Details.cs'])
chapters = re.findall(r'yield return Calculation\("([^"]+)", "([^"]+)", "([^"]+)", "([^"]+)"', sources)
if args.kind == 'complete':
    workflow_source = (root / 'src/OpticalSystemDesign.App/Panels/UserGuidePanel.cs').read_text(encoding='utf-8-sig')
    workflow_chapters = re.findall(r'yield return Chapter\("([^"]+)", "[^"]+", "[^"]+", "[^"]+", "([^"]+)", "([^"]+)", "([^"]+)"', workflow_source)
    # Complete export also contains generated tutorials and feature references.
    # Check all authored operation/calculation headings here; runtime tests check the full object list.
    chapters = workflow_chapters + [('calculation-' + chapter[0], *chapter[1:]) for chapter in chapters]
assert chapters and len({chapter[0] for chapter in chapters}) == len(chapters)
reports = []
command_audit = json.loads(args.command_audit.read_text(encoding='utf-8-sig')) if args.command_audit else None
radical_aliases = {0x2ec6: ord('角'), 0x2ed3: ord('长')}
def comparable(text):
    return ''.join(unicodedata.normalize('NFKC', text).translate(radical_aliases).replace('·', '・').split())
for language, column in [('zh-CN', 1), ('en-US', 2), ('ja-JP', 3)]:
    prefix = 'Calculations' if args.kind == 'calculations' else 'Complete-Guide'
    path = args.input_dir / f'Optical-System-Design-{prefix}-{language}.pdf'
    reader = pypdf.PdfReader(path)
    document = pdfium.PdfDocument(str(path))
    assert len(document) == len(reader.pages), (language, 'Independent reader page counts differ')
    texts = []
    for index in range(len(document)):
        page = document[index]
        text_page = page.get_textpage()
        texts.append(text_page.get_text_range())
        text_page.close(); page.close()
    compact = comparable(''.join(texts))
    missing = [chapter[column] for chapter in chapters if comparable(chapter[column]) not in compact]
    assert not missing, (language, missing)
    assert '\ufffd' not in compact
    report = dict(language=language, kind=args.kind, pages=len(reader.pages), checked_authored_chapters=len(chapters), missing_headings=missing,
                  sha256=hashlib.sha256(path.read_bytes()).hexdigest(), bytes=path.stat().st_size,
                  text_characters=len(compact), text_engine='PDFium full-page text; independent pypdf page count',
                  extraction_normalization='Unicode NFKC; same-glyph CJK horn/simplified-long radicals and middle-dot aliases')
    if command_audit and args.kind == 'complete':
        missing_commands = [command['Id'] for command in command_audit['registeredCommands']
                            if comparable(command['Id']) not in compact]
        # Dedicated viewer/database descriptions do not all print command IDs.
        # Retain those as diagnostics, not a claim that the command is absent.
        report['registered_commands'] = len(command_audit['registeredCommands'])
        report['command_identifiers_found'] = len(command_audit['registeredCommands']) - len(missing_commands)
        report['command_identifiers_not_printed'] = missing_commands
        report['runtime_export'] = next(item['result'] for item in command_audit['exports']
                                       if item['language'] == language)
        assert report['runtime_export']['Pages'] == len(reader.pages), (language, 'Page count differs from actual export')
        assert report['runtime_export']['Chapters'] == len(command_audit['chapterIds']), (language, 'Chapter count differs from runtime')
    reports.append(report)
    report['chapter_pages'] = {chapter[0]: [i + 1 for i, text in enumerate(texts)
                              if comparable(chapter[column]) in comparable(text)] for chapter in chapters}
    # Render every language, retaining compact overviews plus full-size changed pages.
    previews = []
    changed_headings = [['FFT 采样策略与收敛', 'FFT sampling policies and convergence', 'FFT サンプリング方針と収束'][column - 1]]
    changed_headings.append(['无焦像方的单位', 'Afocal image-space units', 'アフォーカル像空間の単位'][column - 1])
    changed_headings.extend(group[column - 1] for group in [
        ['FFT 与计算设备', 'FFT and compute devices', 'FFT と計算デバイス'],
        ['周期结构的收敛检查', 'Convergence of periodic structures', '周期構造の収束確認'],
        ['杂散光的分组功率', 'Stray light by source', '迷光源別のパワー']])
    if args.kind == 'complete':
        changed_headings.extend(group[column - 1] for group in [
            ['主题、语言与字号', 'Theme, language and text size', 'テーマ、言語、文字サイズ'],
            ['非序列示例', 'Non-sequential examples', 'ノンシーケンシャルのサンプル'],
            ['查看计算进度', 'Monitoring a calculation', '計算の進行状況'],
            ['批量编辑操作数', 'Editing multiple operands', 'オペランドの一括編集'],
            ['光机与杂散光', 'Optomechanics and stray light', '光学機構と迷光'],
            ['微纳光学设计', 'Micro/Nano Optics', 'マイクロ・ナノ光学設計'],
            ['窄窗口与隐藏标签', 'Narrow windows and hidden tabs', '狭いウィンドウと隠れたタブ'],
            ['镜头缩放与长度单位', 'Scale Lens and length units', 'レンズのスケーリングと長さ単位'],
            ['表面绘图与行颜色', 'Surface drawing and row colors', '面の描画と行の色'],
            ['玻璃公式与 Nd/Vd 重算', 'Glass formulas and Nd/Vd calculation', 'ガラスの分散式と Nd/Vd 再計算']])
    for heading in changed_headings:
        assert comparable(heading) in compact, (language, 'Missing updated section', heading)
    for index in range(len(document)):
        page = document[index]
        bitmap = page.render(scale=0.6)
        thumb = bitmap.to_pil().convert('RGB'); thumb.thumbnail((300, 425))
        previews.append((index + 1, thumb))
        bitmap.close()
        if any(comparable(heading) in comparable(texts[index]) for heading in changed_headings):
            bitmap = page.render(scale=1.5)
            bitmap.to_pil().save(evidence / f'{language}-sampling-page-{index + 1:03}.png')
            bitmap.close()
        page.close()
    document.close()
    for batch in range(0, len(previews), 12):
        sheet = Image.new('RGB', (4 * 320, 3 * 460), '#dce1e8')
        draw = ImageDraw.Draw(sheet)
        for cell, (number, thumb) in enumerate(previews[batch:batch + 12]):
            x, y = (cell % 4) * 320 + 10, (cell // 4) * 460 + 25
            sheet.paste(thumb, (x, y)); draw.text((x, y - 18), f'Page {number}', fill='black')
        sheet.save(evidence / f'{language}-contact-{batch // 12 + 1}.png')
json.dump(reports, (evidence / 'inspection.json').open('w', encoding='utf-8'), ensure_ascii=False, indent=2)
print(json.dumps([{k: v for k, v in r.items() if k != 'chapter_pages'} for r in reports], ensure_ascii=True, indent=2))
