"""Create the offline list prototype, or rebuild the earlier board with --classic."""
import base64
import hashlib
import json
import re
import sys
import wave
from pathlib import Path
from urllib.parse import quote

root = Path(__file__).resolve().parent
parts = root / 'parts'


def read(name):
    return (parts / name).read_text(encoding='utf-8')


def alarm_sounds():
    # Reuse the smaller lossless versions only when STREAMINFO matches the source PCM.
    # A changed WAV still works without an external encoder or a regenerated demo.
    folder = root / 'src' / 'Desktop' / 'Assets' / 'TimerSounds'
    demo = root / 'docs' / 'alarm-loops' / 'index.html'
    tracks = re.findall(r'<script id="pcm\d+"[^>]*>([^<]+)</script>',
                        demo.read_text(encoding='utf-8')) if demo.exists() else []
    effects = {}
    for i, name in enumerate(('dawn', 'brook', 'sky')):
        source = folder / (name + '.wav')
        flac = base64.b64decode(tracks[i]) if i < len(tracks) else b''
        with wave.open(str(source)) as wav:
            pcm = wav.readframes(wav.getnframes())
        if not (flac.startswith(b'fLaC') and flac[26:42] == hashlib.md5(pcm, usedforsecurity=False).digest()):
            flac = source.read_bytes()
        effects[name] = base64.b64encode(flac).decode('ascii')
    return effects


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
if not classic:
    assets += 'const TIMER_SOUNDS=' + json.dumps(alarm_sounds(), separators=(',', ':')) + ';\n'
logo = (root / 'src' / 'Desktop' / 'worklog.svg').read_text(encoding='utf-8')
html = read(template).replace('/*STYLE*/', css).replace('/*SCRIPTS*/', assets + js)
html = html.replace('/*LOGO*/', 'data:image/svg+xml,' + quote(logo))
html = html.replace('/*LICENSE*/', '/*\n' + license_text + '\n*/')
(root / output).write_text(html, encoding='utf-8', newline='\n')
print(output, len(html.encode()), 'bytes')
