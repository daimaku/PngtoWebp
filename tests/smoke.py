"""Cross-platform smoke tests using synthetic images, not personal photographs."""
import base64
import hashlib
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

from PIL import Image, ImageDraw
from pillow_heif import register_heif_opener

register_heif_opener()
root = Path(__file__).resolve().parents[1]
cli = root / "src/PngtoWebp.Cli/bin/Release/net8.0/pngtowebp.dll"

def run(*args):
    subprocess.run(["dotnet", str(cli), *map(str, args)], check=True)

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

with tempfile.TemporaryDirectory() as tmp:
    folder = Path(tmp)
    source = folder / "input"
    source.mkdir()
    picture = Image.new("RGB", (64, 48), "#204080")
    draw = ImageDraw.Draw(picture)
    draw.rectangle((3, 3, 29, 21), fill="#ffcc44")
    draw.rectangle((34, 26, 59, 44), fill="#38c080")
    picture.save(source / "sample.heic", format="HEIF", quality=85)
    (source / "sample.heif").write_bytes((source / "sample.heic").read_bytes())
    picture.save(source / "sample.bmp")
    picture.save(source / "sample.webp")
    picture.save(source / "sample.jpg")
    rgba = Image.new("RGBA", (64, 48), (0, 0, 0, 0))
    ImageDraw.Draw(rgba).rectangle((10, 10, 40, 30), fill=(255, 0, 0, 255))
    rgba.save(source / "alpha.png")
    inputs = list(source.iterdir())
    originals = {p: digest(p) for p in inputs}

    for idx, path in enumerate(inputs):
        for fmt in ("webp", "png", "jpg", "svg"):
            dest = folder / f"out-{idx}-{fmt}"
            run(path, "--format", fmt, "--output", dest)
            result = dest / f"{path.stem}.{fmt}"
            assert result.stat().st_size > 0, result
            if fmt == "svg":
                ns = "{http://www.w3.org/2000/svg}"
                svg = ET.parse(result).getroot()
                assert svg.tag == ns + "svg" and svg.attrib["viewBox"] == "0 0 64 48"
                payload = svg.find(ns + "image").attrib["href"]
                assert payload.startswith("data:image/png;base64,")
                assert base64.b64decode(payload.split(",", 1)[1]).startswith(b"\x89PNG\r\n\x1a\n")
            else:
                with Image.open(result) as converted:
                    converted.load()
                    assert converted.size == (64, 48)
                    assert converted.format == {"webp": "WEBP", "png": "PNG", "jpg": "JPEG"}[fmt]
                    if path.name == "alpha.png" and fmt == "png":
                        assert converted.convert("RGBA").getpixel((0, 0))[3] == 0
                    if path.name == "alpha.png" and fmt == "jpg":
                        assert min(converted.convert("RGB").getpixel((0, 0))) > 220

    run(source / "alpha.png", "--format", "png", "--overwrite")
    run(source, "--format", "jpg", "--output", source, "--overwrite")
    assert all(digest(p) == value for p, value in originals.items())
    run(source / "sample.bmp", "--output", folder / "default")
    assert (folder / "default/sample.webp").is_file()
    run("--version")
print("All image conversion smoke tests passed.")
