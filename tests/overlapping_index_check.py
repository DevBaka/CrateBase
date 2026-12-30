"""Verify repair only removes unreferenced duplicate index rows, never audio."""
import json
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile

with tempfile.TemporaryDirectory(prefix="cratebase-overlap-") as temp:
    root=Path(temp);music=root/"Music";music.mkdir();audio=music/"a.wav";audio.write_bytes(b"original unchanged")
    db=root/"test.db";c=sqlite3.connect(db)
    c.executescript("""CREATE TABLE library_root(id INTEGER PRIMARY KEY,path TEXT);CREATE TABLE track(id INTEGER PRIMARY KEY,library_root_id INTEGER,relative_path TEXT,file_size INTEGER,date_added TEXT,date_modified TEXT,rating INTEGER,play_count INTEGER,color_tag TEXT,comment2 TEXT,dark INTEGER);CREATE TABLE workspace_state(key TEXT,json TEXT);CREATE TABLE playlist_track(track_id INTEGER REFERENCES track(id));""")
    c.executemany("insert into library_root values(?,?)",[(1,str(root)),(2,str(music))])
    for i,name in enumerate(["a.wav","edit.wav","linked.wav","tagged.wav","state.wav"],1):
        c.execute("insert into track values(?,?,?,?,?,?,?,?,?,?,?)",(i,1,"Music/"+name,18,"start","start",0,0,None,None,0))
        c.execute("insert into track values(?,?,?,?,?,?,?,?,?,?,?)",(i+100,2,name,18,"start","edited" if i==2 else "start",0,0,None,None,int(i==4)))
    c.execute("insert into playlist_track values(103)");c.execute("insert into workspace_state values(?,?)",("history",json.dumps({"trackId":105})));c.commit();c.close()
    command=[sys.executable,str(Path(__file__).resolve().parents[1]/"scripts/repair-overlapping-index.py"),"--database",str(db),"--child",str(music),"--parent",str(root)]
    dry=json.loads(subprocess.check_output(command,text=True));assert dry["candidate_rows"]==1 and not dry["applied"]
    applied=json.loads(subprocess.check_output(command+["--apply"],text=True));assert applied["applied"] and Path(applied["backup"]).exists()
    c=sqlite3.connect(db);assert c.execute("select id from track where id=101").fetchone() is None
    assert c.execute("select count(*) from track where id in (102,103,104,105)").fetchone()[0]==4
    assert audio.read_bytes()==b"original unchanged"
    c.close()
print("PASS: index repair keeps edited rows, playlist references, own tags, JSON history and physical audio; apply creates a backup")
