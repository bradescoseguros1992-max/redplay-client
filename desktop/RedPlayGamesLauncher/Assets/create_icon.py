#!/usr/bin/env python3
"""Generate the Windows ICO from the official Brasil Play Red logo."""

import shutil
import subprocess
from pathlib import Path


ASSETS = Path(__file__).parent
SOURCE = ASSETS / "bpr-logo.jpg"
OUTPUT = ASSETS / "BrasilPlayRedLauncher.ico"
IMAGE_MAGICK = shutil.which("magick") or shutil.which("convert")

if not IMAGE_MAGICK:
    raise SystemExit("ImageMagick (magick or convert) is required to create the launcher icon.")
if not SOURCE.is_file():
    raise SystemExit(f"Official logo not found: {SOURCE}")

subprocess.run(
    [
        IMAGE_MAGICK,
        str(SOURCE),
        "-background",
        "#0e0e13",
        "-gravity",
        "center",
        "-resize",
        "256x256",
        "-extent",
        "256x256",
        "-define",
        "icon:auto-resize=256,128,64,48,32,24,16",
        str(OUTPUT),
    ],
    check=True,
)
print(f"Created {OUTPUT} from {SOURCE.name}")
