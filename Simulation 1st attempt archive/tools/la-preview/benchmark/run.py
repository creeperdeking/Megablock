"""Build a Release benchmark against the same model sources as the game."""
import hashlib
from pathlib import Path
import subprocess
import sys

here = Path(__file__).resolve().parent
root = here.parents[2]
model = root / "src" / "Model"
files = [p for folder in (model,root/"src"/"Io") for p in folder.rglob("*.cs")]
digest = hashlib.sha256()
for p in sorted(files):
    digest.update(p.read_bytes())
print("Model and Io SHA256",digest.hexdigest(),flush=True)
subprocess.run(["dotnet","build",str(here/"Benchmark.csproj"),"-c","Release","--nologo","-v","q","-p:UseSharedCompilation=false"],cwd=root,check=True)
sys.exit(subprocess.call(["dotnet",str(here/"bin"/"Release"/"net8.0"/"Benchmark.dll"),*sys.argv[1:]],cwd=root))
