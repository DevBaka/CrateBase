"""Package the matching HA integration, card and complete local app build context."""
from datetime import datetime
import hashlib
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
import zipfile

repo = Path(__file__).resolve().parents[1]
output = Path(sys.argv[1]) if len(sys.argv)>1 else repo / "dist" / ("Cratebase-HomeAssistant-" + datetime.now().strftime("%Y%m%d-%H%M%S") + ".zip")
output.parent.mkdir(parents=True,exist_ok=True)
entries = {}
for file in (repo/"home-assistant").rglob("*"):
    if file.is_file() and not any(s in ("__pycache__","source","bin","obj") for s in file.relative_to(repo/"home-assistant").parts):
        entries[file.relative_to(repo/"home-assistant").as_posix()] = file
entries["README.md"] = repo/"docs/Home-Assistant.md"
needed = set()
def project(file):
    file=file.resolve()
    if file in needed:return
    needed.add(file)
    for reference in ET.parse(file).iter("ProjectReference"):
        project(file.parent / reference.attrib["Include"].replace(chr(92),"/"))
project(repo/"src/Cratebase.HomeServer/Cratebase.HomeServer.csproj")
for csproj in needed:
    for file in csproj.parent.rglob("*"):
        if file.is_file() and not any(p in ("bin","obj","__pycache__") for p in file.relative_to(csproj.parent).parts):
            entries["addons/cratebase/source/"+file.relative_to(repo).as_posix()]=file
for name in ("Directory.Build.props","Directory.Packages.props","NuGet.Config","nuget.config"):
    if (repo/name).is_file():entries["addons/cratebase/source/"+name]=repo/name
for file in (repo/"docs/third-party").glob("*"):
    if file.is_file():entries["addons/cratebase/source/"+file.relative_to(repo).as_posix()]=file
manifest=[]
with zipfile.ZipFile(output,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=5) as archive:
    for name,file in sorted(entries.items()):
        data=file.read_bytes();archive.writestr(name,data)
        manifest.append({"path":name,"sha256":hashlib.sha256(data).hexdigest()})
    archive.writestr("manifest.json",json.dumps({"files":manifest},indent=2))
print(output.resolve())
