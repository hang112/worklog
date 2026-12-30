"""Regenerate the checked-in Windows icon after editing worklog.svg (Pillow, resvg-py)."""
from io import BytesIO
from pathlib import Path

from PIL import Image
from resvg_py import svg_to_bytes


source = Path(__file__).resolve().parent / "src" / "Desktop" / "worklog.svg"
sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
frames = []
for size in sizes:
    png = svg_to_bytes(svg_path=str(source), width=size * 4, height=size * 4)
    with Image.open(BytesIO(png)) as image:
        frames.append(image.resize((size, size), Image.Resampling.LANCZOS))

frames[-1].save(source.with_suffix(".ico"), sizes=[frame.size for frame in frames],
                append_images=frames[:-1])
