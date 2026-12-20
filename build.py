from pathlib import Path
import subprocess
Path('shared').mkdir(exist_ok=True)
subprocess.run(['dotnet','publish','OmegaSearch','-c','Release','-o','omega-package'],check=True)
with open('remove.nsh','w') as out:
    for f in sorted(Path('omega-package').rglob('*'),reverse=True):
        name=str(f.relative_to('omega-package')).replace('/','\\')
        op='RMDir' if f.is_dir() else 'Delete /REBOOTOK'
        print(f'{op} "$INSTDIR\\{name}"',file=out)
subprocess.run(['makensis','setup.nsi'],check=True)
