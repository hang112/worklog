"""Create the offline list prototype, or rebuild the earlier board with --classic."""
import json
import sys
from pathlib import Path

root = Path(__file__).resolve().parent
parts = root / 'parts'


def read(name):
    return (parts / name).read_text(encoding='utf-8')


classic = '--classic' in sys.argv
if classic:
    styles = ['common', 'base', 'board', 'pages', 'quota', 'timer']
    scripts = ['model', 'controls', 'shell', 'board', 'pages', 'quota', 'cli', 'timer', 'events']
    template, output = 'index.html', 'Worklog-v1.html'
else:
    styles = ['common', 'list', 'mini-timer']
    scripts = ['model', 'controls', 'cli', 'mini-timer', 'list']
    template, output = 'list.html', 'Worklog.html'
css = '\n'.join(read(p + '.css') for p in styles)
js = '\n'.join(read(p + '.js') for p in scripts)
icons = json.loads(read('icons.json'))
if not classic:
    icons = {key: value for key, value in icons.items() if key in js or key in read(template)}
assets = 'const ICONS=' + json.dumps(icons, separators=(',', ':')) + ';\n'
if classic:
    assets += 'const ART=' + json.dumps(read('landscape.svg')) + ';\n'
license_text = (root / 'LICENSE-lucide.txt').read_text(encoding='utf-8')
html = read(template).replace('/*STYLE*/', css).replace('/*SCRIPTS*/', assets + js)
html = html.replace('/*LICENSE*/', '/*\n' + license_text + '\n*/')
(root / output).write_text(html, encoding='utf-8', newline='\n')
print(output, len(html.encode()), 'bytes')