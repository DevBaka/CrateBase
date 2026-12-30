"""Remove only unreferenced scanner duplicates from a nested index, never media files.

Use after closing Cratebase. The original ancestor index, annotations, changed rows,
relational references and JSON-state references are preserved. Apply makes a SQLite backup.
"""
import argparse
from datetime import datetime
import json
from pathlib import Path
import re
import sqlite3

p=argparse.ArgumentParser()
p.add_argument("--database", required=True)
p.add_argument("--child", required=True)
p.add_argument("--parent", required=True)
p.add_argument("--apply", action="store_true")
a=p.parse_args()
db=Path(a.database).resolve()
c=sqlite3.connect(db)
c.row_factory=sqlite3.Row
c.execute("PRAGMA foreign_keys=ON")
roots=list(c.execute("select id,path from library_root"))
normalize=lambda v:str(Path(v).absolute()).replace(chr(92),"/").rstrip("/").casefold()
child=next(r for r in roots if normalize(r["path"])==normalize(a.child))
parent=next(r for r in roots if normalize(r["path"])==normalize(a.parent))
if not normalize(child["path"]).startswith(normalize(parent["path"])+"/"):
    raise SystemExit("The child must be a strict subfolder of the original index")
prefix=str(Path(child["path"]).relative_to(Path(parent["path"]))).replace(chr(92),"/").rstrip("/")+"/"
originals={r["relative_path"].replace(chr(92),"/").casefold():r for r in c.execute("select id,relative_path,file_size from track where library_root_id=?",(parent["id"],))}
protected=set()
for row in c.execute("select name from sqlite_master where type='table'"):
    name=row[0]
    for fk in c.execute('pragma foreign_key_list("'+name+'")'):
        if fk[2]=="track":
            column=fk[3]
            protected.update(r[0] for r in c.execute('select "'+column+'" from "'+name+'" where "'+column+'" is not null'))
# Conservatively retain even possible references in serialized history/settings/caches.
for row in c.execute("select json from workspace_state"):
    protected.update(int(m.group()) for m in re.finditer(r"(?<![0-9.])[0-9]+(?![0-9.])",row[0]))
flags=["club_ready","extended","intro","trash","banger","chill","ok","melodic","abriss","kinky","goodvibes","depressed","remixbootleg","party","classic","dark","uplifting","oldschool","love","sadlove","happylove","funny","custom1","custom2","custom3","custom4","custom5","custom6","remixrap","remixmetal","remixpop","remixothers","remixschlager"]
columns={r[1] for r in c.execute("pragma table_info(track)")}
remove=[]
for row in c.execute("select * from track where library_root_id=?",(child["id"],)):
    canonical=originals.get((prefix+row["relative_path"].replace(chr(92),"/")).casefold())
    if canonical is None or canonical["file_size"]!=row["file_size"] or row["id"] in protected:
        continue
    if row["date_added"]!=row["date_modified"] or row["rating"] or row["play_count"] or row["color_tag"] or row["comment2"]:
        continue
    if any(row[f] for f in flags if f in columns):
        continue
    remove.append(row["id"])
result={"candidate_rows":len(remove),"child_rows":c.execute("select count(*) from track where library_root_id=?",(child["id"],)).fetchone()[0],"applied":False}
if a.apply and remove:
    backup=db.with_name(db.name+".before-index-repair-"+datetime.now().strftime("%Y%m%d-%H%M%S"))
    with sqlite3.connect(backup) as copy:c.backup(copy)
    with c:
        for start in range(0,len(remove),400):
            ids=remove[start:start+400]
            c.execute("delete from track where id in ("+",".join("?" for _ in ids)+")",ids)
    result.update(applied=True,backup=str(backup))
print(json.dumps(result))
