#!/usr/bin/env python3
"""Build one native plugin using its existing maintained packaging recipe."""
import argparse
import datetime
import hashlib
import json
import re
import shutil
import stat
import subprocess
import zipfile
from pathlib import Path, PurePosixPath
from urllib.parse import quote

ROOT=Path(__file__).resolve().parents[1]
RECIPES={
 "artist-pruner":("ArtistPruner","e8b5f1a3-7c9d-4e2b-8a1f-3d6c5e4b9a0f",{"10.11.0.0":["10.11"],"12.0.0.0":["12"]}),
 "jellytag-plus":("Jellytag","a3db8d87-9a5a-4f35-94b5-7df409f7dc01",{"10.11.0.0":["10.11"],"12.0.0.0":["12"]}),
 "task-grid":("TaskGrid","a56a1707-aaeb-4ed5-bd95-1543ff817b9e",{"10.11.0.0":["10.11"],"12.0.0.0":["12-rc3"]}),
 "version-notifier":("VersionNotifier","c5ef5e31-b28c-4cfb-9e53-61bb01819a72",{"12.0.0.0":[]}),
 "jmp-notice":("jellyfin-plugin-jmp-notice","603574cd-910d-462b-a51b-d518dd05b0e1",{"12.0.0.0":[]}),
 "live-tv-optimizer":("LiveTVOptimizer","291646f6-43cf-45f8-b3bc-b863d8d5b351",{"12.4.0":[]}),
}
TAG=re.compile(r"native-([a-z][a-z-]*)-abi([0-9]+(?:\.[0-9]+){2,3})-v([0-9]+(?:\.[0-9]+){3})\Z")
REPO='nothing2obvi/jellyfin-plugins'
def tag_parts(tag):
    m=TAG.fullmatch(tag)
    if not m or m[1] not in RECIPES or m[2] not in RECIPES[m[1]][2]:
        raise SystemExit("Unsupported plugin or ABI in release tag")
    return m.groups()
def command(*args,where=ROOT):
    subprocess.run(args,check=True,cwd=where)
def unpack(path,plugin,abi,version):
    folder,guid,_=RECIPES[plugin]
    with zipfile.ZipFile(path) as z:
        names=z.namelist()
        def safe(zi):
            n=zi.filename
            parts=n.rstrip('/').split('/')
            return all(x and x not in ('.','..') and ':' not in x for x in parts) and chr(92) not in n and not stat.S_ISLNK(zi.external_attr >> 16)
        assert len(names)==len(set(names)) and all(safe(zi) for zi in z.infolist()), "Unsafe native archive"
        assert z.testzip() is None, "Corrupt ZIP"
        meta=json.loads(z.read('meta.json'))
        if meta.get('guid','').lower()!=guid or str(meta.get('targetAbi'))!=abi or str(meta.get('version'))!=version:
            raise ValueError("Archive metadata does not match the selected identity, ABI and version")
        dlls=[PurePosixPath(n).name for n in names if n.lower().endswith('.dll')]
        assert any('/' not in n and n.startswith('Jellyfin.Plugin.') and n.lower().endswith('.dll') for n in names),"Plugin assembly missing"
        assert all(n.startswith('Jellyfin.Plugin.') or not n.lower().startswith(('jellyfin.','mediabrowser.','emby.')) for n in dlls),"Jellyfin server DLL cannot be bundled"
    return meta
def prepare(tag, output):
    plugin,abi,version=tag_parts(tag)
    name,guid,targets=RECIPES[plugin]
    folder=ROOT/name
    if not folder.is_dir() and plugin=='jmp-notice':
        folder=ROOT/'JellyfinMediaPlayerNotice'
    output.mkdir(parents=True,exist_ok=True)
    if plugin=='live-tv-optimizer':
        # Its catalog tests install the actual staged release ZIP.
        command('dotnet','build','-c','Release',where=folder)
        command('python', 'scripts/package.py',where=folder)
    for test in sorted(folder.glob('tests/*.csproj')):
        command('dotnet','test',str(test),'-c','Release',where=folder)
    if plugin!='live-tv-optimizer':
        command('bash','build.sh',*targets[abi],where=folder)
    if plugin=='live-tv-optimizer':
        stage=folder/'artifacts'
        package=json.loads((stage/'release-candidate.json').read_text())['asset']
        assert PurePosixPath(package).name==package
        zip_paths=[stage/package]  # The separate source archive is never a plugin candidate.
    else:
        zip_paths=[q for q in folder.glob('**/*.zip') if 'bin' not in q.parts and 'obj' not in q.parts]
    matched=[]
    for path in zip_paths:
        try: meta=unpack(path,plugin,abi,version)
        except (ValueError,KeyError): continue
        matched.append((path,meta))
    assert len(matched)==1,"Require exactly one matching, versioned native artifact"
    path,meta=matched[0]
    asset=output/(tag+'.zip'); shutil.copyfile(path,asset)
    data=asset.read_bytes()
    rev=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    receipt={'plugin':plugin,'tag':tag,'guid':guid,'version':version,'abi':abi,'revision':rev,'asset':asset.name,'sha256':hashlib.sha256(data).hexdigest(),'md5':hashlib.md5(data,usedforsecurity=False).hexdigest()}
    (output/'release.json').write_text(json.dumps(receipt,indent=2)+'\n')
    (output/'SHA256SUMS').write_text(receipt['sha256']+'  '+asset.name+'\n')
def catalog(receipt_path,check_only):
    r=json.loads(receipt_path.read_text()); plugin,abi,release=tag_parts(r["tag"])
    assert (r['plugin'],r['abi'],r['version'],r['guid'])==(plugin,abi,release,RECIPES[plugin][1])
    artifact=receipt_path.parent/r['asset']
    assert artifact.name==r['tag']+'.zip'
    b=artifact.read_bytes()
    assert hashlib.sha256(b).hexdigest()==r['sha256'] and hashlib.md5(b,usedforsecurity=False).hexdigest()==r['md5']
    unpack(artifact,plugin,abi,release)
    path=ROOT/'manifest.json'
    catalog=json.loads(path.read_text())
    entries=[x for x in catalog if x['guid'].lower()==r['guid']]
    assert len(entries)==1
    versions=entries[0]['versions']
    assert not any(v['version']==release and v.get('targetAbi')==abi for v in versions), "Version and ABI already published; increment version"
    if check_only: return
    versions.insert(0,{'version':release,'targetAbi':abi,'sourceUrl':f"https://github.com/{REPO}/releases/download/{quote(r['tag'],safe='')}/{r['asset']}",
                       'checksum':r['md5'],'timestamp':datetime.datetime.now(datetime.timezone.utc).isoformat(),
                       'changelog':f"Version {release}; source revision {r['revision']}."})
    path.write_text(json.dumps(catalog,indent=2,ensure_ascii=False)+'\n')
    # Existing standalone URLs remain valid; this optional catalog contains the
    # same ID, earlier standalone versions and every future monorepo version.
    compatibility=[x for x in catalog if x['guid'].lower()==RECIPES['version-notifier'][1]]
    (ROOT/'VersionNotifier'/'manifest.json').write_text(json.dumps(compatibility,indent=2,ensure_ascii=False)+'\n')
def main():
    p=argparse.ArgumentParser()
    p.add_argument('action',choices=['build','check','catalog'])
    p.add_argument('value')
    p.add_argument('--output',type=Path,default=ROOT/'native-out')
    args=p.parse_args()
    if args.action=='build': prepare(args.value,args.output.resolve())
    else: catalog(Path(args.value).resolve(),args.action=='check')
if __name__=='__main__':main()
