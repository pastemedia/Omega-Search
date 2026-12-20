"""Build Windows x64 binaries. Signing is optional for local development."""
from pathlib import Path
import os
import subprocess

def sign(path):
    cert = os.getenv('OMEGA_SIGN_CERT')
    key = os.getenv('OMEGA_SIGN_KEY')
    if not (cert or key):
        return
    if not (cert and key):
        raise RuntimeError('Supply both OMEGA_SIGN_CERT and OMEGA_SIGN_KEY')
    target = path.with_suffix('.signed.exe')
    subprocess.run(['osslsigncode','sign','-certs',cert,'-key',key,'-h','sha256',
                    '-n','OMEGA SEARCH 2.0','-in',str(path),'-out',str(target)],check=True)
    target.replace(path)

Path('shared').mkdir(exist_ok=True)
subprocess.run(['dotnet','publish','OmegaSearch','-c','Release','-o','omega-package'],check=True)
sign(Path('omega-package/OmegaSearch.exe'))
with open('remove.nsh','w') as out:
    for f in sorted(Path('omega-package').rglob('*'),reverse=True):
        name=str(f.relative_to('omega-package')).replace('/','\\')
        op='RMDir' if f.is_dir() else 'Delete /REBOOTOK'
        print(f'{op} "$INSTDIR\\{name}"',file=out)
subprocess.run(['makensis','setup.nsi'],check=True)
sign(Path('shared/OmegaSearch-2.0-Setup.exe'))
