"""Resume one interrupted lens with the same hashed assemblies and original jobs."""
import hashlib, json, time, subprocess, sys
from pathlib import Path
here=Path(__file__).resolve().parent
root=Path(sys.argv[1]).resolve()
def read(path):return json.loads(path.read_text(encoding="utf-8-sig"))
identity=read(root/"identity.json")
assemblies={}
for entry in identity["assemblies"]:
    path=Path(entry["path"])
    assert hashlib.sha256(path.read_bytes()).hexdigest()==entry["sha256"]
    assemblies[path.name]=path
worker=assemblies["OpticalSystemDesign.ZemaxComparison.dll"]
timeout=read(Path(sys.argv[2]))
assert timeout["seconds"]>=900 and timeout["exitCode"]!=0
rows=read(root/"rows.json")
first=next(row for row in rows if row["index"]==timeout["index"])
assert f' worker {first["lensIndex"]} {root}' in timeout['command']
for row in rows:
    if row["lensIndex"]!=first["lensIndex"] or row["index"]<first["index"] or not row["job"]:continue
    job=Path(row["job"])
    folder=job.parent
    assert root in folder.parents and Path(read(job)["outputDirectory"])==folder
    output=folder/"execution.json"
    if output.exists():
        assert read(output)["coreSha256"]==identity["coreSha256"]
        continue
    assert not (folder/"data.json").exists()
    if row["index"]==first["index"]:
        result=dict(timeout)
    else:
        start=time.perf_counter()
        try:
            done=subprocess.run(["dotnet",str(worker),"--workbench-worker",str(job)],cwd=identity["repository"],
                capture_output=True,timeout=900,creationflags=subprocess.CREATE_NO_WINDOW)
            error=(done.stderr+done.stdout).decode("utf8","replace") if done.returncode else None
            result=dict(exitCode=done.returncode,error=error)
        except subprocess.TimeoutExpired as exc:
            result=dict(exitCode=124,error=str(exc))
        result["seconds"]=time.perf_counter()-start
        result["index"]=row["index"]
    result["coreSha256"]=identity["coreSha256"]
    with output.open("x",encoding="utf8") as file:json.dump(result,file,ensure_ascii=False,indent=2)
    print(row["index"],row["key"],result["exitCode"],result["seconds"],flush=True)
