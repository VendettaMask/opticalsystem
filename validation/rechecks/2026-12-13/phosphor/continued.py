from pathlib import Path
src=(Path(__file__).resolve().parent/'original.py').read_text().replace("exec(src)","exec(src.replace('original.json','continued.json').replace('saved-','continued-').replace('tool.IgnoreErrors=False','tool.IgnoreErrors=True'))")
exec(src)
